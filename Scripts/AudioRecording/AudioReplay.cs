using System;
using System.Collections;
using System.IO;
using Core;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.AudioRecording {
    [RequireComponent(typeof(AudioSource))]
    public class AudioReplay : Player {
        [SerializeField] private AudioSource audioSource;

        private StreamingRecordingReader reader;
        private StreamingAudioDecoder currentDecoder;
        private string currentPlayingFile;
        private string _pendingLoadFile;
        private Coroutine _loadingCoroutine;

        /// <summary>
        /// When true, IsBusy returns false even during loading/seeking.
        /// This allows frames to keep advancing during anticipated transitions
        /// (e.g. commentary start/end) where audio chunks are already preloaded.
        /// </summary>
        private bool _seamlessTransition;


        public void SetReader(StreamingRecordingReader newReader) {
            reader = newReader;
        }

        /// <summary>
        /// True when audio is fully ready to play (decoder created, not seeking, not loading).
        /// Used by ReplayManager to gate frame advancement.
        /// </summary>
        public bool IsAudioReady => currentDecoder != null && !currentDecoder.IsSeeking
                                    && _loadingCoroutine == null;

        /// <summary>
        /// True if audio is currently loading or seeking AND this is not a seamless transition.
        /// Used by ReplayManager to pause frames during user-triggered transitions (seek, insertion).
        /// Commentary transitions set _seamlessTransition=true, so IsBusy returns false and
        /// frames keep advancing while audio switches in the background.
        /// </summary>
        public bool IsBusy => !_seamlessTransition && (_loadingCoroutine != null || (currentDecoder != null && currentDecoder.IsSeeking));

        /// <summary>
        /// Yields until audio is fully ready or a timeout is reached.
        /// </summary>
        public IEnumerator WaitUntilReady() {
            float timeout = Time.realtimeSinceStartup;
            yield return new WaitUntil(() =>
                IsAudioReady || Time.realtimeSinceStartup - timeout > 2.0f);
        }

        public override void StartReplay(MotionData motionData) {
            Resume();
            TryStartPlayingAudio(motionData, motionData.firstFrameTimestamp);
        }

        /// <summary>
        /// Preloads initial audio chunks and waits (non-blocking) until they're ready.
        /// Called by ReplayManager before starting frame advancement.
        /// </summary>
        public IEnumerator PreloadAndWait(MotionData motionData) {
            var audioRec = TryGetAudioRecordingForTimestamp(motionData, motionData.firstFrameTimestamp);
            if (audioRec == null || reader == null) yield break;

            var chunks = reader.GetAudioChunkList(audioRec.fileName);
            if (chunks.Count == 0) yield break;

            int preloadCount = Math.Min(chunks.Count, 5);
            for (int i = 0; i < preloadCount; i++) {
                reader.RequestAudioChunk(chunks[i].chunkIndex, chunks[i].isAnnotation);
            }

            float waitStart = Time.realtimeSinceStartup;
            yield return new WaitUntil(() => {
                if (Time.realtimeSinceStartup - waitStart > 2.0f) return true;
                for (int i = 0; i < preloadCount; i++) {
                    if (!reader.IsAudioChunkLoaded(chunks[i].chunkIndex, chunks[i].isAnnotation))
                        return false;
                }
                return true;
            });
        }

        public override void Pause() {
            audioSource.Pause();
        }

        public void Resume() {
            audioSource.UnPause();
        }

        public void Mute() {
            audioSource.mute = true;
        }

        public void Unmute() {
            audioSource.mute = false;
        }

        public override void StopReplay() {
            if (_loadingCoroutine != null) {
                StopCoroutine(_loadingCoroutine);
                _loadingCoroutine = null;
            }
            _pendingLoadFile = null;

            if (audioSource != null) {
                audioSource.Stop();
                audioSource.clip = null;
            }

            currentPlayingFile = null;
            currentDecoder?.Dispose();
            currentDecoder = null;
        }

        public override void PlayNextKeyframe(MotionData motionData, int currentFrameIndex) {
            var timestamp = MotionDataUtils.GetTimestampForIndex(motionData, currentFrameIndex);
            TryStartPlayingAudio(motionData, timestamp);
        }

        public override void JumpToKeyframeAtIndex(MotionData motionData, int targetFrameIndex, int frameIndexBeforeJumping) {
            var timestamp = MotionDataUtils.GetTimestampForIndex(motionData, targetFrameIndex);
            JumpToTime(timestamp, motionData, GlobalStateMachine.Instance.IsPlaying);
        }

        /// <param name="seamless">If true, this transition won't freeze frames (commentary end → restore original audio).</param>
        public void JumpToTime(float timestamp, MotionData motionData, bool isPlaying, bool seamless = false) {
            _seamlessTransition = seamless;
            var audioRecording = TryGetAudioRecordingForTimestamp(motionData, timestamp);

            if(audioRecording == null) {
                StopReplay();
                return;
            }

            var audioClipStartTime = timestamp - audioRecording.timestamp;

            // If the same file is already loaded, just seek within it instead of
            // destroying and recreating the entire decoder pipeline.
            if (currentPlayingFile == audioRecording.fileName && audioSource.clip != null) {
                // audioSource.time triggers OnAudioSetPosition via Unity's PCM callback — single seek.
                audioSource.time = Mathf.Clamp(audioClipStartTime, 0f, audioSource.clip.length - 0.001f);
                audioSource.Pause(); // Pause immediately to prevent buffering silence while decoder seeks
                
                if (isPlaying) {
                     StartCoroutine(WaitSeekAndPlay());
                }
                return;
            }

            // Different file or no clip loaded — full reload
            StopReplay();
            StartLoading(LoadAudioClip(audioRecording.fileName, audioRecording.data, audioRecording.durationInSeconds, isPlaying, audioClipStartTime));
        }

        private IEnumerator WaitSeekAndPlay() {
            yield return WaitUntilReady();
             if (audioSource != null && audioSource.clip != null) {
                 // Use UnPause to resume without triggering OnAudioSetPosition again.
                 // The position was already set; we just need to resume playback.
                 audioSource.UnPause();
             }
        }

        public void TryStartPlayingAudio(MotionData motionData, float replayTimestamp, bool startPlaying = true) {
            var audioRecordingToPlay = TryGetAudioRecordingForTimestamp(motionData, replayTimestamp);

            if(audioRecordingToPlay == null) {
                // We're in a gap — stop any audio that was playing from a previous section.
                if(currentPlayingFile != null) {
                    StopReplay();
                }
                return;
            }

            // Don't restart if already playing the same file
            if(currentPlayingFile == audioRecordingToPlay.fileName && audioSource.isPlaying) {
                return;
            }

            // If the same file is loaded but the clip stopped playing (e.g. clip reached its
            // end because AudioClip duration was shorter than the actual audio), just seek
            // within the existing decoder instead of destroying and recreating everything.
            if (currentPlayingFile == audioRecordingToPlay.fileName && audioSource.clip != null && !audioSource.isPlaying) {
                var seekTime = replayTimestamp - audioRecordingToPlay.timestamp;
                
                // If the clip stopped naturally because we reached the end of its duration,
                // do not continue to loop-seek it while the visual frames keep advancing!
                if (seekTime >= audioSource.clip.length - 0.1f) {
                    return;
                }

                // Only forcibly set audioSource.time (which triggers a heavy background seek)
                // if the time discrepancy is > 150ms. 
                // A tiny underrun stops the AudioSource momentarily, but its native time
                // is perfectly aligned, so setting time again would cause an unnecessary 500ms seek-stutter!
                float timeDiff = Mathf.Abs(audioSource.time - seekTime);
                if (timeDiff > 0.15f) {
                    audioSource.time = Mathf.Clamp(seekTime, 0f, audioSource.clip.length - 0.001f);
                }

                // Use Play() here (not UnPause) because the clip has stopped, not paused.
                // If timeDiff was small, Play() resumes seamlessly from the exact starved sample!
                if (startPlaying) audioSource.Play();
                return;
            }

            // Don't restart if currently loading the same file
            if (_loadingCoroutine != null && _pendingLoadFile == audioRecordingToPlay.fileName) {
                 return;
            }

            EnsureAudioDataLoaded(audioRecordingToPlay);

            _pendingLoadFile = audioRecordingToPlay.fileName;
            var startTimeOffset = replayTimestamp - audioRecordingToPlay.timestamp;
            StartLoading(LoadAudioClip(audioRecordingToPlay.fileName, audioRecordingToPlay.data, audioRecordingToPlay.durationInSeconds, startPlaying, startTimeOffset));
        }

        /// <param name="seamless">If true, frames continue advancing during this transition (commentary start/end).
        /// If false (default), ReplayManager freezes frames until audio is ready (seek, insertion).</param>
        public void PlayAudioData(string fileName, byte[] data, float durationInSeconds, bool startPlaying, float startTime, bool seamless = false) {
            EnsureAudioDataLoaded(new Core.AudioRecording { fileName = fileName, data = data });

            // Re-use logic: Check pending
             if (_loadingCoroutine != null && _pendingLoadFile == fileName) {
                 return;
            }

            _seamlessTransition = seamless;
            _pendingLoadFile = fileName;
            StartLoading(LoadAudioClip(fileName, data, durationInSeconds, startPlaying, startTime));
        }

        private void StartLoading(IEnumerator routine) {
            if (_loadingCoroutine != null) {
                StopCoroutine(_loadingCoroutine);
            }
            _loadingCoroutine = StartCoroutine(routine);
        }

        protected internal IEnumerator LoadAudioClip(string fileName, byte[] audioData, float durationInSeconds, bool startPlaying, float startTime = 0) {
            Debug.Log($"[AudioDebug] LoadAudioClip started for {fileName} at startTime {startTime}. startPlaying={startPlaying}");
            AudioClip clip = null;
            Exception loadError = null;

            try {
                if (reader != null || (audioData != null && audioData.Length > 0)) {
                    clip = CreateStreamingClip(audioData, fileName, durationInSeconds);
                }
                else {
                    Debug.LogWarning($"No audio data or reader found for {fileName}. Skipping playback.");
                }
            }
            catch(Exception e) {
                loadError = e;
            }

            if (this == null || !isActiveAndEnabled) yield break;

            if(loadError != null) {
                 Debug.LogError($"Error loading audio clip: {loadError.Message}");
                 _loadingCoroutine = null;
                 _pendingLoadFile = null;
                 yield break;
            }

            if(clip != null) {
                currentPlayingFile = Path.GetFileName(fileName);
                audioSource.clip = clip;

                // Set the start time. audioSource.time only records the desired position;
                // the actual seek happens when Play() triggers OnAudioSetPosition.
                // The initial OnAudioSetPosition(0) from AudioClip.Create() has been suppressed
                // via _suppressNextSeek, so Play() triggers the ONLY seek.
                audioSource.time = Mathf.Clamp(startTime, 0f, clip.length - 0.001f);
                audioSource.Play();
                if(!startPlaying) audioSource.Pause();

                // Wait for the seek to complete so audio is ready.
                if (currentDecoder != null && currentDecoder.IsSeeking) {
                    float seekWait = Time.realtimeSinceStartup;
                    yield return new WaitUntil(() =>
                        currentDecoder == null || !currentDecoder.IsSeeking ||
                        Time.realtimeSinceStartup - seekWait > 1.0f);
                    Debug.Log($"[AudioDebug] Seek wait finished after {Time.realtimeSinceStartup - seekWait:F3}s.");
                }

                if (this == null || !isActiveAndEnabled) yield break;
            }

            _loadingCoroutine = null;
            _pendingLoadFile = null;
            _seamlessTransition = false;
        }

        private AudioClip CreateStreamingClip(byte[] oggData, string clipName, float durationInSeconds) {
            // Ensure we stop playing and detach the current clip before disposing the decoder
            if (audioSource.isPlaying) {
                audioSource.Stop();
            }
            audioSource.clip = null;

            currentDecoder?.Dispose();

            StreamingAudioDecoder decoder;
            if (reader != null) {
                 // Reader takes precedence
                 decoder = new StreamingAudioDecoder(reader, clipName);
            } else if (oggData != null && oggData.Length > 0) {
                 decoder = new StreamingAudioDecoder(oggData);
            } else {
                throw new InvalidOperationException("Cannot create decoder: no data and no reader.");
            }
            
            currentDecoder = decoder;

            // Compute total samples from the known duration to avoid a full Opus decode pass
            int totalSamples = (int)(durationInSeconds * StreamingAudioDecoder.SampleRate);

            if(totalSamples <= 0) {
                 // Fallback: if unknown duration, maybe defaults?
                 Debug.LogWarning($"[AudioReplay] Invalid duration {durationInSeconds} for {clipName}. Defaulting to 1s.");
                 totalSamples = StreamingAudioDecoder.SampleRate; 
            }

            // Suppress the OnAudioSetPosition(0) that AudioClip.Create() triggers during construction.
            // The real seek will happen later when audioSource.Play() fires OnAudioSetPosition with the correct time.
            decoder.SuppressNextSeek();

            return AudioClip.Create(
                Path.GetFileNameWithoutExtension(clipName),
                totalSamples / StreamingAudioDecoder.Channels,
                StreamingAudioDecoder.Channels,
                StreamingAudioDecoder.SampleRate,
                true, // stream = true → uses PCM callbacks
                decoder.OnAudioRead,
                decoder.OnAudioSetPosition
            );
        }

        private void EnsureAudioDataLoaded(Core.AudioRecording audioRecording) {
            // NO-OP: We no longer eagerly load audio data into memory.
            // The StreamingAudioDecoder will pull chunks from the Reader on demand.
            // We only keep this method if external logic relies on 'data' being populated,
            // but we are changing that paradigm.
            
            // If we are strictly legacy, we might load it?
            // No, user requested "sliding window".
            // So we leave data as null.
        }

        protected Core.AudioRecording TryGetAudioRecordingForTimestamp(MotionData motionData, float timestamp) {
            foreach(var audioRecording in motionData.audioRecordings) {
                var startTime = audioRecording.timestamp;
                var endTime = audioRecording.timestamp + audioRecording.durationInSeconds;
                if(timestamp >= startTime && timestamp <= endTime) {
                    return audioRecording;
                }
            }

            return null;
        }
    }
}
