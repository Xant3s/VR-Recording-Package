using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace VRRecorder.Binary {
    /// <summary>
    /// Manages a sliding window of loaded audio byte arrays using ArrayPool.
    /// Thread-safe for concurrent read (decoding) and write (loading).
    /// </summary>
    public class AudioWindow {
        // specific tuple to hold buffer and its used size
        public struct AudioBuffer {
            public byte[] Data;
            public int Size;
        }

        private readonly ConcurrentDictionary<int, AudioBuffer> _loadedChunks;
        private readonly int _windowSize;
        private int _totalChunkCount;

        // Track memory usage for debugging
        private long _totalBytes;

        /// <summary>
        /// Signaled whenever a chunk is loaded. Seekers can wait on this
        /// instead of polling with Thread.Sleep.
        /// </summary>
        public readonly ManualResetEventSlim ChunkLoadedEvent = new ManualResetEventSlim(false);

        public AudioWindow(int windowSize) {
            _windowSize = windowSize;
            _loadedChunks = new ConcurrentDictionary<int, AudioBuffer>();
        }

        public void SetTotalChunkCount(int totalChunks) {
            _totalChunkCount = totalChunks;
        }

        public bool IsLoaded(int chunkIndex) {
            return _loadedChunks.ContainsKey(chunkIndex);
        }

        /// <summary>
        /// Retrieves the raw Ogg data for a given chunk index.
        /// Returns default (null field) if not loaded.
        /// </summary>
        public AudioBuffer GetChunkData(int chunkIndex) {
            if (_loadedChunks.TryGetValue(chunkIndex, out var data)) {
                return data;
            }
            return default;
        }

        /// <summary>
        /// Loads a chunk into the window.
        /// Takes ownership of the pooled array.
        /// Thread-safe: can be called from background loader.
        /// </summary>
        public void LoadChunk(int chunkIndex, byte[] data, int size) {
            if (chunkIndex < 0 || chunkIndex >= _totalChunkCount) {
                // Return to pool immediately if invalid
                ArrayPool<byte>.Shared.Return(data);
                return;
            }

            var newEntry = new AudioBuffer { Data = data, Size = size };

            // If replacing, return old buffer
            if (_loadedChunks.TryRemove(chunkIndex, out var oldEntry)) {
                Interlocked.Add(ref _totalBytes, -oldEntry.Size);
                ArrayPool<byte>.Shared.Return(oldEntry.Data);
            }

            _loadedChunks[chunkIndex] = newEntry;
            Interlocked.Add(ref _totalBytes, size);
            ChunkLoadedEvent.Set();
        }

        /// <summary>
        /// Evicts chunks that are outside the window [activeChunk, activeChunk + windowSize].
        /// Also evicts chunks far behind the active chunk.
        /// Returns number of evicted chunks.
        /// </summary>
        public int Evict(int activeChunkIndex) {
            int evictedCount = 0;
            var keys = _loadedChunks.Keys;

            foreach (var key in keys) {
                // Keep if within window [active, active + window]
                if (key >= activeChunkIndex && key <= activeChunkIndex + _windowSize) continue;

                // Also keep a small buffer behind [active - 2, active] for continuity
                if (key >= activeChunkIndex - 2 && key < activeChunkIndex) continue;

                // Evict
                if (_loadedChunks.TryRemove(key, out var entry)) {
                    Interlocked.Add(ref _totalBytes, -entry.Size);
                    ArrayPool<byte>.Shared.Return(entry.Data);
                    evictedCount++;
                }
            }

            return evictedCount;
        }

        public void Clear() {
            foreach (var entry in _loadedChunks.Values) {
                ArrayPool<byte>.Shared.Return(entry.Data);
            }
            _loadedChunks.Clear();
            Interlocked.Exchange(ref _totalBytes, 0);
            ChunkLoadedEvent.Dispose();
        }

        public long GetTotalBytes() => Interlocked.Read(ref _totalBytes);
    }
}
