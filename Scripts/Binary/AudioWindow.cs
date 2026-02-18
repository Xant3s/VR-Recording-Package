using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace VRRecorder.Binary {
    /// <summary>
    /// Manages a sliding window of loaded audio byte arrays.
    /// Thread-safe for concurrent read (decoding) and write (loading).
    /// </summary>
    public class AudioWindow {
        private readonly ConcurrentDictionary<int, byte[]> _loadedChunks;
        private readonly int _windowSize;
        private int _totalChunkCount;

        // Track memory usage for debugging
        private long _totalBytes;

        public AudioWindow(int windowSize) {
            _windowSize = windowSize;
            _loadedChunks = new ConcurrentDictionary<int, byte[]>();
        }

        public void SetTotalChunkCount(int totalChunks) {
            _totalChunkCount = totalChunks;
        }

        public bool IsLoaded(int chunkIndex) {
            return _loadedChunks.ContainsKey(chunkIndex);
        }

        /// <summary>
        /// Retrieves the raw Ogg data for a given chunk index.
        /// Returns null if not loaded.
        /// </summary>
        public byte[] GetChunkData(int chunkIndex) {
            if (_loadedChunks.TryGetValue(chunkIndex, out var data)) {
                return data;
            }
            return null;
        }

        /// <summary>
        /// Loads a chunk into the window.
        /// Thread-safe: can be called from background loader.
        /// </summary>
        public void LoadChunk(int chunkIndex, byte[] data) {
            if (chunkIndex < 0 || chunkIndex >= _totalChunkCount) return;

            // If replacing, subtract old size first
            if (_loadedChunks.TryGetValue(chunkIndex, out var oldData)) {
                Interlocked.Add(ref _totalBytes, -oldData.Length);
            }

            _loadedChunks[chunkIndex] = data;
            Interlocked.Add(ref _totalBytes, data.Length);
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
                if (_loadedChunks.TryRemove(key, out var data)) {
                    Interlocked.Add(ref _totalBytes, -data.Length);
                    evictedCount++;
                }
            }

            return evictedCount;
        }

        public void Clear() {
            _loadedChunks.Clear();
            Interlocked.Exchange(ref _totalBytes, 0);
        }

        public long GetTotalBytes() => Interlocked.Read(ref _totalBytes);
    }
}
