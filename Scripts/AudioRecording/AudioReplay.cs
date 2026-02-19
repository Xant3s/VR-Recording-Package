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

        public void JumpToTime(float timestamp, MotionData motionData, bool isPlaying) {
            var audioRecording = TryGetAudioRecordingForTimestamp(motionData, timestamp);

            if(audioRecording == null) {
                StopReplay();
                return;
            }

            var audioClipStartTime = timestamp - audioRecording.timestamp;

            // If the same file is already loaded, just seek within it instead of
            // destroying and recreating the entire decoder pipeline.
            if (currentPlayingFile == audioRecording.fileName && audioSource.clip != null) {
                // Manually trigger priming seek to ensure gating logic works
                if (currentDecoder != null) {
                    currentDecoder.OnAudioSetPosition((int)(audioClipStartTime * StreamingAudioDecoder.SampleRate));
                }
                
                audioSource.time = audioClipStartTime;
                if (isPlaying && !audioSource.isPlaying) audioSource.Play();
                else if (!isPlaying) audioSource.Pause();
                return;
            }

            // Different file or no clip loaded — full reload
            StopReplay();
            StartLoading(LoadAudioClip(audioRecording.fileName, audioRecording.data, audioRecording.durationInSeconds, isPlaying, audioClipStartTime));
        }

        public void TryStartPlayingAudio(MotionData motionData, float replayTimestamp, bool startPlaying = true) {
            var audioRecordingToPlay = TryGetAudioRecordingForTimestamp(motionData, replayTimestamp);

            if(audioRecordingToPlay == null) {
                return;
            }

            // Don't restart if already playing the same file
            if(currentPlayingFile == audioRecordingToPlay.fileName && audioSource.isPlaying) {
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

        public void PlayAudioData(string fileName, byte[] data, float durationInSeconds, bool startPlaying, float startTime) {
            EnsureAudioDataLoaded(new Core.AudioRecording { fileName = fileName, data = data }); // Ensure data is ready if we were passed a dummy, though external callers usually pass data directly.

            // Re-use logic: Check pending
             if (_loadingCoroutine != null && _pendingLoadFile == fileName) {
                 return;
            }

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

            // NOTE: Preloading is handled by PreloadAndWait (called from ReplayManager)
            // or by ChunkedAudioStream.RequestChunksAroundTime (called during seek).
            // No duplicate preloading needed here.

            try {
                // If we have a reader, we prefer streaming from it (audioData might be null)
                // If we have audioData (legacy/external), we stream from memory.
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

            // Yield to next frame to ensure decoder is ready and Unity has processed the clip creation
            yield return null;

            // Check if we were stopped or disposed while yielding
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
                
                // Explicitly prime the decoder: triggers seek/load/decode to fill buffer.
                // This sets IsSeeking = true immediately, so the wait below works correctly.
                if (currentDecoder != null) {
                    currentDecoder.OnAudioSetPosition((int)(startTime * StreamingAudioDecoder.SampleRate));
                }

                audioSource.time = startTime;

                // Explicitly prime the decoder: triggers seek/load/decode to fill buffer.
                // This sets IsSeeking = true immediately, so the wait below works correctly.
                if (currentDecoder != null) {
                    currentDecoder.OnAudioSetPosition((int)(startTime * StreamingAudioDecoder.SampleRate));
                }

                // Wait for the seek/priming to complete.
                if (currentDecoder != null) {
                    Debug.Log($"[AudioDebug] Seeking triggered. Waiting for IsSeeking=false...");
                    float seekWait = Time.realtimeSinceStartup;
                    yield return new WaitUntil(() =>
                        currentDecoder == null || !currentDecoder.IsSeeking ||
                        Time.realtimeSinceStartup - seekWait > 1.0f);
                    Debug.Log($"[AudioDebug] Seek wait finished after {Time.realtimeSinceStartup - seekWait:F3}s. Calling Play().");
                }

                audioSource.Play();
                if(!startPlaying) audioSource.Pause();
            }

            _loadingCoroutine = null;
            _pendingLoadFile = null;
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
