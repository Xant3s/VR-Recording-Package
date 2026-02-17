using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Google.FlatBuffers;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Streaming binary recording reader using a producer-consumer pattern.
    /// Producer (background thread) reads chunks from disk and deserializes them.
    /// Consumer (main thread) calls DrainResults() to populate MotionData progressively.
    /// Metadata is read synchronously in the constructor for immediate UI display.
    /// </summary>
    public class StreamingRecordingReader : IDisposable {
        private const string FILE_IDENTIFIER = "VRRC";
        private const int POOL_SIZE = 8;
        private const int TARGET_BUFFER_SIZE = 128 * 1024; // 128KB, matches writer chunk target
        private const int RESULT_QUEUE_CAPACITY = 16;

        // IO
        private readonly FileStream _fileStream;
        private readonly object _fileStreamLock = new object();

        // Index
        private readonly List<(ulong id, ulong offset, uint size, ChunkType type)> _indexEntries;
        private readonly HashSet<ulong> _annotationChunkIds;

        // Annotation pre-loading
        private readonly List<Core.Annotation> _allAnnotations;
        private readonly Dictionary<ulong, MotionData> _annotationCache;
        private readonly object _annotationCacheLock = new object();

        // Producer-consumer
        private readonly BlockingCollection<IReadResult> _resultQueue;
        private readonly ReadBufferPool _bufferPool;
        private readonly Task _producerTask;
        private readonly CancellationTokenSource _cts;

        // State
        private bool _disposed;
        private volatile bool _producerDone;
        private volatile int _loadedFrameCount;

        /// <summary>
        /// True when the background thread has finished AND DrainResults has processed all results.
        /// </summary>
        public bool IsFullyLoaded => _producerDone && _resultQueue.Count == 0;

        /// <summary>
        /// Number of frames that have been loaded and drained into MotionData.frames.
        /// Updated on main thread by DrainResults().
        /// </summary>
        public int LoadedFrameCount => _loadedFrameCount;

        public IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> IndexEntries => _indexEntries;

        /// <summary>
        /// Opens a .binrec file. Reads header, index table, and metadata synchronously.
        /// Starts a background thread to stream FrameBatch and Audio chunks.
        /// Call DrainResults() each frame to populate the MotionData with streamed data.
        /// </summary>
        public StreamingRecordingReader(string filePath, out MotionData motionData) {
            _fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            _indexEntries = new List<(ulong id, ulong offset, uint size, ChunkType type)>();
            _annotationChunkIds = new HashSet<ulong>();
            _allAnnotations = new List<Core.Annotation>();
            _annotationCache = new Dictionary<ulong, MotionData>();
            _cts = new CancellationTokenSource();

            motionData = new MotionData();

            // ---- SYNCHRONOUS: Header + Index + Metadata ----
            ReadHeaderAndIndex();
            ReadAllMetadata(motionData);

            // ---- ASYNC: Start background producer for frames + audio + annotations ----
            _bufferPool = new ReadBufferPool(POOL_SIZE, TARGET_BUFFER_SIZE);
            _resultQueue = new BlockingCollection<IReadResult>(RESULT_QUEUE_CAPACITY);
            _producerTask = Task.Run(() => ProducerLoop(_cts.Token));
        }

        #region Synchronous Initialization (Constructor)

        private void ReadHeaderAndIndex() {
            Debug.Log($"[StreamingRecordingReader] Reading Header at 0 (ReadHeaderAndIndex)");
            var header = new byte[16];
            _fileStream.Read(header, 0, 16);
            var magic = Encoding.ASCII.GetString(header, 0, 4);
            if (magic != FILE_IDENTIFIER) throw new Exception("Invalid file identifier");
            long indexOffset = BitConverter.ToInt64(header, 8);

            var indexSize = (int)(_fileStream.Length - indexOffset);
            var indexBytes = new byte[indexSize];
            Debug.Log($"[StreamingRecordingReader] Seeking to {indexOffset} (Index Table)");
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
        }

        private void ReadAllMetadata(MotionData motionData) {
            foreach (var entry in _indexEntries) {
                if (entry.type != ChunkType.Metadata) continue;
                var chunkBytes = ReadChunkBytesLocked(entry.offset, entry.size);
                var buf = new ByteBuffer(chunkBytes);
                var meta = Metadata.GetRootAsMetadata(buf);
                BinaryRecordingSerializer.ReadMetadata(meta, motionData);

                BinaryRecordingSerializer.CollectAnnotationChunkIds(motionData.commentaries, _annotationChunkIds);
                BinaryRecordingSerializer.CollectAnnotationChunkIds(motionData.insertions, _annotationChunkIds);
            }

            // Store annotation references for background pre-loading
            _allAnnotations.AddRange(motionData.commentaries);
            _allAnnotations.AddRange(motionData.insertions);
        }

        #endregion

        #region Producer Loop (Background Thread)

        private void ProducerLoop(CancellationToken ct) {
            try {
                // Phase 1: Read main recording chunks (FrameBatch + Audio, skip metadata & annotations)
                foreach (var entry in _indexEntries) {
                    if (ct.IsCancellationRequested) return;
                    if (entry.type == ChunkType.Metadata) continue;
                    if (_annotationChunkIds.Contains(entry.id)) continue;

                    switch (entry.type) {
                        case ChunkType.FrameBatch:
                            ReadFrameBatchChunk(entry, ct);
                            break;
                        case ChunkType.Audio:
                            ReadAudioChunk(entry, ct);
                            break;
                    }
                }

                // Phase 2: Pre-load annotation data (commentaries + insertions)
                foreach (var annotation in _allAnnotations) {
                    if (ct.IsCancellationRequested) return;
                    if (annotation.chunkIds == null || annotation.chunkIds.Count == 0) continue;

                    var cacheKey = annotation.chunkIds[0];

                    // Skip if already cached (e.g. from a synchronous fallback call)
                    lock (_annotationCacheLock) {
                        if (_annotationCache.ContainsKey(cacheKey)) continue;
                    }

                    var targetIds = new HashSet<ulong>(annotation.chunkIds);
                    var annotationData = LoadAnnotationChunksInternal(targetIds);

                    // Finalize annotation MotionData
                    annotationData.firstFrameTimestamp = annotation.timestamp;
                    annotationData.clipLengthInSeconds = annotation.durationInSeconds;
                    annotationData.framesPerSecond = 30;
                    if (annotationData.frames.Count > 0) {
                        annotationData.totalFrameCount = annotationData.frames.Count;
                        annotationData.lastFrameTimestamp = annotationData.frames[^1].timestamp;
                    }

                    _resultQueue.Add(new AnnotationCacheResult {
                        CacheKey = cacheKey,
                        Data = annotationData
                    }, ct);
                }

                // Signal completion
                _resultQueue.Add(new CompletionResult(), ct);
            }
            catch (OperationCanceledException) {
                // Normal cancellation during Dispose
            }
            catch (Exception e) {
                Debug.LogError($"[StreamingRecordingReader] Producer loop error: {e}");
                try { _resultQueue.Add(new CompletionResult(), CancellationToken.None); }
                catch { /* best effort */ }
            }
            finally {
                _producerDone = true;
            }
        }

        private void ReadFrameBatchChunk((ulong id, ulong offset, uint size, ChunkType type) entry, CancellationToken ct) {
            var buffer = _bufferPool.Acquire((int)entry.size);
            try {
                ReadIntoBufferLocked(entry.offset, buffer, (int)entry.size);

                // FlatBuffers requires a correctly-sized array for offset calculations.
                // If pooled buffer is larger than chunk, create a correctly-sized copy.
                byte[] chunkBytes;
                if (buffer.Length == (int)entry.size) {
                    chunkBytes = buffer;
                } else {
                    chunkBytes = new byte[entry.size];
                    Buffer.BlockCopy(buffer, 0, chunkBytes, 0, (int)entry.size);
                }

                var fbBuf = new ByteBuffer(chunkBytes);
                var batch = FrameBatch.GetRootAsFrameBatch(fbBuf);
                var frames = new List<Core.Frame>(batch.FramesLength);
                for (int i = 0; i < batch.FramesLength; i++) {
                    var frame = batch.Frames(i);
                    if (frame.HasValue) {
                        frames.Add(BinaryRecordingSerializer.ReadFrame(frame.Value));
                    }
                }

                _resultQueue.Add(new FrameBatchResult { Frames = frames }, ct);
            }
            finally {
                _bufferPool.Release(buffer);
            }
        }

        private void ReadAudioChunk((ulong id, ulong offset, uint size, ChunkType type) entry, CancellationToken ct) {
            var buffer = _bufferPool.Acquire((int)entry.size);
            try {
                ReadIntoBufferLocked(entry.offset, buffer, (int)entry.size);

                byte[] chunkBytes;
                if (buffer.Length == (int)entry.size) {
                    chunkBytes = buffer;
                } else {
                    chunkBytes = new byte[entry.size];
                    Buffer.BlockCopy(buffer, 0, chunkBytes, 0, (int)entry.size);
                }

                var fbBuf = new ByteBuffer(chunkBytes);
                var audioChunk = AudioChunk.GetRootAsAudioChunk(fbBuf);

                _resultQueue.Add(new AudioDataResult {
                    Timestamp = audioChunk.Timestamp,
                    DurationSeconds = audioChunk.DurationSeconds,
                    FileName = audioChunk.FileName,
                    Data = audioChunk.GetDataArray() // Copies the audio bytes out
                }, ct);
            }
            finally {
                _bufferPool.Release(buffer);
            }
        }

        #endregion

        #region Consumer API (Main Thread)

        /// <summary>
        /// Drains all available results from the background thread into the MotionData.
        /// Call this once per frame from ReplayManager.Update().
        /// Returns true if new frames were added this call.
        /// </summary>
        public bool DrainResults(MotionData motionData) {
            bool addedFrames = false;

            while (_resultQueue.TryTake(out var result)) {
                switch (result) {
                    case FrameBatchResult fbr:
                        motionData.frames.AddRange(fbr.Frames);
                        _loadedFrameCount = motionData.frames.Count;
                        addedFrames = true;
                        break;

                    case AudioDataResult adr:
                        var existing = motionData.audioRecordings.Find(a => a.fileName == adr.FileName);
                        if (existing != null) {
                            // Concatenate multi-chunk audio data
                            if (existing.data == null) {
                                existing.data = adr.Data;
                            } else {
                                var combined = new byte[existing.data.Length + adr.Data.Length];
                                Buffer.BlockCopy(existing.data, 0, combined, 0, existing.data.Length);
                                Buffer.BlockCopy(adr.Data, 0, combined, existing.data.Length, adr.Data.Length);
                                existing.data = combined;
                            }
                            existing.durationInSeconds = adr.DurationSeconds;
                        } else {
                            motionData.audioRecordings.Add(new Core.AudioRecording {
                                timestamp = adr.Timestamp,
                                durationInSeconds = adr.DurationSeconds,
                                fileName = adr.FileName,
                                data = adr.Data
                            });
                        }
                        break;

                    case AnnotationCacheResult acr:
                        lock (_annotationCacheLock) {
                            _annotationCache[acr.CacheKey] = acr.Data;
                        }
                        break;

                    case CompletionResult:
                        // All chunks have been read by the background thread
                        break;
                }
            }

            return addedFrames;
        }

        #endregion

        #region Lazy Data Access (Synchronous Fallbacks)

        /// <summary>
        /// Reads and concatenates all audio chunk data for the given fileName.
        /// This is a synchronous fallback. In normal streaming flow, audio data
        /// arrives via DrainResults processing AudioDataResult entries.
        /// </summary>
        public byte[] ReadAudioData(string fileName) {
            var segments = new List<byte[]>();

            foreach (var entry in _indexEntries) {
                if (entry.type != ChunkType.Audio) continue;
                if (_annotationChunkIds.Contains(entry.id)) continue;

                var chunkBytes = ReadChunkBytesLocked(entry.offset, entry.size);
                var buf = new ByteBuffer(chunkBytes);
                var audioChunk = AudioChunk.GetRootAsAudioChunk(buf);

                if (audioChunk.FileName != fileName) continue;
                segments.Add(audioChunk.GetDataArray());
            }

            if (segments.Count == 0) return null;
            if (segments.Count == 1) return segments[0];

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
        /// Reads annotation data. Checks cache first (may have been pre-loaded by background thread
        /// and drained via DrainResults). Falls back to synchronous read if not cached yet.
        /// </summary>
        public MotionData ReadAnnotationData(Core.Annotation annotation) {
            if (annotation.chunkIds == null || annotation.chunkIds.Count == 0) return new MotionData();

            var cacheKey = annotation.chunkIds[0];

            lock (_annotationCacheLock) {
                if (_annotationCache.TryGetValue(cacheKey, out var cached)) return cached;
            }

            // Synchronous fallback — same behavior as old implementation
            var targetIds = new HashSet<ulong>(annotation.chunkIds);
            var annotationData = LoadAnnotationChunksInternal(targetIds);

            annotationData.firstFrameTimestamp = annotation.timestamp;
            annotationData.clipLengthInSeconds = annotation.durationInSeconds;
            annotationData.framesPerSecond = 30;
            if (annotationData.frames.Count > 0) {
                annotationData.totalFrameCount = annotationData.frames.Count;
                annotationData.lastFrameTimestamp = annotationData.frames[^1].timestamp;
            }

            lock (_annotationCacheLock) {
                _annotationCache[cacheKey] = annotationData;
            }
            return annotationData;
        }

        /// <summary>
        /// Reads only the chunks matching targetIds and assembles a MotionData.
        /// Used by both the background thread (annotation pre-loading) and synchronous fallback.
        /// Thread-safe: uses _fileStreamLock for all file reads.
        /// </summary>
        private MotionData LoadAnnotationChunksInternal(HashSet<ulong> targetIds) {
            var annotationData = new MotionData();

            foreach (var entry in _indexEntries) {
                if (!targetIds.Contains(entry.id)) continue;

                var chunkBytes = ReadChunkBytesLocked(entry.offset, entry.size);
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

            return annotationData;
        }

        #endregion

        #region File I/O Helpers

        /// <summary>
        /// Thread-safe chunk read. Allocates a new byte[] of exact size.
        /// Used by constructor (single-threaded) and synchronous fallbacks.
        /// </summary>
        private byte[] ReadChunkBytesLocked(ulong offset, uint size) {
            lock (_fileStreamLock) {
                Debug.Log($"[StreamingRecordingReader] Seeking to {offset} (ReadChunkBytesLocked)");
                var bytes = new byte[size];
                _fileStream.Seek((long)offset, SeekOrigin.Begin);
                _fileStream.Read(bytes, 0, (int)size);
                return bytes;
            }
        }

        /// <summary>
        /// Thread-safe read into an existing buffer.
        /// Used by the background producer thread with pooled buffers.
        /// </summary>
        private void ReadIntoBufferLocked(ulong offset, byte[] buffer, int count) {
            lock (_fileStreamLock) {
                Debug.Log($"[StreamingRecordingReader] Seeking to {offset} (ReadIntoBufferLocked)");
                _fileStream.Seek((long)offset, SeekOrigin.Begin);
                _fileStream.Read(buffer, 0, count);
            }
        }

        #endregion

        #region Result Types

        private interface IReadResult { }

        private class FrameBatchResult : IReadResult {
            public List<Core.Frame> Frames;
        }

        private class AudioDataResult : IReadResult {
            public float Timestamp;
            public float DurationSeconds;
            public string FileName;
            public byte[] Data;
        }

        private class AnnotationCacheResult : IReadResult {
            public ulong CacheKey;
            public MotionData Data;
        }

        private class CompletionResult : IReadResult { }

        #endregion

        #region Dispose

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;

            _cts.Cancel();

            // Allow the producer to exit its blocking Add() calls
            // by marking the collection as complete for adding
            try { _resultQueue?.CompleteAdding(); } catch { }

            try {
                _producerTask?.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException) {
                // Expected when cancelled
            }

            // Drain any remaining results to prevent leaks
            if (_resultQueue != null) {
                while (_resultQueue.TryTake(out _)) { }
            }

            _fileStream?.Dispose();
            _cts?.Dispose();
            _resultQueue?.Dispose();
        }

        #endregion
    }
}
