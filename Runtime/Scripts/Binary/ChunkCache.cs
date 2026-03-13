using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Thread-safe cache of loaded frame batches and audio chunks.
    /// Owns the stateLock and all eviction/query logic.
    /// </summary>
    public class ChunkCache {
        private readonly object stateLock = new();

        private readonly FrameBatchPool batchPool;
        private readonly AudioRawBufferPool audioPool;

        private readonly Dictionary<int, ReplayFrameBatch> loadedBatches = new();
        private readonly Dictionary<int, StreamingRecordingReader.AudioChunkData> loadedAudio = new();
        private readonly HashSet<int> loadingOrLoadedChunks = new();

        private Action<PlaybackChunkInfo, StreamingRecordingReader.AudioChunkData> onAudioChunkLoaded;

        public ChunkCache(FrameBatchPool batchPool, AudioRawBufferPool audioPool) {
            this.batchPool = batchPool;
            this.audioPool = audioPool;
        }

        /// <summary>
        /// Atomically evicts chunks, checks loadingOrLoadedChunks, enqueues new work, and signals the worker.
        /// Returns true if any new work was enqueued.
        /// </summary>
        public bool UpdateWindow(List<PlaybackChunkInfo> toLoad, List<PlaybackChunkInfo> toEvict,
            ConcurrentQueue<PlaybackChunkInfo> loadQueue, ManualResetEventSlim workSignal) {
            lock(stateLock) {
                foreach(var chunk in toEvict) {
                    EvictChunkInternal(chunk.timelineIndex);
                }

                var addedWork = false;
                foreach(var chunk in toLoad) {
                    if(!loadingOrLoadedChunks.Contains(chunk.timelineIndex)) {
                        loadingOrLoadedChunks.Add(chunk.timelineIndex);
                        loadQueue.Enqueue(chunk);
                        addedWork = true;
                    }
                }

                if(addedWork) {
                    workSignal.Set();
                }

                return addedWork;
            }
        }

        public ReplayFrameBatch GetBatchForFrame(int globalFrameIndex, string annotationName,
            PlaybackChunkInfo[] chunks, out int localIndex) {
            lock(stateLock) {
                foreach(var kvp in loadedBatches) {
                    var info = chunks[kvp.Key];
                    if((string.IsNullOrEmpty(annotationName) && !info.isCommentary) ||
                       (info.isCommentary && info.annotationName == annotationName)) {
                        var batch = kvp.Value;
                        var idx = globalFrameIndex - batch.globalStartFrameIndex;
                        if(idx >= 0 && idx < batch.frameCount) {
                            localIndex = idx;
                            return batch;
                        }
                    }
                }
            }

            localIndex = -1;
            return null;
        }

        public VRRecorder.Core.Frame? GetFrame(int globalFrameIndex, PlaybackChunkInfo[] chunks,
            string annotationName = null) {
            var batch = GetBatchForFrame(globalFrameIndex, annotationName, chunks, out var localIndex);
            if(batch != null) return batch.frames[localIndex];
            return null;
        }

        public bool TryGetAudioChunk(int timelineIndex, out StreamingRecordingReader.AudioChunkData data) {
            lock(stateLock) {
                return loadedAudio.TryGetValue(timelineIndex, out data);
            }
        }

        public bool IsReadyForPlayback(int frameIndex, float timeInSeconds, VRRecorder.Core.Metadata metadata,
            PlaybackTimeline timeline) {
            if(metadata != null && frameIndex >= metadata.totalFrameCount) return true;

            var frameLoaded = GetFrame(frameIndex, timeline.Chunks) != null;
            if(!frameLoaded) return false;

            lock(stateLock) {
                var currentIdx = timeline.FindChunkForTime(timeInSeconds);
                for(var i = Math.Max(0, currentIdx - 2); i <= Math.Min(timeline.Count - 1, currentIdx + 2); i++) {
                    var info = timeline.Chunks[i];
                    if(info.type == ChunkType.Audio && !loadedAudio.ContainsKey(i)) {
                        if(timeInSeconds >= info.startTimestamp) {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        public void StoreFrameBatch(PlaybackChunkInfo info, ReplayFrameBatch decodedBatch) {
            lock(stateLock) {
                if(loadingOrLoadedChunks.Contains(info.timelineIndex)) {
                    loadedBatches[info.timelineIndex] = decodedBatch;
                }
                else {
                    batchPool.Release(decodedBatch); // Evicted before load completed
                }
            }
        }

        public void StoreAudioChunk(PlaybackChunkInfo info,
            StreamingRecordingReader.AudioChunkData pooledData) {
            lock(stateLock) {
                if(loadingOrLoadedChunks.Contains(info.timelineIndex)) {
                    loadedAudio[info.timelineIndex] = pooledData;
                }
                else {
                    audioPool.Release(pooledData);
                    return; // Evicted
                }

                // Notify listeners while holding state lock to serialize with SubscribeToAudioChunks
                onAudioChunkLoaded?.Invoke(info, pooledData);
            }
        }

        public void SubscribeToAudioChunks(Action<PlaybackChunkInfo, StreamingRecordingReader.AudioChunkData> callback,
            PlaybackChunkInfo[] chunks) {
            lock(stateLock) {
                var sortedIndices = new List<int>(loadedAudio.Keys);
                sortedIndices.Sort();
                foreach(var idx in sortedIndices) {
                    callback(chunks[idx], loadedAudio[idx]);
                }

                onAudioChunkLoaded += callback;
            }
        }

        public void UnsubscribeFromAudioChunks(
            Action<PlaybackChunkInfo, StreamingRecordingReader.AudioChunkData> callback) {
            lock(stateLock) {
                onAudioChunkLoaded -= callback;
            }
        }

        public void EvictAll(PlaybackTimeline timeline, List<PlaybackChunkInfo> toEvict,
            ConcurrentQueue<PlaybackChunkInfo> loadQueue) {
            lock(stateLock) {
                timeline?.EvictAll(toEvict);
                foreach(var chunk in toEvict) {
                    EvictChunkInternal(chunk.timelineIndex);
                }

                while(loadQueue.TryDequeue(out _)) {
                }

                loadingOrLoadedChunks.Clear();
            }
        }

        public void Clear() {
            lock(stateLock) {
                loadedAudio.Clear();
                loadingOrLoadedChunks.Clear();
                loadedBatches.Clear();
            }
        }

        private void EvictChunkInternal(int timelineIdx) {
            loadingOrLoadedChunks.Remove(timelineIdx);

            if(loadedBatches.TryGetValue(timelineIdx, out var batch)) {
                loadedBatches.Remove(timelineIdx);
                batchPool.Release(batch);
            }

            if(loadedAudio.TryGetValue(timelineIdx, out var audio)) {
                loadedAudio.Remove(timelineIdx);
                audioPool.Release(audio);
            }
        }
    }
}
