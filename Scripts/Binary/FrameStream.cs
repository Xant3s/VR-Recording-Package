using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Google.FlatBuffers;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Serves frames from a .rec file using a sliding window.
    /// </summary>
    public class FrameStream : IStream {
        private ChunkMap _chunkMap;
        private readonly FrameWindow _window;
        private readonly ReadBufferPool _bufferPool;
        private readonly IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> _indexEntries;
        private readonly FileStream _fileStream;
        private readonly object _fileStreamLock;

        private volatile int _playbackFrameIndex;
        private int _loadedFrameCount;
        
        // Configuration
        private const int WINDOW_AHEAD = 1800; // 60s at 30fps

        public FrameWindow Window => _window;
        public ChunkMap ChunkMap => _chunkMap;

        public FrameStream(
            ChunkMap chunkMap,
            ReadBufferPool bufferPool,
            IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> indexEntries,
            FileStream fileStream,
            object fileStreamLock) {
            
            _chunkMap = chunkMap;
            _bufferPool = bufferPool;
            _indexEntries = indexEntries;
            _fileStream = fileStream;
            _fileStreamLock = fileStreamLock;

            _window = new FrameWindow(WINDOW_AHEAD);
            _window.SetTotalFrameCount(chunkMap.TotalFrameCount);
        }

        public void UpdatePosition(float time, int frameIndex) {
            _playbackFrameIndex = frameIndex;
            _window.UpdateWindow(frameIndex);
        }

        public void UpdateChunkMap(ChunkMap newMap) {
            _chunkMap = newMap;
            _window.SetTotalFrameCount(newMap.TotalFrameCount);
        }

        public void Service(CancellationToken ct) {
            if (_chunkMap == null || _chunkMap.Chunks.Length == 0) return;

            int centerFrame = _playbackFrameIndex;
            
            // Calculate window range
            // We clamp centerChunk to 0 just in case
            int centerChunk = _chunkMap.GetChunkIndexForFrame(Math.Min(centerFrame, _chunkMap.TotalFrameCount - 1));
            if (centerChunk < 0) centerChunk = 0;
            
            int winEnd = Math.Min(_chunkMap.TotalFrameCount, centerFrame + WINDOW_AHEAD);
            var (_, lastChunk) = _chunkMap.GetChunksForRange(centerFrame, winEnd);

            // Load center chunk first
            if (!_window.IsChunkLoaded(centerChunk)) {
                LoadChunkIntoWindow(centerChunk, ct);
            }

            // Load ahead
            for (int c = centerChunk + 1; c <= lastChunk; c++) {
                if (ct.IsCancellationRequested) return;

                if (!_window.IsChunkLoaded(c)) {
                    LoadChunkIntoWindow(c, ct);
                }
            }
        }

        public void Evict() {
            _window.Evict(_chunkMap);
        }

        public void Dispose() {
            _window.Clear();
        }

        private void LoadChunkIntoWindow(int chunkIdx, CancellationToken ct) {
            if (ct.IsCancellationRequested) return;

            var chunkInfo = _chunkMap.Chunks[chunkIdx];
            var entry = _indexEntries[chunkInfo.indexEntryIdx];

            var buffer = _bufferPool.Acquire((int)entry.size);
            try {
                // Read
                lock (_fileStreamLock) {
                    _fileStream.Seek((long)entry.offset, SeekOrigin.Begin);
                    _fileStream.Read(buffer, 0, (int)entry.size);
                }

                // Copy to exact array if needed or use pooled buffer directly
                var fbBuf = new ByteBuffer(buffer, 0); // Assuming 0 offset in pooled buffer
                var batch = FrameBatch.GetRootAsFrameBatch(fbBuf);
                var frames = new List<Core.Frame>(batch.FramesLength);
                for (int i = 0; i < batch.FramesLength; i++) {
                    var frame = batch.Frames(i);
                    if (frame.HasValue) {
                        // Use pooled frame from window
                        var pooledFrame = _window.AcquireFrame();
                        BinaryRecordingSerializer.ReadFrameInto(frame.Value, pooledFrame);
                        frames.Add(pooledFrame);
                    }
                }

                _window.LoadBatch(chunkInfo.startFrame, frames, chunkIdx);
                Interlocked.Add(ref _loadedFrameCount, frames.Count);
            }
            finally {
                _bufferPool.Release(buffer);
            }
        }
    }
}
