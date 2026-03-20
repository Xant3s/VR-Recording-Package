using UnityEngine;
using System;
using System.Threading.Tasks;
using VRRecorder.Core;
using VRRecorder.Binary;
using Metadata = VRRecorder.Core.Metadata;


namespace VRRecorder.AudioRecording {
    public class AudioRecorder : Recorder {
        [SerializeField] private GameObject microphoneIndicator;
        [SerializeField] private GameObject mutedIndicator;

        private Microphone microphone;
        private StreamingRecordingWriter streamingWriter;
        private StreamingAudioEncoder streamingEncoder;
        private Metadata currentMetadata;
        private string audioId;
        private float startingTimestamp;
        private int currentFrequency;
        private int currentChannels;
        private bool micStarted;


        private void Start() {
            AutoSelectFirstAvailableMic();
            CheckHardwareSupport();
            StartMicrophone();
        }

        private void Update() {
            if(microphone != null && microphone.IsRecording) {
                microphone.PollAndProcess(HandleFrameData);
            }
        }

        public void StartRecording(Metadata metadata, StreamingRecordingWriter writer, float startingTimestamp) {
            streamingWriter = writer;
            this.startingTimestamp = startingTimestamp;
            StartRecording(metadata);
        }

        public override void StartRecording(Metadata metadata, StreamingRecordingWriter writer) {
            streamingWriter = writer;
            StartRecording(metadata);
        }

        public override void StartRecording(Metadata metadata) {
            if(microphone == null) {
                Debug.LogError("Cannot start recording: No microphone available.");
                return;
            }

            if(!micStarted) StartMicrophone();

            currentMetadata = metadata;

            if(microphone.IsRecording) {
                if(microphoneIndicator) microphoneIndicator.SetActive(true);
                if(mutedIndicator) mutedIndicator.SetActive(false);
                currentFrequency = microphone.SampleRate;
                currentChannels = microphone.Channels;

                if(streamingWriter != null && currentFrequency > 0 && currentChannels > 0) {
                    audioId = $"audio_{GetUniqueStreamId()}";
                    streamingEncoder = new StreamingAudioEncoder(streamingWriter, currentFrequency, currentChannels, startingTimestamp, audioId);
                }
            }
            else {
                Debug.LogError($"Failed to start recording on {microphone.DeviceName}.");
            }
        }

        public override async Task StopRecording(Metadata metadata) {
            if(microphoneIndicator) microphoneIndicator.SetActive(false);
            if(mutedIndicator) mutedIndicator.SetActive(true);

            // Capture and null state before awaiting to prevent Update
            // from creating a new orphaned encoder while we yield to Unity.
            var stoppedEncoder = streamingEncoder;
            var stoppedAudioId = audioId;
            var stoppedTimestamp = startingTimestamp;
            streamingEncoder = null;
            streamingWriter = null;
            currentMetadata = null;
            startingTimestamp = 0f;

            if(stoppedEncoder != null) {
                stoppedEncoder.BeginFinish();
                await stoppedEncoder.CompletionTask;

                try {
                    metadata.audioRecordings.Add(new Core.AudioRecording {
                        timestamp = stoppedTimestamp,
                        durationInSeconds = stoppedEncoder.TotalDurationSeconds,
                        sampleRate = stoppedEncoder.SampleRate,
                        streamId = stoppedAudioId,
                        data = null
                    });
                }
                catch(Exception e) {
                    Debug.LogError($"Failed to finalize audio encoding: {e.Message}\n{e.StackTrace}");
                }

                stoppedEncoder.Dispose();
            }
        }

        private void StartMicrophone() {
            if(microphone == null) {
                AutoSelectFirstAvailableMic();
                if(microphone == null) return;
            }

            microphone.Start();
            micStarted = true;
        }

        private void CheckHardwareSupport() {
            if(microphone == null) return;
            var targetRate = StreamingSettingsProvider.Settings.audioSampleRate;

            UnityEngine.Microphone.GetDeviceCaps(microphone.DeviceName, out var minFreq, out var maxFreq);

            if(minFreq != 0 && maxFreq != 0 && (targetRate < minFreq || targetRate > maxFreq)) {
                Debug.LogWarning($"[AudioRecorder] Hardware Warning: Microphone {microphone.DeviceName} may not support the unified sample rate of {targetRate}Hz. " +
                                 $"Supported range: {minFreq}-{maxFreq}Hz. " +
                                 "This may cause pitch or speed issues during playback.");
            }
        }

        private void AutoSelectFirstAvailableMic() {
            if(UnityEngine.Microphone.devices.Length > 0) {
                var deviceName = UnityEngine.Microphone.devices[0];
                var targetRate = StreamingSettingsProvider.Settings.audioSampleRate;

                UnityEngine.Microphone.GetDeviceCaps(deviceName, out var minFreq, out var maxFreq);

                var finalRate = targetRate;
                if(minFreq != 0 || maxFreq != 0) {
                    finalRate = Mathf.Clamp(targetRate, minFreq, maxFreq);
                }

                microphone = new Microphone(deviceName, finalRate);
            }
        }


        private void HandleFrameData(float[] samples, int count) {
            if(currentChannels == 0) {
                currentChannels = microphone.Channels;
            }

            if(currentFrequency == 0) {
                currentFrequency = microphone.SampleRate;
            }

            if(streamingEncoder == null && streamingWriter != null && currentFrequency > 0 && currentChannels > 0 &&
               currentMetadata != null) {
                audioId = $"audio_{GetUniqueStreamId()}";
                streamingEncoder = new StreamingAudioEncoder(
                    streamingWriter, currentFrequency, currentChannels,
                    startingTimestamp, audioId);
            }

            if(streamingEncoder != null) {
                ApplyGain(samples, count, StreamingSettingsProvider.Settings.recordGain);
                streamingEncoder.EncodeSamples(samples, count);
            }
        }


        private static void ApplyGain(float[] samples, int count, float gain) {
            for(var i = 0; i < count; i++) {
                samples[i] = Mathf.Clamp(samples[i] * gain, -1f, 1f);
            }
        }

        private void OnDestroy() {
            streamingEncoder?.BeginFinish();
            if(microphone != null) {
                microphone.Dispose();
                microphone = null;
            }
        }

        private static string GetUniqueStreamId() {
            return $"audio_{Guid.NewGuid().ToString("N").Substring(0, 8)}";
        }
    }
}