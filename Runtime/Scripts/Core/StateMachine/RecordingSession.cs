using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using VRRecorder.Binary;

namespace VRRecorder.Core {
    public class RecordingSession {
        public StreamingRecordingWriter Writer { get; }
        public Metadata Metadata { get; } = new();
        public float RelativeStartTimestamp { get; }

        private Frame currentFrame;
        private readonly int framesPerSecond;
        private float sessionStartTime;

        public RecordingSession(StreamingRecordingWriter writer, float relativeStartTimestamp, int framesPerSecond) {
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

            // Set isKeyframe before recorders run so they can use it for delta compression decisions.
            // The writer also sets it, but recorders need it earlier.
            if(Writer != null && Writer.IsNewBatch) {
                currentFrame.isKeyframe = true;
            }

            foreach(var recorder in activeRecorders) {
                recorder.RecordFrame(Metadata, ref currentFrame, timestamp);
            }

            Writer?.AddFrame(currentFrame);
        }

        public async Task StopRecording(List<Recorder> activeRecorders) {
            Metadata.framesPerSecond = framesPerSecond;
            Metadata.clipLengthInSeconds = Metadata.totalFrameCount / (float)framesPerSecond;

            foreach(var recorder in activeRecorders) {
                await recorder.StopRecording(Metadata);
            }

            if(Writer != null) {
                await Writer.FlushAsync();
            }
        }

        private bool IsFirstFrame => Mathf.Approximately(Metadata.firstFrameTimestamp, -1);
    }
}