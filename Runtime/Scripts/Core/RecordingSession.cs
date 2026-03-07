using System.Collections.Generic;
using System.Threading.Tasks;
using Core;
using UnityEngine;
using VRRecorder.Binary;

namespace VRRecorder.Core {
    public class RecordingSession {
        public StreamingRecordingWriter Writer { get; }
        public Metadata Metadata { get; } = new();
        public string FilePath { get; }
        public float RelativeStartTimestamp { get; }

        private Frame currentFrame;
        private readonly int framesPerSecond;
        private float sessionStartTime;

        public RecordingSession(string filePath, StreamingRecordingWriter writer, float relativeStartTimestamp, int framesPerSecond) {
            FilePath = filePath;
            Writer = writer;
            RelativeStartTimestamp = relativeStartTimestamp;
            this.framesPerSecond = framesPerSecond;

            sessionStartTime = Time.time;
            Metadata.Reset();
        }

        public void RecordFrame(List<Recorder> activeRecorders) {
            if(IsFirstFrame) {
                sessionStartTime = Time.time;
                Metadata.firstFrameTimestamp = 0;
            }

            var timestamp = Time.time - sessionStartTime;
            Metadata.lastFrameTimestamp = timestamp;
            Metadata.totalFrameCount++;

            currentFrame.Clear();
            currentFrame.timestamp = timestamp;

            foreach(var recorder in activeRecorders) {
                recorder.RecordFrame(Metadata, ref currentFrame, timestamp);
            }

            Writer?.AddFrame(currentFrame);
        }

        public async Task StopAsync(List<Recorder> activeRecorders) {
            Metadata.framesPerSecond = framesPerSecond;
            Metadata.clipLengthInSeconds = Metadata.totalFrameCount / (float)framesPerSecond;

            foreach(var recorder in activeRecorders) {
                recorder.StopRecording(Metadata);
            }

            if(Writer != null) {
                await Writer.FlushAsync();
            }
        }

        private bool IsFirstFrame => Mathf.Approximately(Metadata.firstFrameTimestamp, -1);
    }
}