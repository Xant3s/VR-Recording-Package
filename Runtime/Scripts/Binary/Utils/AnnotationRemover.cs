using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace VRRecorder.Binary {
    /// <summary>
    /// File-level mutation of .rec files: removes annotations.
    /// Note: binary files are append-only: orphaned chunks remain in the file but are no longer referenced.
    /// </summary>
    public static class AnnotationRemover {
        public static Task RemoveAnnotation(string filePath, string streamId) {
            return RemoveAnnotations(filePath, new[] { streamId });
        }

        public static async Task RemoveAnnotations(string filePath, IEnumerable<string> streamIds) {
            if(!File.Exists(filePath))
                throw new FileNotFoundException(filePath);

            var indexEntries = BinaryFileIO.ReadIndexTable(filePath);
            var metadata = BinaryFileIO.ReadMetadataOnly(filePath, indexEntries);
            if(metadata == null) return;

            var orphanedChunkIds = new HashSet<ulong>();
            var anyRemoved = false;
            foreach(var streamId in streamIds) {
                CollectChunkIds(orphanedChunkIds, streamId, metadata);
                anyRemoved |= RemoveStreamFromMetadata(metadata, streamId);
            }

            if(!anyRemoved) return;

            PurgeIndex(indexEntries, orphanedChunkIds);
            await WriteUpdatedMetadataAndIndex(filePath, indexEntries, metadata);
        }

        private static void CollectChunkIds(HashSet<ulong> ids, string streamId, Core.Metadata metadata) {
            AddChunkIds(ids, metadata.Voiceovers, streamId);
            AddChunkIds(ids, metadata.BranchingRecordings, streamId);
        }

        private static void AddChunkIds(HashSet<ulong> idCollection, List<Core.Annotation> annotations, string streamId) {
            foreach(var annotation in annotations) {
                if(annotation.streamId == streamId) {
                    foreach(var id in annotation.chunkIds) 
                        idCollection.Add(id);
                }
            }
        }

        private static bool RemoveStreamFromMetadata(Core.Metadata meta, string streamId) {
            var removed = meta.Voiceovers.RemoveAll(c => c.streamId == streamId) > 0;
            removed |= meta.BranchingRecordings.RemoveAll(i => i.streamId == streamId) > 0;
            return removed;
        }

        private static void PurgeIndex(List<ChunkEntry> entries, HashSet<ulong> orphanedChunkIds) {
            entries.RemoveAll(e => e.type == ChunkType.Metadata || orphanedChunkIds.Contains(e.id));
        }

        private static async Task WriteUpdatedMetadataAndIndex(string filePath, List<ChunkEntry> entries, Core.Metadata meta) {
            var stream = new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite);
            stream.Seek(0, SeekOrigin.End);

            var writer = new StreamingRecordingWriter(stream, entries);
            writer.AddMetadata(meta);
            await writer.DisposeAsync();
        }
    }
}
