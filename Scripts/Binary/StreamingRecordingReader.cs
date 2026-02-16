using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Google.FlatBuffers;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Streaming binary recording reader that keeps a FileStream open during replay.
    /// Reads metadata and frames eagerly, but defers audio data loading until requested.
    /// </summary>
    public class StreamingRecordingReader : IDisposable {
        private const string FILE_IDENTIFIER = "VRRC";

        private readonly FileStream _fileStream;
        private readonly List<(ulong id, ulong offset, uint size, ChunkType type)> _indexEntries;
        private readonly HashSet<ulong> _annotationChunkIds;
        private readonly Dictionary<ulong, MotionData> _annotationCache;
        private bool _disposed;

        public IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> IndexEntries => _indexEntries;

        /// <summary>
        /// Opens a .binrec file, reads the index table, reads metadata and frame batches,
        /// and populates a MotionData with everything except audio byte data.
        /// Audio entries are created with metadata only (data = null).
        /// </summary>
        public StreamingRecordingReader(string filePath, out MotionData motionData) {
            _fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            _indexEntries = new List<(ulong id, ulong offset, uint size, ChunkType type)>();
            _annotationChunkIds = new HashSet<ulong>();
            _annotationCache = new Dictionary<ulong, MotionData>();
            motionData = new MotionData();

            // Read 16-byte header
            var header = new byte[16];
            _fileStream.Read(header, 0, 16);
            var magic = Encoding.ASCII.GetString(header, 0, 4);
            if (magic != FILE_IDENTIFIER) throw new Exception("Invalid file identifier");
            long indexOffset = BitConverter.ToInt64(header, 8);

            // Read index table
            var indexSize = (int)(_fileStream.Length - indexOffset);
            var indexBytes = new byte[indexSize];
            _fileStream.Seek(indexOffset, SeekOrigin.Begin);
            _fileStream.Read(indexBytes, 0, indexSize);

            var indexBuf = new ByteBuffer(indexBytes);
            var indexTable = IndexTable.GetRootAsIndexTable(indexBuf);

            for (int i = 0; i < indexTable.EntriesLength; i++) {
                var e = indexTable.Entries(i);
                if (e.HasValue) {
                    _indexEntries.Add((e.Value.Id, e.Value.Offset, e.Value.Size, e.Value.Type));
                }
            }

            // Pass 1: Read metadata to collect annotation chunk IDs
            foreach (var entry in _indexEntries) {
                if (entry.type != ChunkType.Metadata) continue;
                var chunkBytes = ReadChunkBytes(entry.offset, entry.size);
                var buf = new ByteBuffer(chunkBytes);
                var meta = Metadata.GetRootAsMetadata(buf);
                BinaryRecordingSerializer.ReadMetadata(meta, motionData);

                BinaryRecordingSerializer.CollectAnnotationChunkIds(motionData.commentaries, _annotationChunkIds);
                BinaryRecordingSerializer.CollectAnnotationChunkIds(motionData.insertions, _annotationChunkIds);
            }

            // Pass 2: Read frame batches (skip annotation chunks), populate audio metadata only
            foreach (var entry in _indexEntries) {
                if (entry.type == ChunkType.Metadata) continue;
                if (_annotationChunkIds.Contains(entry.id)) continue;

                switch (entry.type) {
                    case ChunkType.FrameBatch:
                        var fbBytes = ReadChunkBytes(entry.offset, entry.size);
                        var fbBuf = new ByteBuffer(fbBytes);
                        BinaryRecordingSerializer.ReadFrameBatch(FrameBatch.GetRootAsFrameBatch(fbBuf), motionData);
                        break;

                    case ChunkType.Audio:
                        var audioBytes = ReadChunkBytes(entry.offset, entry.size);
                        var audioBuf = new ByteBuffer(audioBytes);
                        var audioChunk = AudioChunk.GetRootAsAudioChunk(audioBuf);
                        // Only store metadata, not the actual audio bytes
                        var existing = motionData.audioRecordings.Find(a => a.fileName == audioChunk.FileName);
                        if (existing != null) {
                            // Update duration for multi-chunk audio
                            existing.durationInSeconds = audioChunk.DurationSeconds;
                        } else {
                            motionData.audioRecordings.Add(new Core.AudioRecording {
                                timestamp = audioChunk.Timestamp,
                                durationInSeconds = audioChunk.DurationSeconds,
                                fileName = audioChunk.FileName,
                                data = null // Lazy — loaded on demand
                            });
                        }
                        break;
                }
            }
        }

        /// <summary>
        /// Reads and concatenates all audio chunk data for the given fileName.
        /// Called lazily by AudioReplay when playback reaches that audio.
        /// </summary>
        public byte[] ReadAudioData(string fileName) {
            var segments = new List<byte[]>();

            foreach (var entry in _indexEntries) {
                if (entry.type != ChunkType.Audio) continue;
                if (_annotationChunkIds.Contains(entry.id)) continue;

                var chunkBytes = ReadChunkBytes(entry.offset, entry.size);
                var buf = new ByteBuffer(chunkBytes);
                var audioChunk = AudioChunk.GetRootAsAudioChunk(buf);

                if (audioChunk.FileName != fileName) continue;

                segments.Add(audioChunk.GetDataArray());
            }

            if (segments.Count == 0) return null;
            if (segments.Count == 1) return segments[0];

            // Concatenate
            int totalLength = 0;
            foreach (var seg in segments) totalLength += seg.Length;
            var combined = new byte[totalLength];
            int offset = 0;
            foreach (var seg in segments) {
                Buffer.BlockCopy(seg, 0, combined, offset, seg.Length);
                offset += seg.Length;
            }
            return combined;
        }

        /// <summary>
        /// Reads only the chunks belonging to the given annotation (audio + frames)
        /// and returns a new MotionData. Replaces the old File.ReadAllBytes + DeserializeAnnotation pattern.
        /// </summary>
        public MotionData ReadAnnotationData(Core.Annotation annotation) {
            if (annotation.chunkIds == null || annotation.chunkIds.Count == 0) return new MotionData();

            // Return cached data if available (avoids repeated disk I/O for the same annotation)
            var cacheKey = annotation.chunkIds[0];
            if (_annotationCache.TryGetValue(cacheKey, out var cached)) return cached;

            var annotationData = new MotionData();
            var targetIds = new HashSet<ulong>(annotation.chunkIds);

            foreach (var entry in _indexEntries) {
                if (!targetIds.Contains(entry.id)) continue;

                var chunkBytes = ReadChunkBytes(entry.offset, entry.size);
                var buf = new ByteBuffer(chunkBytes);

                switch (entry.type) {
                    case ChunkType.Audio:
                        BinaryRecordingSerializer.ReadAudioChunk(AudioChunk.GetRootAsAudioChunk(buf), annotationData);
                        break;
                    case ChunkType.FrameBatch:
                        BinaryRecordingSerializer.ReadFrameBatch(FrameBatch.GetRootAsFrameBatch(buf), annotationData);
                        break;
                }
            }

            annotationData.firstFrameTimestamp = annotation.timestamp;
            annotationData.clipLengthInSeconds = annotation.durationInSeconds;
            annotationData.framesPerSecond = 30;
            if (annotationData.frames.Count > 0) {
                annotationData.totalFrameCount = annotationData.frames.Count;
                annotationData.lastFrameTimestamp = annotationData.frames[^1].timestamp;
            }

            _annotationCache[cacheKey] = annotationData;
            return annotationData;
        }

        private byte[] ReadChunkBytes(ulong offset, uint size) {
            var bytes = new byte[size];
            _fileStream.Seek((long)offset, SeekOrigin.Begin);
            _fileStream.Read(bytes, 0, (int)size);
            return bytes;
        }

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;
            _fileStream?.Dispose();
        }
    }
}
