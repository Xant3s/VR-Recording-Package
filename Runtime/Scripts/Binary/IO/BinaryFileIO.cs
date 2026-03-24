using System;
using System.Collections.Generic;
using System.IO;
using Google.FlatBuffers;
using UnityEngine;

namespace VRRecorder.Binary {
    /// <summary>
    /// Static helpers for reading binary recording files (.rec) from disk.
    /// </summary>
    public static class BinaryFileIO {
        public static List<ChunkEntry> ReadIndexTable(string filePath) {
            using var fs = File.OpenRead(filePath);
            var indexOffset = ReadHeaderIndexOffset(fs);

            var indexSize = (int)(fs.Length - indexOffset);
            if(indexSize <= 0) return new List<ChunkEntry>();

            var indexBytes = new byte[indexSize];
            fs.Seek(indexOffset, SeekOrigin.Begin);
            ReadFully(fs, indexBytes, indexSize);

            return ParseIndexEntries(IndexTable.GetRootAsIndexTable(new ByteBuffer(indexBytes)));
        }

        public static Core.Metadata ReadMetadataOnly(string filePath, List<ChunkEntry> entries) {
            var metaEntry = FindLastEntry(entries, ChunkType.Metadata);
            if(metaEntry == null) return null;

            using var fs = File.OpenRead(filePath);
            var entry = metaEntry.Value;
            var bytes = ReadChunkBytes(fs, entry.offset, entry.size);

            var metadata = new Core.Metadata();
            BinaryRecordingParser.ReadMetadata(Metadata.GetRootAsMetadata(new ByteBuffer(bytes)), metadata);
            return metadata;
        }

        internal static long ReadHeaderIndexOffset(Stream stream) {
            var header = new byte[BinaryFormatConstants.headerSize];
            ReadFully(stream, header, BinaryFormatConstants.headerSize);

            if(!ValidateHeader(header)) {
                Debug.LogWarning("Invalid file format or version mismatch");
            }

            return BitConverter.ToInt64(header, BinaryFormatConstants.indexPointerOffsetSize);
        }

        public static bool IsValidRecording(string filePath) {
            try {
                using var fs = File.OpenRead(filePath);
                if (fs.Length < BinaryFormatConstants.headerSize) return false;

                var header = new byte[BinaryFormatConstants.headerSize];
                ReadFully(fs, header, BinaryFormatConstants.headerSize);
                if(!ValidateHeader(header)) return false;

                var indexOffset = BitConverter.ToInt64(header, BinaryFormatConstants.indexPointerOffsetSize);
                if(indexOffset <= 0 || indexOffset >= fs.Length) return false;

                var indexSize = (int)(fs.Length - indexOffset);
                var indexBytes = new byte[indexSize];
                fs.Seek(indexOffset, SeekOrigin.Begin);
                ReadFully(fs, indexBytes, indexSize);
                var table = IndexTable.GetRootAsIndexTable(new ByteBuffer(indexBytes));
                return table.EntriesLength > 0;
            }
            catch {
                return false;
            }
        }

        private static bool ValidateHeader(byte[] header) {
            var magic = System.Text.Encoding.ASCII.GetString(header, 0, BinaryFormatConstants.fileIdentifier.Length);
            if(magic != BinaryFormatConstants.fileIdentifier) return false;

            var fileVersion = BitConverter.ToInt32(header, 4);
            return fileVersion == BinaryFormatConstants.version;
        }

        internal static List<ChunkEntry> ParseIndexEntries(IndexTable table) {
            var entries = new List<ChunkEntry>(table.EntriesLength);
            for(var i = 0; i < table.EntriesLength; i++) {
                var entry = table.Entries(i);
                if(entry.HasValue) {
                    var e = entry.Value;
                    entries.Add(new ChunkEntry(e.Id, e.Offset, e.Size, e.Type,
                        e.Timestamp, e.FrameCount, e.StreamId, e.HasEvents, e.DurationSeconds));
                }
            }

            return entries;
        }

        internal static ChunkEntry? FindLastEntry(List<ChunkEntry> entries, ChunkType type) {
            for(var i = entries.Count - 1; i >= 0; i--) {
                if(entries[i].type == type) return entries[i];
            }

            return null;
        }

        internal static byte[] ReadChunkBytes(Stream stream, ulong offset, uint size) {
            var bytes = new byte[size];
            stream.Seek((long)offset, SeekOrigin.Begin);
            ReadFully(stream, bytes, (int)size);
            return bytes;
        }

        internal static byte[] ReadChunkBytesInto(Stream stream, byte[] buffer, ulong offset, uint size) {
            if(buffer == null || buffer.Length < size)
                buffer = new byte[size];
            stream.Seek((long)offset, SeekOrigin.Begin);
            ReadFully(stream, buffer, (int)size);
            return buffer;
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
