using UnityEngine;
using Adrenak.UniMic;
using System.Collections.Generic;
using System.IO;
using System;
using Core;
using VRRecorder.Core;
using VRRecorder.Utils;
using Concentus.Structs;
using Concentus.Oggfile;
using Concentus.Enums;


namespace VRRecorder.AudioRecording {
    public class AudioRecorder : Recorder {
        [SerializeField] private GameObject microphoneIndicator;
        [SerializeField] private GameObject mutedIndicator;
        [SerializeField] private float microphoneGain = 1f;
        
        public Mic.Device micDevice;

        [Tooltip("Sampling frequency to record at. Check device capabilities.")]
        public int recordingFrequency = 48000;

        private const int frameDurationMS = Mic.Device.DEFAULT_FRAME_DURATION_MS; // Default is 20ms
        
        private List<float> recordedSamples;
        private int currentFrequency;
        private int currentChannels;
        private float localStartTime;
        private float startingTimestamp;

        
        private void Start() {
            Mic.Init();

            // Auto-select the first available device if none is assigned
            if(micDevice == null && Mic.AvailableDevices.Count > 0) {
                micDevice = Mic.AvailableDevices[0];
            }
            else if(micDevice == null) {
                Debug.LogError("No microphone device found or assigned!");
                return;
            }

            // Validate chosen frequency if the device has limits
            if(!micDevice.SupportsAnyFrequency &&
               (recordingFrequency < micDevice.MinFrequency ||
                recordingFrequency > micDevice.MaxFrequency)) {
                Debug.LogWarning($"Requested frequency {recordingFrequency}Hz is outside device limits ({micDevice.MinFrequency}-{micDevice.MaxFrequency}Hz). Using device max: {micDevice.MaxFrequency}Hz.");
                recordingFrequency = micDevice.MaxFrequency;
            }
            else if(micDevice.SupportsAnyFrequency && recordingFrequency <= 0) {
                Debug.LogWarning($"Requested frequency {recordingFrequency}Hz is invalid for 'any frequency' device. Using default: {Mic.Device.DEFAULT_SAMPLING_FREQUENCY}Hz.");
                recordingFrequency = Mic.Device.DEFAULT_SAMPLING_FREQUENCY;
            }
        }

        public void StartRecording(MotionData motionData, float startingTimestamp) {
            this.startingTimestamp = startingTimestamp;
            StartRecording(motionData);
        }
        
        public override void StartRecording(MotionData motionData) {
            if(micDevice == null) {
                Debug.LogError("Cannot start recording: No Mic.Device selected.");
                return;
            }

            recordedSamples = new List<float>();
            micDevice.OnFrameCollected += HandleFrameData;
            micDevice.StartRecording(recordingFrequency, frameDurationMS);
            localStartTime = Time.time;

            if(micDevice.IsRecording) {
                if(microphoneIndicator) microphoneIndicator.SetActive(true);
                if(mutedIndicator) mutedIndicator.SetActive(false);
                // Initialize frequency and channels - might get updated in HandleFrameData
                currentFrequency = micDevice.SamplingFrequency;
                currentChannels = micDevice.ChannelCount; // Note: ChannelCount might be 0 until first frame
            }
            else {
                Debug.LogError($"Failed to start recording on {micDevice.Name}.");
                micDevice.OnFrameCollected -= HandleFrameData;
            }
        }

