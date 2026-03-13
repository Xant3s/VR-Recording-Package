using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    using AudioChunkAction = Action<PlaybackChunkInfo, StreamingRecordingReader.AudioChunkData>;

    /// <summary>
    /// Thread-safe cache of loaded frame batches and audio chunks.
    /// Owns the stateLock and all eviction/query logic.
    /// </summary>
    public class ChunkStore {
        private readonly object stateLock = new();
        private readonly FrameBatchPool batchPool;
        private readonly AudioRawBufferPool audioPool;
        private readonly Dictionary<int, ReplayFrameBatch> loadedBatches = new();
        private readonly Dictionary<int, StreamingRecordingReader.AudioChunkData> loadedAudio = new();
        private readonly HashSet<int> loadingOrLoadedChunks = new();
        private AudioChunkAction onAudioChunkLoaded;

        
        public ChunkStore(FrameBatchPool batchPool, AudioRawBufferPool audioPool) {
            this.batchPool = batchPool;
            this.audioPool = audioPool;
        }

        /// <summary>
        /// Atomically evicts chunks, enqueues new work, and signals the worker.
        /// </summary>
        public void UpdateWindow(List<PlaybackChunkInfo> toLoad, List<PlaybackChunkInfo> toEvict,
            ConcurrentQueue<PlaybackChunkInfo> loadQueue, ManualResetEventSlim workSignal) {
            lock(stateLock) {
                foreach(var chunk in toEvict) {
                    EvictChunk(chunk.timelineIndex);
                }

                var addedWork = false;
                foreach(var chunk in toLoad) {
                    if(loadingOrLoadedChunks.Add(chunk.timelineIndex)) {
                        loadQueue.Enqueue(chunk);
                        addedWork = true;
                    }
                }

                if(addedWork) {
                    workSignal.Set();
                }
            }
        }

        public ReplayFrameBatch GetBatchForFrame(int globalFrameIndex, string annotationName, PlaybackChunkInfo[] chunks, out int localIndex) {
            lock(stateLock) {
                foreach(var (key, batch) in loadedBatches) {
                    var info = chunks[key];
                    if(!IsAnnotationMatch(annotationName, info)) {
                        continue;
                    }

                    if(IsFrameInBatch(globalFrameIndex, batch, out var index)) {
                        localIndex = index;
                        return batch;
                    }
                }
            }

            localIndex = -1;
            return null;
        }

        public Core.Frame? GetFrame(int globalFrameIndex, PlaybackChunkInfo[] chunks, string annotationName = null) {
            var batch = GetBatchForFrame(globalFrameIndex, annotationName, chunks, out var localIndex);
            return batch?.frames[localIndex];
        }

        public bool TryGetAudioChunk(int timelineIndex, out StreamingRecordingReader.AudioChunkData data) {
            lock(stateLock) {
                return loadedAudio.TryGetValue(timelineIndex, out data);
            }
        }

        public bool IsAudioLoaded(int timelineIndex) {
            lock(stateLock) {
                return loadedAudio.ContainsKey(timelineIndex);
            }
        }

        public void StoreFrameBatch(PlaybackChunkInfo info, ReplayFrameBatch decodedBatch) {
            lock(stateLock) {
                if(loadingOrLoadedChunks.Contains(info.timelineIndex)) {
                    loadedBatches[info.timelineIndex] = decodedBatch;
                }
                else {
                    batchPool.Release(decodedBatch);
                }
            }
        }

        public void StoreAudioChunk(PlaybackChunkInfo info, StreamingRecordingReader.AudioChunkData pooledData) {
            lock(stateLock) {
                if(loadingOrLoadedChunks.Contains(info.timelineIndex)) {
                    loadedAudio[info.timelineIndex] = pooledData;
                }
                else {
                    audioPool.Release(pooledData);
                    return;
                }

                onAudioChunkLoaded?.Invoke(info, pooledData);
            }
        }

        public void SubscribeToAudioChunks(AudioChunkAction callback, PlaybackChunkInfo[] chunks) {
            lock(stateLock) {
                var sortedIndices = new List<int>(loadedAudio.Keys);
                sortedIndices.Sort();
                foreach(var index in sortedIndices) {
                    callback(chunks[index], loadedAudio[index]);
                }

                onAudioChunkLoaded += callback;
            }
        }

        public void UnsubscribeFromAudioChunks(AudioChunkAction callback) {
            lock(stateLock) {
                onAudioChunkLoaded -= callback;
            }
        }

        /// <summary>
        /// Evicts all cached chunks, drains the load queue, and resets the tracking state.
        /// </summary>
        public void Reset(SlidingWindow slidingWindow, List<PlaybackChunkInfo> toEvict,
            ConcurrentQueue<PlaybackChunkInfo> loadQueue) {
            lock(stateLock) {
                slidingWindow?.EvictAll(toEvict);
                foreach(var chunk in toEvict) {
                    EvictChunk(chunk.timelineIndex);
                }

                while(loadQueue.TryDequeue(out _)) {
                }

                loadingOrLoadedChunks.Clear();
            }
        }

        /// <summary>
        /// Clears all loaded data without evicting through the timeline.
        /// Used after Reset when switching timelines.
        /// </summary>
        public void Clear() {
            lock(stateLock) {
                loadedAudio.Clear();
                loadingOrLoadedChunks.Clear();
                loadedBatches.Clear();
            }
        }

        private void EvictChunk(int timelineIndex) {
            loadingOrLoadedChunks.Remove(timelineIndex);

            if(loadedBatches.Remove(timelineIndex, out var batch)) {
                batchPool.Release(batch);
            }

            if(loadedAudio.Remove(timelineIndex, out var audio)) {
                audioPool.Release(audio);
            }
        }
        
        private static bool IsAnnotationMatch(string annotationName, PlaybackChunkInfo info) {
            if(string.IsNullOrEmpty(annotationName)) {
                return !info.isCommentary;
            }

            return info.isCommentary && info.annotationName == annotationName;
        }

        private static bool IsFrameInBatch(int globalFrameIndex, ReplayFrameBatch batch, out int localIndex) {
            localIndex = globalFrameIndex - batch.globalStartFrameIndex;
            return localIndex >= 0 && localIndex < batch.frameCount;
        }
    }
}
