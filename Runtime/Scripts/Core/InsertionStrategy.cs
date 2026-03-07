using System.Collections.Generic;
using System.IO;
using VRRecorder.Binary;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class InsertionStrategy : IRecordingStrategy {
        public RecordingConfiguration Configuration { get; } = RecordingConfiguration.Insertion;

        private readonly ReplayManager replayManager;
        private Metadata existingMetadata;
        private int startIndexCount;

        public InsertionStrategy(ReplayManager replayManager) {
            this.replayManager = replayManager;
        }

        public (string filePath, StreamingRecordingWriter writer) SetupWriter() {
            var targetFile = replayManager.GetLoadedFilePath();

            if(!File.Exists(targetFile))
                return CreateFallbackWriter();

            var indexEntries = BinaryRecordingSerializer.ReadIndexTable(targetFile, out _);
            existingMetadata = BinaryRecordingSerializer.ReadMetadataOnly(targetFile, indexEntries);

            if(existingMetadata == null)
                return CreateFallbackWriter();

            indexEntries.RemoveAll(e => e.type == ChunkType.Metadata);
            var stream = new FileStream(targetFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            stream.Seek(0, SeekOrigin.End);
            var writer = new StreamingRecordingWriter(stream, indexEntries);
            startIndexCount = writer.GetCurrentEntryCount();
            return (targetFile, writer);
        }

        public async void Finalize(RecordingSession session) {
            var annotation = CreateAnnotation(session);

            if(annotation != null && existingMetadata != null) {
                existingMetadata.insertions.Add(annotation);
                session.Writer.AddMetadata(existingMetadata);
                await session.Writer.DisposeAsync();

                AnnotationHelper.Instance.AddAnnotationToRuntimeState(annotation, false);
                replayManager.RefreshMetadata();
            }
            else if(session.Writer != null) {
                session.Writer.AddMetadata(session.Metadata);
                await session.Writer.DisposeAsync();
            }
        }

        private Annotation CreateAnnotation(RecordingSession session) {
            if(existingMetadata == null || startIndexCount == 0) return null;

            var allEntries = session.Writer.GetAllIndexEntries();
            var newChunkIds = new List<ulong>();
            for(var i = startIndexCount; i < allEntries.Count; i++) {
                newChunkIds.Add(allEntries[i].id);
            }

            return new Annotation {
                timestamp = session.RelativeStartTimestamp,
                durationInSeconds = session.Metadata.clipLengthInSeconds,
                fileName = FileUtils.GenerateAnnotationFileName("insertion"),
                chunkIds = newChunkIds
            };
        }

        private static (string filePath, StreamingRecordingWriter writer) CreateFallbackWriter() {
            var filePath = FileUtils.CreateStreamingFilePath();
            var writer = new StreamingRecordingWriter(filePath);
            return (filePath, writer);
        }
    }
}
