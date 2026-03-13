using System;
using System.Collections.Generic;
using System.IO;
using Google.FlatBuffers;

namespace VRRecorder.Binary {
    /// <summary>
    /// Static helpers for reading index tables and metadata from .rec files on disk.
    /// </summary>
    public static class BinaryFileIO {
        public static List<ChunkEntry> ReadIndexTable(string filePath, out long indexOffset) {
            using var fs = File.OpenRead(filePath);
            var buffer = new byte[16];
            fs.Read(buffer, 0, 16);
            indexOffset = BitConverter.ToInt64(buffer, 8);

            var entries = new List<ChunkEntry>();

            // Read Index
            var fileSize = new FileInfo(filePath).Length;
            var indexSize = (int)(fileSize - indexOffset);
            if(indexSize <= 0) return entries;

            var indexBytes = new byte[indexSize];
            fs.Seek(indexOffset, SeekOrigin.Begin);
            fs.Read(indexBytes, 0, indexSize);

            var buf = new ByteBuffer(indexBytes);
            var table = IndexTable.GetRootAsIndexTable(buf);

            for(var i = 0; i < table.EntriesLength; i++) {
                var e = table.Entries(i);
                if(e.HasValue) {
                    entries.Add(new ChunkEntry(e.Value.Id, e.Value.Offset, e.Value.Size, e.Value.Type));
                }
            }

            return entries;
        }

        public static Core.Metadata ReadMetadataOnly(string filePath, List<ChunkEntry> entries) {
            // Find Metadata Entry
            var metaEntry = entries.FindLast(e => e.type == ChunkType.Metadata); // Last one wins
            if(metaEntry.offset == 0) return null;

            using var fs = File.OpenRead(filePath);
            var bytes = new byte[metaEntry.size];
            fs.Seek((long)metaEntry.offset, SeekOrigin.Begin);
            fs.Read(bytes, 0, (int)metaEntry.size);

            var buf = new ByteBuffer(bytes);
            var meta = Metadata.GetRootAsMetadata(buf);

            var md = new Core.Metadata();
            BinaryRecordingSerializer.ReadMetadata(meta, md);
            return md;
        }
    }
}
