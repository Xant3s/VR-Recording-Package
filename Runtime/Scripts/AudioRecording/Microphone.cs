using UnityEngine;
using System;
using System.Buffers;

namespace VRRecorder.AudioRecording {
    public class Microphone : IDisposable {
        private AudioClip micClip;
        private const int ringBufferSize = 10;
        private int lastSamplePosition;

        public bool IsRecording { get; private set; }
        public int SampleRate { get; }
        public int Channels { get; }
        public string DeviceName { get; }

        
        public Microphone(string deviceName, int sampleRate) {
            DeviceName = deviceName;
            SampleRate = sampleRate;
            Channels = 1;
        }

        public void Start() {
            if(IsRecording) return;

            micClip = UnityEngine.Microphone.Start(DeviceName, true, ringBufferSize, SampleRate);
            lastSamplePosition = 0;
            IsRecording = true;
            
            if(micClip == null) {
                IsRecording = false;
                Debug.LogError($"[Microphone] Failed to start microphone: {DeviceName}");
            }
        }

        public void Stop() {
            if(!IsRecording) return;
            UnityEngine.Microphone.End(DeviceName);
            micClip = null;
            IsRecording = false;
        }

        public void PollAndProcess(Action<float[], int> processAction) {
            if(!IsRecording || micClip == null || processAction == null) return;

            var currentPosition = UnityEngine.Microphone.GetPosition(DeviceName);
            if(currentPosition == lastSamplePosition) return;

            if(currentPosition > lastSamplePosition) {
                var samplesToRead = currentPosition - lastSamplePosition;
                var buffer = ArrayPool<float>.Shared.Rent(samplesToRead);
                try {
                    micClip.GetData(buffer, lastSamplePosition);
                    processAction(buffer, samplesToRead);
                }
                finally {
                    ArrayPool<float>.Shared.Return(buffer);
                }
            }
            else {
                var part1Count = micClip.samples - lastSamplePosition;
                var part2Count = currentPosition;
                var totalToRead = part1Count + part2Count;
                
                var buffer = ArrayPool<float>.Shared.Rent(totalToRead);
                try {
                    if(part1Count > 0) {
                        var temp = ArrayPool<float>.Shared.Rent(part1Count);
                        try {
                            micClip.GetData(temp, lastSamplePosition);
                            Array.Copy(temp, 0, buffer, 0, part1Count);
                        }
                        finally { ArrayPool<float>.Shared.Return(temp); }
                    }

                    if(part2Count > 0) {
                        var temp = ArrayPool<float>.Shared.Rent(part2Count);
                        try {
                            micClip.GetData(temp, 0);
                            Array.Copy(temp, 0, buffer, part1Count, part2Count);
                        }
                        finally { ArrayPool<float>.Shared.Return(temp); }
                    }

                    processAction(buffer, totalToRead);
                }
                finally {
                    ArrayPool<float>.Shared.Return(buffer);
                }
            }

            lastSamplePosition = currentPosition;
        }

        public void Dispose() {
            Stop();
        }
    }
}
