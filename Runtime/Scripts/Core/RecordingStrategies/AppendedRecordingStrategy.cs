using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using VRRecorder.Binary;

namespace VRRecorder.Core {
    public abstract class AppendedRecordingStrategy : IRecordingStrategy {
        public abstract RecordingConfiguration Configuration { get; }
        protected readonly ReplayManager replayManager;
        private Metadata existingMetadata;
        private int startIndexCount;


        protected AppendedRecordingStrategy(ReplayManager replayManager) {
            this.replayManager = replayManager;
        }

        public virtual Task<StreamingRecordingWriter> SetupWriterAsync() {
            var targetFile = replayManager.GetLoadedFilePath();
            return Task.Run(() => {
                var indexEntries = BinaryFileIO.ReadIndexTable(targetFile);
                existingMetadata = BinaryFileIO.ReadMetadataOnly(targetFile, indexEntries);

                indexEntries.RemoveAll(e => e.type == ChunkType.Metadata);

                var stream = new FileStream(targetFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                stream.Seek(0, SeekOrigin.End);

                var writer = new StreamingRecordingWriter(stream, indexEntries);
                startIndexCount = writer.GetCurrentEntryCount();

                return writer;
            });
        }

        public virtual async Task Finalize(RecordingSession session) {
            var annotation = CreateAnnotation(session);

            if(annotation != null && existingMetadata != null) {
                ApplyAnnotation(existingMetadata, annotation);
                session.Writer.AddMetadata(existingMetadata);
                await session.Writer.DisposeAsync();

                await OnFinalizeComplete(annotation);
            }
            else if(session.Writer != null) {
                session.Writer.AddMetadata(session.Metadata);
                await session.Writer.DisposeAsync();
            }
        }

        protected abstract void ApplyAnnotation(Metadata metadata, Annotation annotation);

        protected virtual async Task OnFinalizeComplete(Annotation annotation) {
            await AnnotationHelper.Instance.AddAnnotationToRuntimeState(annotation, false);
            await replayManager.RefreshMetadata();
        }

        private Annotation CreateAnnotation(RecordingSession session) {
            if(existingMetadata == null || startIndexCount == 0) return null;

            var allEntries = session.Writer.GetAllIndexEntries();
            var newChunkIds = new List<ulong>();
            for(var i = startIndexCount; i < allEntries.Count; i++) {
                newChunkIds.Add(allEntries[i].id);
            }

            var lastAudio = session.Metadata.audioRecordings.Count > 0
                ? session.Metadata.audioRecordings[^1]
                : null;

            return new Annotation {
                timestamp = session.RelativeStartTimestamp,
                durationInSeconds = session.Metadata.clipLengthInSeconds,
                sampleRate = lastAudio?.sampleRate ?? 48000,
                streamId = lastAudio?.streamId,
                chunkIds = newChunkIds
            };
        }
    }
}