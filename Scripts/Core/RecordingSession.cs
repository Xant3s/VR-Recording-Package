using System.Collections.Generic;
using System.Threading.Tasks;
using Core;
using UnityEngine;
using VRRecorder.Binary;

namespace VRRecorder.Core {
    /// <summary>
    /// Encapsulates the state and logic of a single recording session.
    /// </summary>
    public class RecordingSession {
        public Metadata Metadata { get; } = new();
        public Metadata ExistingMetadata { get; } = new();
        public string FilePath { get; }
        public float RelativeStartTimestamp { get; }
        public StreamingRecordingWriter Writer { get; }

        private readonly int startIndexCount;
        private readonly int framesPerSecond;
        private float sessionStartTime;
        private Frame currentFrame;


        public RecordingSession(string filePath, StreamingRecordingWriter writer, float relativeStartTimestamp, int framesPerSecond, Metadata existingMetadata = null) {
            FilePath = filePath;
            Writer = writer;
            RelativeStartTimestamp = relativeStartTimestamp;
            this.framesPerSecond = framesPerSecond;
            startIndexCount = writer?.GetCurrentEntryCount() ?? 0;

            if(existingMetadata != null) {
                ExistingMetadata = existingMetadata;
            }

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

            foreach(var recorder in activeRecorders) {
                recorder.RecordFrame(Metadata, ref currentFrame, timestamp);
            }

            Writer?.AddFrame(currentFrame);
        }

        public async Task<Annotation> StopAsync(List<Recorder> activeRecorders, GlobalState state) {
            Metadata.framesPerSecond = framesPerSecond;
            Metadata.clipLengthInSeconds = Metadata.totalFrameCount / (float)framesPerSecond;

            foreach(var recorder in activeRecorders) {
                recorder.StopRecording(Metadata);
            }

            Annotation annotation = null;

            if(Writer != null) {
                if(startIndexCount > 0 && ExistingMetadata != null) {
                    annotation = await FinalizeAppendRecordingAsync(state);
                }
                else {
                    Writer.AddMetadata(Metadata);
                    await Writer.DisposeAsync();
                }
            }

            return annotation;
        }

        private async Task<Annotation> FinalizeAppendRecordingAsync(GlobalState state) {
            await Writer.FlushAsync();

            var allEntries = Writer.IndexEntries;
            var newChunkIds = new List<ulong>();
            for(var i = startIndexCount; i < allEntries.Count; i++) {
                newChunkIds.Add(allEntries[i].id);
            }

            var fileName = Utils.FileUtils.GenerateFileName(state);

            var newAnnotation = new Annotation {
                timestamp = RelativeStartTimestamp,
                durationInSeconds = Metadata.clipLengthInSeconds,
                fileName = fileName,
                chunkIds = newChunkIds
            };

            if(state == GlobalState.RecordingCommentary) {
                ExistingMetadata.commentaries.Add(newAnnotation);
            }
            else {
                ExistingMetadata.insertions.Add(newAnnotation);
            }

            Writer.AddMetadata(ExistingMetadata);
            await Writer.DisposeAsync();

            Metadata.savegameId = fileName;

            return newAnnotation;
        }

        private bool IsFirstFrame => Mathf.Approximately(Metadata.firstFrameTimestamp, -1);
    }
}