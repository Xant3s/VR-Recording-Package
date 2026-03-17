using UnityEngine;
using System;

namespace VRRecorder.AudioRecording {
    public class Microphone : IDisposable {
        private AudioClip micClip;
        private float[] tempBuffer;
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
            tempBuffer = new float[sampleRate * Channels];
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

                micClip.GetData(tempBuffer, lastSamplePosition);
                processAction(tempBuffer, samplesToRead);
            }
            else {
                var part1Count = micClip.samples - lastSamplePosition;
                if(part1Count > 0) {
                    micClip.GetData(tempBuffer, lastSamplePosition);
                    processAction(tempBuffer, part1Count);
                }

                if(currentPosition > 0) {
                    micClip.GetData(tempBuffer, 0);
                    processAction(tempBuffer, currentPosition);
                }
            }

            lastSamplePosition = currentPosition;
        }

        public void Dispose() {
            Stop();
            tempBuffer = null;
        }
    }
}
