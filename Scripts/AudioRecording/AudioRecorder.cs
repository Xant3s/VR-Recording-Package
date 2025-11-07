using UnityEngine;
using Adrenak.UniMic;
using System.Collections.Generic;
using System.IO;
using System;
using Core;
using UnityEngine.InputSystem;
using VRRecorder.Core;
using VRRecorder.Utils;


namespace VRRecorder.AudioRecording {
    public class AudioRecorder : Recorder {
        [SerializeField] private GameObject microphoneIndicator;
        [SerializeField] private GameObject mutedIndicator;
        [SerializeField] private float microphoneGain = 1f;
        
        public Mic.Device micDevice;

        [Tooltip("Sampling frequency to record at. Check device capabilities.")]
        public int recordingFrequency = 44100;

        public RecordingState State { get; private set; } = RecordingState.Idle;

        private const int frameDurationMS = Mic.Device.DEFAULT_FRAME_DURATION_MS; // Default is 20ms
        
        private readonly List<Core.AudioRecording> audioRecordings = new();
        private List<float> recordedSamples;
        private int currentFrequency;
        private int currentChannels;
        private float startTime;

        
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

        public void SetIsBlocked(bool isBlocked) {
            State = isBlocked ? RecordingState.Blocked : RecordingState.Idle;
        }