        public override void StopRecording(MotionData motionData) {
            if(micDevice == null) {
                Debug.LogError("MicDevice became null during recording?");
                return;
            }
            
            if(microphoneIndicator) microphoneIndicator.SetActive(false);
            if(mutedIndicator) mutedIndicator.SetActive(true);

            micDevice.StopRecording();
            micDevice.OnFrameCollected -= HandleFrameData;

            if(recordedSamples == null || recordedSamples.Count == 0) {
                Debug.LogWarning("No samples recorded.");
                return;
            }
            
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            var fileName = $"audio_{timestamp}.opus";
            var filePath = Path.Combine(FileUtils.GetRecordingsPath(), fileName);
            try {
                var samples = recordedSamples.ToArray();
                ApplyGain(samples, microphoneGain);
                
                // Encode to memory
                var audioData = EncodeAudioToOgg(samples, currentFrequency, currentChannels);
                
                // Save to file (debug)
                SaveOpusFile(filePath, audioData);
                
                // Assign to recording data
                if(startingTimestamp == 0 && motionData.frames.Count > 0) {
                    startingTimestamp = motionData.frames[0].timestamp;
                }
                
                motionData.audioRecordings.Add(new Core.AudioRecording {
                    timestamp = startingTimestamp,
                    durationInSeconds = Time.time - localStartTime,
                    fileName = fileName,
                    data = audioData
                });
            }
            catch(Exception e) {
                Debug.LogError($"Failed to process audio: {e.Message}\n{e.StackTrace}");
            }

            recordedSamples = null;
            startingTimestamp = 0f;
        }

        private void HandleFrameData(int frequency, int channels, float[] samples) {
            if(recordedSamples != null) {
                recordedSamples.AddRange(samples);
            }

            // Update frequency and channels if they change (UniMic design allows this)
            // For saving audio, we usually assume these are constant for the whole file.
            // If they *do* change mid-recording, saving becomes problematic.
            // We'll use the values from the *start* or the *first frame* for the header.
            if(currentChannels == 0 && channels > 0) {
                currentChannels = channels;
            }

            if(currentFrequency == 0 && frequency > 0) {
                currentFrequency = frequency;
            }
        }

        private void ApplyGain(float[] samples, float gain) {
            for(var i = 0; i < samples.Length; i++) {
                samples[i] = Mathf.Clamp(samples[i] * gain, -1f, 1f);
            }
        }

        private byte[] EncodeAudioToOgg(float[] samples, int frequency, int channels) {
            if(channels <= 0) throw new ArgumentException("Number of channels must be greater than zero.", nameof(channels));
            if(frequency <= 0) throw new ArgumentException("Frequency must be greater than zero.", nameof(frequency));

            var shortSamples = new short[samples.Length];
            for(var i = 0; i < samples.Length; i++) {
                shortSamples[i] = (short)(Mathf.Clamp(samples[i], -1f, 1f) * short.MaxValue);
            }

            var encoder = new OpusEncoder(frequency, channels, OpusApplication.OPUS_APPLICATION_VOIP);
            encoder.Bitrate = 64000; // 64 kbps

            using var memoryStream = new MemoryStream();
            var oggStream = new OpusOggWriteStream(encoder, memoryStream);
                
            var frameSize = frequency / 50; // 20ms frames at sample rate 48000
            var samplesPerFrame = frameSize * channels;
                
            for(var offset = 0; offset < shortSamples.Length; offset += samplesPerFrame) {
                var remaining = shortSamples.Length - offset;
                var count = Math.Min(samplesPerFrame, remaining);
                    
                if(count < samplesPerFrame) {
                    var paddedFrame = new short[samplesPerFrame];
                    Array.Copy(shortSamples, offset, paddedFrame, 0, count);
                    oggStream.WriteSamples(paddedFrame, 0, frameSize);
                }
                else {
                    oggStream.WriteSamples(shortSamples, offset, frameSize);
                }
            }
                
            oggStream.Finish();
            return memoryStream.ToArray();
        }

        private void SaveOpusFile(string path, byte[] data) {
            File.WriteAllBytes(path, data);
        }

        private void OnDestroy() {
            if(micDevice != null && micDevice.IsRecording) {
                Debug.LogWarning("Recorder destroyed while recording. Stopping recording.");
                micDevice.StopRecording();
                micDevice.OnFrameCollected -= HandleFrameData;
            }
        }
    }
}