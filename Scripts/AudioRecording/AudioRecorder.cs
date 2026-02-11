using UnityEngine;
using Adrenak.UniMic;
using System.Collections.Generic;
using System.IO;
using System;
using Core;
using VRRecorder.Core;
using VRRecorder.Utils;
using VRRecorder.Binary;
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
        
        private int currentFrequency;
        private int currentChannels;
        private float localStartTime;
        private float startingTimestamp;
        
        // Streaming
        private StreamingRecordingWriter streamingWriter;
        private StreamingAudioEncoder streamingEncoder;

        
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
        
        public override void StartRecording(MotionData motionData, StreamingRecordingWriter writer) {
            streamingWriter = writer;
            StartRecording(motionData);
        }

        public override void StartRecording(MotionData motionData) {
            if(micDevice == null) {
                Debug.LogError("Cannot start recording: No Mic.Device selected.");
                return;
            }

            micDevice.OnFrameCollected += HandleFrameData;
            micDevice.StartRecording(recordingFrequency, frameDurationMS);
            localStartTime = Time.time;

            if(micDevice.IsRecording) {
                if(microphoneIndicator) microphoneIndicator.SetActive(true);
                if(mutedIndicator) mutedIndicator.SetActive(false);
                currentFrequency = micDevice.SamplingFrequency;
                currentChannels = micDevice.ChannelCount;
                
                // Create streaming encoder if we have a writer
                if(streamingWriter != null && currentFrequency > 0 && currentChannels > 0) {
                    var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
                    var fileName = $"audio_{timestamp}.opus";
                    streamingEncoder = new StreamingAudioEncoder(
                        streamingWriter, currentFrequency, currentChannels,
                        startingTimestamp, fileName);
                }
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

            // Finalize streaming encoder
            if(streamingEncoder != null) {
                try {
                    streamingEncoder.Finish();
                    
                    var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
                    var fileName = $"audio_{timestamp}.opus";
                    
                    if(startingTimestamp == 0 && motionData.frames.Count > 0) {
                        startingTimestamp = motionData.frames[0].timestamp;
                    }
                    
                    // Add entry to MotionData (data is null since it's already in the binary file)
                    motionData.audioRecordings.Add(new Core.AudioRecording {
                        timestamp = startingTimestamp,
                        durationInSeconds = Time.time - localStartTime,
                        fileName = fileName,
                        data = null
                    });
                } catch(Exception e) {
                    Debug.LogError($"Failed to finalize audio encoding: {e.Message}\n{e.StackTrace}");
                }
                
                streamingEncoder.Dispose();
                streamingEncoder = null;
            }

            streamingWriter = null;
            startingTimestamp = 0f;
        }

        private void HandleFrameData(int frequency, int channels, float[] samples) {
            // Update frequency and channels if they change
            if(currentChannels == 0 && channels > 0) {
                currentChannels = channels;
            }
            if(currentFrequency == 0 && frequency > 0) {
                currentFrequency = frequency;
            }

            // Create encoder lazily if we didn't have channel info at start
            if(streamingEncoder == null && streamingWriter != null && currentFrequency > 0 && currentChannels > 0) {
                var ts = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
                var fn = $"audio_{ts}.opus";
                streamingEncoder = new StreamingAudioEncoder(
                    streamingWriter, currentFrequency, currentChannels,
                    startingTimestamp, fn);
            }

            // Encode live
            if(streamingEncoder != null) {
                StreamingAudioEncoder.ApplyGain(samples, samples.Length, microphoneGain);
                streamingEncoder.EncodeSamples(samples, samples.Length);
            }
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