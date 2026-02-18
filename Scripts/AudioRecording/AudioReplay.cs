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

        public override void StartReplay(MotionData motionData) {
            Resume();
            TryStartPlayingAudio(motionData, motionData.firstFrameTimestamp);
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
            StopReplay();
            var audioRecording = TryGetAudioRecordingForTimestamp(motionData, timestamp);

            if(audioRecording != null) {
                EnsureAudioDataLoaded(audioRecording);
                var audioClipStartTime = timestamp - audioRecording.timestamp;
                StartLoading(LoadAudioClip(audioRecording.fileName, audioRecording.data, audioRecording.durationInSeconds, isPlaying, audioClipStartTime));
            }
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

            Debug.Log($"[AudioReplay] Starting playback: {audioRecordingToPlay.fileName} at {replayTimestamp:F4}");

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

            Debug.Log($"[AudioReplay] Playing external audio: {fileName} at {startTime:F4}");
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
            AudioClip clip = null;
            Exception loadError = null;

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
                audioSource.time = startTime;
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
            if (oggData != null && oggData.Length > 0) {
                 decoder = new StreamingAudioDecoder(oggData);
            } else if (reader != null) {
                 decoder = new StreamingAudioDecoder(reader, clipName);
            } else {
                throw new InvalidOperationException("Cannot create decoder: no data and no reader.");
            }
            
            currentDecoder = decoder;

            // Compute total samples from the known duration to avoid a full Opus decode pass
            int totalSamples = (int)(durationInSeconds * StreamingAudioDecoder.SampleRate);

            if(totalSamples == 0) {
                // Approximate fallback or error?
                // If duration is 0, we can't create a clip.
                // Try to count?
                // totalSamples = decoder.CountTotalSamples(); // Expensive!
                throw new InvalidDataException($"Invalid duration {durationInSeconds} for audio clip {clipName}");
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
