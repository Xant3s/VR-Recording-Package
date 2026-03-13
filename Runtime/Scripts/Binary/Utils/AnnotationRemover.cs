using System.Collections.Generic;
using System.IO;

namespace VRRecorder.Binary {
    /// <summary>
    /// File-level mutation of .rec files: removes annotations by rewriting the index.
    /// </summary>
    public static class AnnotationRemover {
        public static void RemoveAnnotation(string filePath, string streamId) {
            if(!File.Exists(filePath)) throw new FileNotFoundException(filePath);

            var indexEntries = BinaryFileIO.ReadIndexTable(filePath, out _);
            var existingMeta = BinaryFileIO.ReadMetadataOnly(filePath, indexEntries);
            if(existingMeta == null) return;

            // Collect chunk IDs owned by the annotation being removed
            var orphanedChunkIds = new HashSet<ulong>();
            foreach(var c in existingMeta.commentaries) {
                if(c.streamId == streamId) {
                    foreach(var id in c.chunkIds) orphanedChunkIds.Add(id);
                }
            }

            foreach(var ins in existingMeta.insertions) {
                if(ins.streamId == streamId) {
                    foreach(var id in ins.chunkIds) orphanedChunkIds.Add(id);
                }
            }

            var removed = false;
            if(existingMeta.commentaries.RemoveAll(c => c.streamId == streamId) > 0) removed = true;
            if(existingMeta.insertions.RemoveAll(i => i.streamId == streamId) > 0) removed = true;

            if(!removed) return;

            // Remove old metadata AND orphaned annotation chunks from the index
            // (append-only: chunks remain in file but are no longer referenced)
            indexEntries.RemoveAll(e => e.type == ChunkType.Metadata);
            indexEntries.RemoveAll(e => orphanedChunkIds.Contains(e.id));

            var stream = new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite);
            stream.Seek(0, SeekOrigin.End);

            using(var writer = new StreamingRecordingWriter(stream, indexEntries)) {
                writer.AddMetadata(existingMeta);
                // Dispose writes new index table without orphaned entries
            }
        }
    }
}
