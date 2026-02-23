using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Google.FlatBuffers;
using UnityEngine;

namespace VRRecorder.Binary {
    /// <summary>
    /// Serves audio chunks from a .rec file using a sliding window.
    /// </summary>
    public class AudioStream : IStream {
        private ChunkMap _chunkMap;
        private readonly AudioWindow _window;
        private readonly ReadBufferPool _bufferPool;
        private readonly IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> _indexEntries;
        private readonly FileStream _fileStream;
        private readonly object _fileStreamLock;
        
        private float _currentTime;
        private readonly ConcurrentQueue<int> _urgentRequests = new();

        public AudioWindow Window => _window;
        public ChunkMap ChunkMap => _chunkMap;

        public AudioStream(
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

            _window = new AudioWindow(10); // Keep approx 10 chunks
            _window.SetTotalChunkCount(chunkMap.AudioChunks.Length);
        }

        public void UpdatePosition(float time, int frameIndex) {
            _currentTime = time;
        }

        public void UpdateChunkMap(ChunkMap newMap) {
            _chunkMap = newMap;
            _window.SetTotalChunkCount(newMap.AudioChunks.Length);
        }

        public void RequestChunk(int chunkIndex) {
            _urgentRequests.Enqueue(chunkIndex);
        }

        public void Service(CancellationToken ct) {
            if (_chunkMap == null || _chunkMap.AudioChunks.Length == 0) return;

            // 1. Urgent requests
            while (_urgentRequests.TryDequeue(out var idx)) {
                if (!_window.IsLoaded(idx)) {
                    LoadAudioChunkIntoWindow(idx, ct);
                }
            }

            // 2. Sliding Window (Preload based on time)
            float time = _currentTime;
            
            var uniqueFiles = new HashSet<string>();
            foreach(var ac in _chunkMap.AudioChunks) uniqueFiles.Add(ac.fileName);

            foreach (var fileName in uniqueFiles) {
                // Find chunk at current time
                int startChunk = _chunkMap.GetAudioChunkIndexForTime(fileName, time);
                if (startChunk < 0) continue;

                // Load a few chunks ahead
                for (int i = 0; i < 5; i++) {
                    int cIdx = startChunk + i;
                    if (cIdx >= _chunkMap.AudioChunks.Length) break;
                    if (_chunkMap.AudioChunks[cIdx].fileName != fileName) continue; 
                    
                    if (!_window.IsLoaded(cIdx)) {
                        LoadAudioChunkIntoWindow(cIdx, ct);
                    }
                }

                _window.Evict(startChunk); 
            }
        }

        public void Evict() {
            // Audio eviction is handled in Service because it depends on "startChunk" which is calculated there
        }

        public void Dispose() {
            _window.Clear();
        }

        private void LoadAudioChunkIntoWindow(int chunkIdx, CancellationToken ct) {
            if (ct.IsCancellationRequested) return;

            var audioInfo = _chunkMap.AudioChunks[chunkIdx];
            var entry = _indexEntries[audioInfo.indexEntryIdx];

            // Strict Pooling
            // 1. Read file into temp buffer
            var fileBuffer = _bufferPool.Acquire((int)entry.size);
            try {
                lock (_fileStreamLock) {
                    _fileStream.Seek((long)entry.offset, SeekOrigin.Begin);
                    _fileStream.Read(fileBuffer, 0, (int)entry.size);
                }

                var fbBuf = new ByteBuffer(fileBuffer, 0);
                var audioChunk = AudioChunk.GetRootAsAudioChunk(fbBuf);
                
                // 2. Allocate pooled buffer for data
                int dataLen = audioChunk.DataLength;
                var pooledData = System.Buffers.ArrayPool<byte>.Shared.Rent(dataLen);
                
                // 3. Copy payload
                // AudioChunk.Data is a vector of bytes. 
                // We use manual copy or GetDataBytes if available to avoid allocations.
                
                var chunkData = audioChunk.GetDataBytes();
                if (chunkData.HasValue) {
                     Array.Copy(chunkData.Value.Array, chunkData.Value.Offset, pooledData, 0, dataLen);
                }
                else {
                    // Fallback
                    for(int i=0; i<dataLen; i++) pooledData[i] = audioChunk.Data(i);
                }

                _window.LoadChunk(chunkIdx, pooledData, dataLen);
            }
            finally {
                _bufferPool.Release(fileBuffer);
            }
        }
    }
}
