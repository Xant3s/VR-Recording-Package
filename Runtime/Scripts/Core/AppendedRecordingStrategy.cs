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

        public virtual (string filePath, StreamingRecordingWriter writer) SetupWriter() {
            var targetFile = replayManager.GetLoadedFilePath();
            var indexEntries = BinaryRecordingSerializer.ReadIndexTable(targetFile, out _);
            existingMetadata = BinaryRecordingSerializer.ReadMetadataOnly(targetFile, indexEntries);

            indexEntries.RemoveAll(e => e.type == ChunkType.Metadata);

            var stream = new FileStream(targetFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            stream.Seek(0, SeekOrigin.End);

            var writer = new StreamingRecordingWriter(stream, indexEntries);
            startIndexCount = writer.GetCurrentEntryCount();

            return (targetFile, writer);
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

        protected virtual Annotation CreateAnnotation(RecordingSession session) {
            if(existingMetadata == null || startIndexCount == 0) return null;

            var allEntries = session.Writer.GetAllIndexEntries();
            var newChunkIds = new List<ulong>();
            for(var i = startIndexCount; i < allEntries.Count; i++) {
                newChunkIds.Add(allEntries[i].id);
            }

            return new Annotation {
                timestamp = session.RelativeStartTimestamp,
                durationInSeconds = session.Metadata.clipLengthInSeconds,
                streamId = GetStreamId(existingMetadata),
                chunkIds = newChunkIds
            };
        }

        protected abstract string GetStreamId(Metadata metadata);
    }
}