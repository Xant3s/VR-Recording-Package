using UnityEngine;
using Adrenak.UniMic;
using System;
using System.Threading.Tasks;
using VRRecorder.Core;
using VRRecorder.Binary;
using Metadata = VRRecorder.Core.Metadata;


namespace VRRecorder.AudioRecording {
    public class AudioRecorder : Recorder {
        [SerializeField] private GameObject microphoneIndicator;
        [SerializeField] private GameObject mutedIndicator;
        [SerializeField] private float microphoneGain = 1f;


        private const int frameDurationMS = Mic.Device.DEFAULT_FRAME_DURATION_MS; // Default is 20ms
        private Mic.Device micDevice;
        private StreamingRecordingWriter streamingWriter;
        private StreamingAudioEncoder streamingEncoder;
        private Metadata currentMetadata;
        private string audioId;
        private float startingTimestamp;
        private int currentFrequency;
        private int currentChannels;
        private bool micStarted;


        private void Start() {
            Mic.Init();
            AutoSelectFirstAvailableMic();
            CheckHardwareSupport();
            StartMicrophone();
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
            if(micDevice == null) {
                Debug.LogError("Cannot start recording: No microphone available.");
                return;
            }

            if(!micStarted) StartMicrophone();

            currentMetadata = metadata;

            if(micDevice.IsRecording) {
                if(microphoneIndicator) microphoneIndicator.SetActive(true);
                if(mutedIndicator) mutedIndicator.SetActive(false);
                currentFrequency = micDevice.SamplingFrequency;
                currentChannels = micDevice.ChannelCount;

                if(streamingWriter != null && currentFrequency > 0 && currentChannels > 0) {
                    audioId = $"audio_{GetUniqueStreamId()}";
                    streamingEncoder = new StreamingAudioEncoder(streamingWriter, currentFrequency, currentChannels, startingTimestamp, audioId);
                }
            }
            else {
                Debug.LogError($"Failed to start recording on {micDevice.Name}.");
            }
        }

        public override async Task StopRecording(Metadata metadata) {
            if(micDevice == null) {
                Debug.LogError("MicDevice became null during recording?");
                return;
            }

            if(microphoneIndicator) microphoneIndicator.SetActive(false);
            if(mutedIndicator) mutedIndicator.SetActive(true);

            // Capture and null state before awaiting to prevent HandleFrameData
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
            if(micDevice == null) return;
            micDevice.OnFrameCollected += HandleFrameData;
            micDevice.StartRecording(StreamingSettings.Instance.audioSampleRate, frameDurationMS);
            micStarted = true;
        }

        private void CheckHardwareSupport() {
            if(micDevice == null) return;
            var targetRate = StreamingSettings.Instance.audioSampleRate;

            if(!micDevice.SupportsAnyFrequency && (targetRate < micDevice.MinFrequency || targetRate > micDevice.MaxFrequency)) {
                Debug.LogWarning($"[AudioRecorder] Hardware Warning: Microphone {micDevice.Name} may not support the unified sample rate of {targetRate}Hz. " +
                                 $"Supported range: {micDevice.MinFrequency}-{micDevice.MaxFrequency}Hz. " +
                                 "This may cause pitch or speed issues during playback.");
            }
        }

        private void AutoSelectFirstAvailableMic() {
            if(Mic.AvailableDevices.Count > 0) {
                micDevice = Mic.AvailableDevices[0];
            }
        }


        private void HandleFrameData(int frequency, int channels, float[] samples) {
            if(currentChannels == 0 && channels > 0) {
                currentChannels = channels;
            }

            if(currentFrequency == 0 && frequency > 0) {
                currentFrequency = frequency;
            }

            if(streamingEncoder == null && streamingWriter != null && currentFrequency > 0 && currentChannels > 0 &&
               currentMetadata != null) {
                audioId = $"audio_{GetUniqueStreamId()}";
                streamingEncoder = new StreamingAudioEncoder(
                    streamingWriter, currentFrequency, currentChannels,
                    startingTimestamp, audioId);
            }

            if(streamingEncoder != null) {
                ApplyGain(samples, samples.Length, microphoneGain);
                streamingEncoder.EncodeSamples(samples, samples.Length);
            }
        }


        private static void ApplyGain(float[] samples, int count, float gain) {
            for(var i = 0; i < count; i++) {
                samples[i] = Mathf.Clamp(samples[i] * gain, -1f, 1f);
            }
        }

        private void OnDestroy() {
            if(micDevice != null && micDevice.IsRecording) {
                micDevice.StopRecording();
                micDevice.OnFrameCollected -= HandleFrameData;
            }
        }

        private static string GetUniqueStreamId() {
            return $"audio_{Guid.NewGuid().ToString("N").Substring(0, 8)}";
        }
    }
}