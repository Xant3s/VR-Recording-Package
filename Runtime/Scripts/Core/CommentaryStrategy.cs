using System.Collections.Generic;
using System.IO;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.UI;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class CommentaryStrategy : IRecordingStrategy {
        public RecordingConfiguration Configuration { get; } = RecordingConfiguration.Commentary;

        private readonly ReplayManager replayManager;
        private Metadata existingMetadata;
        private int startIndexCount;

        
        public CommentaryStrategy(ReplayManager replayManager) {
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

            if(annotation == null) {
                if(session.Writer != null) {
                    session.Writer.AddMetadata(session.Metadata);
                    await session.Writer.DisposeAsync();
                }
                replayManager.RefreshMetadata();
                return;
            }

            existingMetadata.commentaries.Add(annotation);
            session.Writer.AddMetadata(existingMetadata);
            await session.Writer.DisposeAsync();

            var targetFile = replayManager.GetLoadedFilePath();
            var originalMetadata = replayManager.GetMetadata();
            var hasOverlap = MetadataUtils.CheckHasOverlap(annotation, originalMetadata);

            if(hasOverlap) {
                var fileOverwriteDialog = Object.FindObjectOfType<FileOverwriteDialog>();
                fileOverwriteDialog.ShowDialog(resolution =>
                    HandleCommentaryOverwrite(resolution, targetFile, annotation));
            }
            else {
                AnnotationHelper.Instance.AddAnnotationToRuntimeState(annotation, true);
            }

            replayManager.RefreshMetadata();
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
                fileName = FileUtils.GenerateAnnotationFileName("commentary"),
                chunkIds = newChunkIds
            };
        }

        private static void HandleCommentaryOverwrite(OverwriteResolution resolution, string targetFile,
            Annotation newAnnotation) {
            if(resolution == OverwriteResolution.OverwriteExisting) {
                var replayManager = Object.FindObjectOfType<ReplayManager>();
                var originalMetadata = replayManager.GetMetadata();

                var overlapping = MetadataUtils.GetOverlappingCommentaries(newAnnotation, originalMetadata);
                foreach(var overlappingFileName in overlapping) {
                    BinaryRecordingSerializer.RemoveAnnotation(targetFile, overlappingFileName);
                    var existing = originalMetadata.commentaries.Find(c => c.fileName == overlappingFileName);
                    if(existing != null) originalMetadata.commentaries.Remove(existing);
                }

                AnnotationHelper.Instance.AddAnnotationToRuntimeState(newAnnotation, true);
            }
            else {
                BinaryRecordingSerializer.RemoveAnnotation(targetFile, newAnnotation.fileName);
            }
        }

        private static (string filePath, StreamingRecordingWriter writer) CreateFallbackWriter() {
            var filePath = FileUtils.CreateStreamingFilePath();
            var writer = new StreamingRecordingWriter(filePath);
            return (filePath, writer);
        }
    }
}