        public override void StartRecording(MotionData motionData) {
            if(micDevice == null) {
                Debug.LogError("Cannot start recording: No Mic.Device selected.");
                return;
            }

            if(State == RecordingState.Recording) {
                Debug.LogWarning("Already recording.");
                return;
            }

            recordedSamples = new List<float>();
            micDevice.OnFrameCollected += HandleFrameData;
            micDevice.StartRecording(recordingFrequency, frameDurationMS);
            startTime = Time.time;

            if(micDevice.IsRecording) {
                State = RecordingState.Recording;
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
            StopRecordingAndSave();
        }
        
        public void CollectAudioRecordings(MotionData motionData, List<float> availableTimestamps, float targetTimestamp) {
            foreach(var audioRecording in audioRecordings) {
                var newAudioRecording = new Core.AudioRecording {
                    timestamp = GetClosestTimestamp(availableTimestamps, audioRecording.timestamp - targetTimestamp),
                    durationInSeconds = audioRecording.durationInSeconds,
                    fileName = audioRecording.fileName
                };
                motionData.audioRecordings.Add(newAudioRecording);
            }
            audioRecordings.Clear();
        }

        public void StopRecordingAndSave() {
            if(State != RecordingState.Recording) {
                Debug.LogWarning("Not recording, cannot stop.");
                return;
            }

            if(micDevice == null) {
                Debug.LogError("MicDevice became null during recording?");
                State = RecordingState.Idle;
                return;
            }
            
            if(microphoneIndicator) microphoneIndicator.SetActive(false);
            if(mutedIndicator) mutedIndicator.SetActive(true);

            micDevice.StopRecording();
            micDevice.OnFrameCollected -= HandleFrameData;
            State = RecordingState.Idle;

            if(recordedSamples == null || recordedSamples.Count == 0) {
                Debug.LogWarning("No samples recorded.");
                return;
            }
            
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            var fileName = $"audio_{timestamp}.wav";
            var filePath = Path.Combine(FileUtils.GetRecordingsPath(), fileName);
            try {
                var samples = recordedSamples.ToArray();
                ApplyGain(samples, microphoneGain);
                SaveWavFile(filePath, samples, currentFrequency, currentChannels);
            }
            catch(Exception e) {
                Debug.LogError($"Failed to save WAV file: {e.Message}\n{e.StackTrace}");
            }
            
            audioRecordings.Add(new Core.AudioRecording {
                timestamp = startTime,
                durationInSeconds = Time.time - startTime,
                fileName = fileName,
            });

            recordedSamples = null;
        }

        public List<Core.AudioRecording> GetAudioRecordings() {
            return audioRecordings;
        }
        
        public void ClearAudioRecordings() {
            audioRecordings.Clear();
        }
        
        private float GetClosestTimestamp(List<float> availableTimestamps,
            float targetTimestamp) {
            var closestTimestamp = 0f;
            foreach(var timestamp in availableTimestamps) {
                if(Mathf.Abs(timestamp - targetTimestamp) < Mathf.Abs(closestTimestamp - targetTimestamp)) {
                    closestTimestamp = timestamp;
                }
            }
            return closestTimestamp;
        }

        private void HandleFrameData(int frequency, int channels, float[] samples) {
            if(State != RecordingState.Recording) return;

            if(recordedSamples != null) {
                recordedSamples.AddRange(samples);
            }

            // Update frequency and channels if they change (UniMic design allows this)
            // For saving WAV, we usually assume these are constant for the whole file.
            // If they *do* change mid-recording, saving a standard WAV becomes problematic.
            // We'll use the values from the *start* or the *first frame* for the WAV header.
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

        // Generated by Gemini
        // Based on: https://gist.github.com/darktable/2317063
        // And: http://soundfile.sapp.org/doc/WaveFormat/
        private void SaveWavFile(string path, float[] samples, int frequency, int channels) {
            if(channels <= 0) {
                throw new ArgumentException(
                    "Number of channels must be greater than zero.",
                    nameof(channels));
            }

            if(frequency <= 0) {
                throw new ArgumentException("Frequency must be greater than zero.",
                    nameof(frequency));
            }

            using(FileStream fileStream = new FileStream(path, FileMode.Create))
            using(BinaryWriter writer = new BinaryWriter(fileStream)) {
                // --- RIFF Header ---
                writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                writer.Write(0); // Placeholder for file size (will be filled later)
                writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));

                // --- Format Chunk (fmt ) ---
                writer.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
                writer.Write(16); // Size of format chunk (16 bytes for PCM)
                writer.Write((ushort)1); // Audio format: 1 for PCM
                writer.Write((ushort)channels); // Number of channels
                writer.Write(frequency); // Sample rate
                int bitsPerSample = 16; // We'll save as 16-bit audio
                int byteRate = frequency * channels * (bitsPerSample / 8);
                writer.Write(byteRate); // Byte rate
                ushort blockAlign = (ushort)(channels * (bitsPerSample / 8));
                writer.Write(blockAlign); // Block align
                writer.Write((ushort)bitsPerSample); // Bits per sample

                // --- Data Chunk (data) ---
                writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                writer.Write(0); // Placeholder for data size (will be filled later)

                // --- Audio Data ---
                // Convert float samples (-1.0 to 1.0) to 16-bit signed integers (-32768 to 32767)
                foreach(float sampleFloat in samples) {
                    // Clamp the float sample to the range [-1, 1] before conversion
                    float clampedSample = Mathf.Clamp(sampleFloat, -1.0f, 1.0f);
                    short sampleInt = (short)(clampedSample * short.MaxValue); // short.MaxValue is 32767
                    writer.Write(sampleInt);
                }

                // --- Fill in Placeholders ---
                long fileSize = writer.BaseStream.Length;
                writer.Seek(4, SeekOrigin.Begin); // Seek to file size placeholder
                writer.Write((int)(fileSize - 8)); // File size - 8 bytes (excluding RIFF tag and file size field itself)

                writer.Seek(40, SeekOrigin.Begin); // Seek to data size placeholder
                writer.Write((int)(fileSize - 44)); // Data size = total size - header size (44 bytes)
            }
        }

        private void OnDestroy() {
            if(State == RecordingState.Recording && micDevice != null) {
                Debug.LogWarning("Recorder destroyed while recording. Stopping recording.");
                micDevice.StopRecording();
                micDevice.OnFrameCollected -= HandleFrameData;
            }
        }
    }
}