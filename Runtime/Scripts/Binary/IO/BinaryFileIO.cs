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
            var buffer = new byte[BinaryFormatConstants.headerSize];
            ReadFully(fs, buffer, BinaryFormatConstants.headerSize);
            indexOffset = BitConverter.ToInt64(buffer, BinaryFormatConstants.indexPointerOffsetSize);

            var entries = new List<ChunkEntry>();

            var fileSize = new FileInfo(filePath).Length;
            var indexSize = (int)(fileSize - indexOffset);
            if(indexSize <= 0) return entries;

            var indexBytes = new byte[indexSize];
            fs.Seek(indexOffset, SeekOrigin.Begin);
            ReadFully(fs, indexBytes, indexSize);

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
            var metaEntry = entries.FindLast(e => e.type == ChunkType.Metadata);
            if(metaEntry.offset == 0) return null;

            using var fs = File.OpenRead(filePath);
            var bytes = new byte[metaEntry.size];
            fs.Seek((long)metaEntry.offset, SeekOrigin.Begin);
            ReadFully(fs, bytes, (int)metaEntry.size);

            var buf = new ByteBuffer(bytes);
            var meta = Metadata.GetRootAsMetadata(buf);

            var md = new Core.Metadata();
            BinaryRecordingParser.ReadMetadata(meta, md);
            return md;
        }

        internal static void ReadFully(Stream stream, byte[] buffer, int count) {
            var offset = 0;
            while(offset < count) {
                var read = stream.Read(buffer, offset, count - offset);
                if(read == 0) throw new EndOfStreamException("Unexpected end of file");
                offset += read;
            }
        }
    }
}
