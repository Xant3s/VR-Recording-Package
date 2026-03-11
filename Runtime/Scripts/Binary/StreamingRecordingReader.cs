using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Google.FlatBuffers;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Streaming binary recording reader. Loads chunks requested by the PlaybackTimeline
    /// on a worker thread. Zero dynamic allocation during steady-state streaming.
    /// </summary>
    public class StreamingRecordingReader : IDisposable {
        // --- File state ---
        private FileStream fileStream;
        private readonly string filePath;
        private List<ChunkEntry> indexEntries;

        // --- Timeline ---
        public PlaybackTimeline Timeline { get; private set; }
        private PlaybackTimeline primaryTimeline;
        private volatile bool timelineReady;

        // --- Sliding window handling ---
        private readonly ReadBufferPool bufferPool;
        private readonly List<PlaybackChunkInfo> toLoad = new();
        private readonly List<PlaybackChunkInfo> toEvict = new();

        // --- Worker thread ---
        private Thread workerThread;
        private readonly ConcurrentQueue<PlaybackChunkInfo> loadQueue = new();
        private readonly ManualResetEventSlim workAvailable = new(false);
        private volatile bool disposed;

        // --- Output State ---
        private Core.Metadata metadata;
        private Core.Metadata primaryMetadata;

        public Action<PlaybackChunkInfo, AudioChunkData> onAudioChunkLoaded;

        private readonly object stateLock = new();

        // --- Pools & Caches ---
        private readonly FrameBatchPool batchPool;
        private readonly Dictionary<int, ReplayFrameBatch> loadedBatches = new();

        public struct AudioChunkData {
            public byte[] buffer;
            public int length;
        }

        private readonly AudioRawBufferPool audioPool;
        private readonly Dictionary<int, AudioChunkData> loadedAudio = new();
        private readonly HashSet<int> loadingOrLoadedChunks = new();

        // Cached headers for Ogg stream seeks
        public Dictionary<string, AudioChunkData> AudioHeaders { get; private set; } = new();

        public bool IsRefreshing { get; private set; }
        public Core.Metadata Metadata => metadata;
        public List<(int frameIndex, List<Core.Event> events)> EventIndex { get; private set; }

        public StreamingRecordingReader(string filePath, int batchPoolSize = 40, int framesPerBatch = 150) {
            this.filePath = filePath;
            bufferPool = new ReadBufferPool();
            batchPool = new FrameBatchPool(batchPoolSize, framesPerBatch);
            audioPool = new AudioRawBufferPool(40, 1024 * 128); // 40 max buffers, ~128KB each
            Timeline = new PlaybackTimeline();
        }

        public async Task<Core.Metadata> Open() {
            fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            ReadHeaderAndIndex();
            metadata = new Core.Metadata();
            ReadMetadataChunk(metadata);

            workerThread = new Thread(WorkerLoop) {
                Name = "StreamingReader",
                IsBackground = true,
                Priority = System.Threading.ThreadPriority.AboveNormal
            };
            workerThread.Start();

            await InitializeTimeline();
            return metadata;
        }

        private async Task InitializeTimeline() {
            await Task.Run(() => {
                BuildPrimaryTimeline();
                primaryMetadata = metadata;
                primaryTimeline = Timeline;
                ClearWindow();
            });
            timelineReady = true;
            SetPlaybackPosition(0f);
        }

        public async Task RefreshMetadata() {
            if(IsRefreshing) return;
            IsRefreshing = true;

            await Task.Run(() => {
                try {
                    var newIndex = ReadIndexTableInternal();
                    var newMetadata = new Core.Metadata();
                    ReadMetadataChunkInternal(newIndex, newMetadata);

                    var newTimeline = new PlaybackTimeline();
                    var newEventIndex = BuildPrimaryTimelineInternal(newIndex, newMetadata, newTimeline);

                    lock(stateLock) {
                        ClearWindow();
                        indexEntries = newIndex;
                        metadata = newMetadata;
                        Timeline = newTimeline;
                        EventIndex = newEventIndex;
                        primaryMetadata = metadata;
                        primaryTimeline = Timeline;
                        timelineReady = true;
                    }
                }
                catch(Exception e) {
                    Debug.LogError($"[StreamingReader] Failed to refresh metadata: {e}");
                }
                finally {
                    IsRefreshing = false;
                }
            });
        }

        // Sets position, calculates chunks to load/evict, and queues loading
        public void SetPlaybackPosition(float timeInSeconds) {
            if(!timelineReady) return;

            lock(stateLock) {
                Timeline.Update(timeInSeconds, toLoad, toEvict);

                foreach(var chunk in toEvict) {
                    EvictChunk(chunk.timelineIndex);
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
                    workAvailable.Set();
                }
            }
        }

        public ReplayFrameBatch GetBatchForFrame(int globalFrameIndex, string annotationName, out int localIndex) {
            lock(stateLock) {
                foreach(var kvp in loadedBatches) {
                    var info = Timeline.Chunks[kvp.Key];
                    // Match primary (null/empty annotation) or specific commentary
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

        public VRRecorder.Core.Frame? GetFrame(int globalFrameIndex, string annotationName = null) {
            var batch = GetBatchForFrame(globalFrameIndex, annotationName, out var localIndex);
            if(batch != null) return batch.frames[localIndex];
            return null;
        }

        public bool TryGetAudioChunk(int timelineIndex, out AudioChunkData data) {
            lock(stateLock) {
                return loadedAudio.TryGetValue(timelineIndex, out data);
            }
        }

        public bool IsReadyForPlayback(int frameIndex, float timeInSeconds) {
            if(metadata != null && frameIndex >= metadata.totalFrameCount) return true;

            var frameLoaded = GetFrame(frameIndex) != null;
            if(!frameLoaded) return false;

            // Audio is ready if the window has no pending primary audio chunks around this time
            lock(stateLock) {
                var currentIdx = Timeline.FindChunkForTime(timeInSeconds);
                for(var i = Math.Max(0, currentIdx - 2); i <= Math.Min(Timeline.Count - 1, currentIdx + 2); i++) {
                    var info = Timeline.Chunks[i];
                    // Check all audio chunks in the current timeline, regardless of IsCommentary flag
                    if(info.type == ChunkType.Audio && !loadedAudio.ContainsKey(i)) {
                        if(timeInSeconds >= info.startTimestamp) {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        // --- Insertions / Overrides ---
        public Core.Metadata LoadAnnotation(VRRecorder.Core.Annotation annotation) {
            ClearWindow();
            ClearPlaybackCaches();
            var annotationData = new Core.Metadata();
            annotationData.firstFrameTimestamp = annotation.timestamp;
            annotationData.clipLengthInSeconds = annotation.durationInSeconds;
            annotationData.framesPerSecond = primaryMetadata.framesPerSecond;

            var newTimeline = new PlaybackTimeline();
            var chunkIds = new HashSet<ulong>(annotation.chunkIds);
            BuildAnnotationTimeline(newTimeline, chunkIds, annotation.timestamp, annotationData, annotation.streamId);

            metadata = annotationData;
            Timeline = newTimeline;
            SetPlaybackPosition(0f);
            return metadata;
        }

        public void LoadPrimary() {
            ClearWindow();
            ClearPlaybackCaches();
            metadata = primaryMetadata;
            Timeline = primaryTimeline;
        }

        private void ClearPlaybackCaches() {
            lock(stateLock) {
                loadedAudio.Clear();
                loadingOrLoadedChunks.Clear();
                loadedBatches.Clear();
                // We keep AudioHeaders as they are shared across timelines
            }
        }

        // --- Worker Thread ---
        private void WorkerLoop() {
            while(!disposed) {
                workAvailable.Wait();
                workAvailable.Reset();

                while(loadQueue.TryDequeue(out var chunk)) {
                    if(disposed) return;

                    try {
                        LoadChunk(chunk);
                    }
                    catch(Exception e) {
                        Debug.LogError($"[StreamingReader] Error loading chunk {chunk.timelineIndex}: {e}");
                    }
                }
            }
        }

        private void LoadChunk(PlaybackChunkInfo info) {
            var entry = indexEntries[info.globalIndexEntryIdx];
            var buffer = bufferPool.Acquire((int)entry.size);

            lock(fileStream) {
                fileStream.Seek((long)entry.offset, SeekOrigin.Begin);
                fileStream.Read(buffer, 0, (int)entry.size);
            }

            var buf = new ByteBuffer(buffer, 0);

            switch(entry.type) {
                case ChunkType.FrameBatch:
                    LoadFrameBatch(buf, info);
                    break;
                case ChunkType.Audio:
                    LoadAudioChunk(buf, info);
                    break;
            }

            bufferPool.Release(buffer);
        }

        private void LoadFrameBatch(ByteBuffer buf, PlaybackChunkInfo info) {
            var fbBatch = FrameBatch.GetRootAsFrameBatch(buf);
            var count = fbBatch.FramesLength;

            var decodedBatch = batchPool.Acquire();
            decodedBatch.globalStartFrameIndex = info.firstFrameIndex;
            decodedBatch.frameCount = count;

            for(var i = 0; i < count; i++) {
                var fbFrame = fbBatch.Frames(i);
                if(fbFrame.HasValue && i < decodedBatch.frames.Length) {
                    BinaryRecordingSerializer.ReadFrameInto(fbFrame.Value, ref decodedBatch.frames[i]);
                }
            }

            lock(stateLock) {
                if(loadingOrLoadedChunks.Contains(info.timelineIndex)) {
                    loadedBatches[info.timelineIndex] = decodedBatch;
                }
                else {
                    batchPool.Release(decodedBatch); // Evicted before it finished loading
                }
            }
        }

        private void LoadAudioChunk(ByteBuffer buf, PlaybackChunkInfo info) {
            var audioChunk = AudioChunk.GetRootAsAudioChunk(buf);
            var audioData = audioChunk.GetDataArray();

            // Acquire pooled array for this chunk
            var pooledData = audioPool.Acquire(audioData.Length);
            Buffer.BlockCopy(audioData, 0, pooledData.buffer, 0, audioData.Length);
            pooledData.length = audioData.Length;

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

        private void EvictChunk(int timelineIdx) {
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

        private void ClearWindow() {
            lock(stateLock) {
                Timeline?.EvictAll(toEvict);
                foreach(var chunk in toEvict) {
                    EvictChunk(chunk.timelineIndex);
                }

                while(loadQueue.TryDequeue(out _)) {
                }

                loadingOrLoadedChunks.Clear();
            }
        }

        public void SubscribeToAudioChunks(Action<PlaybackChunkInfo, AudioChunkData> callback) {
            lock(stateLock) {
                var sortedIndices = new List<int>(loadedAudio.Keys);
                sortedIndices.Sort();
                foreach(var idx in sortedIndices) {
                    callback(Timeline.Chunks[idx], loadedAudio[idx]);
                }

                onAudioChunkLoaded += callback;
            }
        }

        public void UnsubscribeFromAudioChunks(Action<PlaybackChunkInfo, AudioChunkData> callback) {
            lock(stateLock) {
                onAudioChunkLoaded -= callback;
            }
        }

        // --- Builders & I/O Setup (Same as before, modified to output PlaybackChunkInfo) ---
        private void ReadHeaderAndIndex() {
            indexEntries = ReadIndexTableInternal();
        }

        private List<ChunkEntry> ReadIndexTableInternal() {
            lock(fileStream) {
                fileStream.Seek(0, SeekOrigin.Begin);
                var header = new byte[16];
                fileStream.Read(header, 0, 16);
                var indexOffset = BitConverter.ToInt64(header, 8);

                fileStream.Seek(indexOffset, SeekOrigin.Begin);
                var indexSize = (int)(fileStream.Length - indexOffset);
                var indexBytes = new byte[indexSize];
                fileStream.Read(indexBytes, 0, indexSize);

                var indexBuf = new ByteBuffer(indexBytes);
                var indexTable = IndexTable.GetRootAsIndexTable(indexBuf);

                var entries = new List<ChunkEntry>();
                for(var i = 0; i < indexTable.EntriesLength; i++) {
                    var e = indexTable.Entries(i);
                    if(e.HasValue) entries.Add(new ChunkEntry(e.Value.Id, e.Value.Offset, e.Value.Size, e.Value.Type));
                }

                return entries;
            }
        }

        private void ReadMetadataChunk(Core.Metadata target) {
            ReadMetadataChunkInternal(indexEntries, target);
        }

        private void ReadMetadataChunkInternal(List<ChunkEntry> entries, Core.Metadata target) {
            ChunkEntry metaEntry = default;
            for(var i = entries.Count - 1; i >= 0; i--) {
                if(entries[i].type == ChunkType.Metadata) {
                    metaEntry = entries[i];
                    break;
                }
            }

            if(metaEntry.size == 0) return;

            var bytes = ReadChunkBytes(metaEntry.offset, metaEntry.size);
            var meta = Binary.Metadata.GetRootAsMetadata(new ByteBuffer(bytes));
            BinaryRecordingSerializer.ReadMetadata(meta, target);
        }

        private byte[] ReadChunkBytes(ulong offset, uint size) {
            var bytes = new byte[size];
            lock(fileStream) {
                fileStream.Seek((long)offset, SeekOrigin.Begin);
                fileStream.Read(bytes, 0, (int)size);
            }

            return bytes;
        }

        private (int count, float ts) GetFrameBatchMetaData(ulong offset, uint size, int firstFrameIndex = -1,
            List<(int frameIndex, List<Core.Event> events)> eventAccumulator = null) {
            var bytes = ReadChunkBytes(offset, size);
            var batch = FrameBatch.GetRootAsFrameBatch(new ByteBuffer(bytes));
            var count = batch.FramesLength;
            var ts = count > 0 && batch.Frames(0).HasValue ? batch.Frames(0).Value.Timestamp : 0;

            if(firstFrameIndex >= 0 && eventAccumulator != null) {
                for(var i = 0; i < count; i++) {
                    var f = batch.Frames(i);
                    if(!f.HasValue || f.Value.EventsLength == 0) continue;
                    var events = new List<Core.Event>(f.Value.EventsLength);
                    for(var j = 0; j < f.Value.EventsLength; j++) {
                        var evt = f.Value.Events(j);
                        if(evt.HasValue) events.Add(BinaryRecordingSerializer.ReadEventData(evt.Value));
                    }

                    if(events.Count > 0) eventAccumulator.Add((firstFrameIndex + i, events));
                }
            }

            return (count, ts);
        }

        private void BuildPrimaryTimeline() {
            EventIndex = BuildPrimaryTimelineInternal(indexEntries, metadata, Timeline);
        }

        private List<(int frameIndex, List<Core.Event> events)> BuildPrimaryTimelineInternal(
            List<ChunkEntry> entries, Core.Metadata meta, PlaybackTimeline timeline) {
            var annotationChunkIds = new HashSet<ulong>();
            BinaryRecordingSerializer.CollectAnnotationChunkIds(meta.commentaries, annotationChunkIds);
            BinaryRecordingSerializer.CollectAnnotationChunkIds(meta.insertions, annotationChunkIds);

            var commentaryChunkSets = new Dictionary<string, HashSet<ulong>>();
            foreach(var c in meta.commentaries) {
                commentaryChunkSets[c.streamId] = new HashSet<ulong>(c.chunkIds);
            }

            var timelineList = new List<PlaybackChunkInfo>();
            var frameIndexCounter = 0;
            var localEventIndex = new List<(int frameIndex, List<Core.Event> events)>();

            var seenHeaders = new HashSet<string>();
            for(var i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                if(entry.type == ChunkType.Metadata || annotationChunkIds.Contains(entry.id)) continue;

                float ts = 0;
                var count = 0;
                string audioFile = null;
                var isHeader = false;

                if(entry.type == ChunkType.FrameBatch) {
                    (count, ts) = GetFrameBatchMetaData(entry.offset, entry.size, frameIndexCounter, localEventIndex);
                }
                else if(entry.type == ChunkType.Audio) {
                    var result = ProcessAudioEntry(entry, meta, seenHeaders, 0);
                    ts = result.timestamp;
                    audioFile = result.audioStreamId;
                    isHeader = result.isHeader;
                }
                else {
                    continue;
                }

                timelineList.Add(new PlaybackChunkInfo {
                    globalIndexEntryIdx = i,
                    startTimestamp = ts,
                    type = entry.type,
                    isCommentary = false,
                    isHeaderChunk = isHeader,
                    firstFrameIndex = entry.type == ChunkType.FrameBatch ? frameIndexCounter : -1,
                    frameCount = count,
                    audioStreamId = audioFile
                });

                if(entry.type == ChunkType.FrameBatch) frameIndexCounter += count;
            }

            meta.totalFrameCount = frameIndexCounter;

            foreach(var commentary in meta.commentaries) {
                if(!commentaryChunkSets.ContainsKey(commentary.streamId)) continue;
                var chunkIds = commentaryChunkSets[commentary.streamId];

                var commFrameIdx = 0;
                for(var i = 0; i < entries.Count; i++) {
                    var entry = entries[i];
                    if(!chunkIds.Contains(entry.id) || entry.type == ChunkType.Metadata) continue;

                    var ts = commentary.timestamp;
                    var count = 0;
                    string audioFile = null;
                    var isHeader = false;

                    if(entry.type == ChunkType.FrameBatch) {
                        (count, ts) = GetFrameBatchMetaData(entry.offset, entry.size);
                    }
                    else if(entry.type == ChunkType.Audio) {
                        var result = ProcessAudioEntry(entry, null, null, commentary.timestamp);
                        ts = result.timestamp;
                        audioFile = result.audioStreamId;
                        isHeader = result.isHeader;
                    }

                    timelineList.Add(new PlaybackChunkInfo {
                        globalIndexEntryIdx = i,
                        startTimestamp = ts,
                        type = entry.type,
                        isCommentary = true,
                        annotationName = commentary.streamId,
                        isHeaderChunk = isHeader,
                        firstFrameIndex = entry.type == ChunkType.FrameBatch ? commFrameIdx : -1,
                        frameCount = count,
                        audioStreamId = audioFile
                    });

                    if(entry.type == ChunkType.FrameBatch) commFrameIdx += count;
                }
            }

            FinalizeTimeline(timeline, timelineList);
            return localEventIndex;
        }

        private void BuildAnnotationTimeline(PlaybackTimeline timeline, HashSet<ulong> chunkIds,
            float annotationStartTime, Core.Metadata annotationData, string annotationStreamId) {
            var timelineList = new List<PlaybackChunkInfo>();
            var frameIndexCounter = 0;

            var seenHeaders = new HashSet<string>();
            for(var i = 0; i < indexEntries.Count; i++) {
                var entry = indexEntries[i];
                if(!chunkIds.Contains(entry.id) || entry.type == ChunkType.Metadata) continue;

                var ts = annotationStartTime;
                var count = 0;
                string audioFile = null;
                var isHeader = false;

                if(entry.type == ChunkType.FrameBatch) {
                    (count, ts) = GetFrameBatchMetaData(entry.offset, entry.size);
                }
                else if(entry.type == ChunkType.Audio) {
                    var result = ProcessAudioEntry(entry, annotationData, seenHeaders, -annotationStartTime);
                    ts = result.timestamp;
                    audioFile = result.audioStreamId;
                    isHeader = result.isHeader;
                }

                timelineList.Add(new PlaybackChunkInfo {
                    globalIndexEntryIdx = i,
                    startTimestamp = ts - annotationStartTime,
                    type = entry.type,
                    isCommentary = false,
                    annotationName = annotationStreamId,
                    isHeaderChunk = isHeader,
                    firstFrameIndex = entry.type == ChunkType.FrameBatch ? frameIndexCounter : -1,
                    frameCount = count,
                    audioStreamId = audioFile
                });

                if(entry.type == ChunkType.FrameBatch) frameIndexCounter += count;
            }

            annotationData.firstFrameTimestamp = 0;
            annotationData.totalFrameCount = frameIndexCounter;
            FinalizeTimeline(timeline, timelineList);
        }

        private static void FinalizeTimeline(PlaybackTimeline timeline, List<PlaybackChunkInfo> timelineList) {
            timelineList.Sort((a, b) => a.startTimestamp.CompareTo(b.startTimestamp));
            var finalChunks = timelineList.ToArray();
            for(var j = 0; j < finalChunks.Length; j++) finalChunks[j].timelineIndex = j;
            timeline.SetTimeline(finalChunks);
        }

        private struct AudioEntryResult {
            public string audioStreamId;
            public bool isHeader;
            public float timestamp;
        }

        private AudioEntryResult ProcessAudioEntry(ChunkEntry entry, Core.Metadata targetMetadata,
            HashSet<string> seenHeaders, float timestampOffset) {
            var chunkBytes = ReadChunkBytes(entry.offset, entry.size);
            var audioBuf = AudioChunk.GetRootAsAudioChunk(new ByteBuffer(chunkBytes));
            var audioStreamId = audioBuf.StreamId;
            var ts = audioBuf.Timestamp;

            var isHeader = false;
            if(seenHeaders != null && !seenHeaders.Contains(audioStreamId)) {
                seenHeaders.Add(audioStreamId);
                if(!AudioHeaders.ContainsKey(audioStreamId)) {
                    CacheAudioHeader(audioStreamId, audioBuf.GetDataArray());
                }

                isHeader = true;
            }
            else if(seenHeaders == null && !AudioHeaders.ContainsKey(audioStreamId)) {
                CacheAudioHeader(audioStreamId, audioBuf.GetDataArray());
                isHeader = true;
            }

            if(targetMetadata != null) {
                targetMetadata.audioRecordings ??= new List<Core.AudioRecording>();
                var existingAudio = targetMetadata.audioRecordings.Find(a => a.streamId == audioStreamId);
                if(existingAudio == null) {
                    targetMetadata.audioRecordings.Add(new Core.AudioRecording {
                        timestamp = ts + timestampOffset,
                        durationInSeconds = audioBuf.DurationSeconds,
                        streamId = audioStreamId,
                        data = null
                    });
                }
                else if(audioBuf.DurationSeconds > existingAudio.durationInSeconds) {
                    existingAudio.durationInSeconds = audioBuf.DurationSeconds;
                }
            }

            return new AudioEntryResult {
                audioStreamId = audioStreamId,
                isHeader = isHeader,
                timestamp = ts
            };
        }

        private void CacheAudioHeader(string streamId, byte[] data) {
            var pooled = new AudioChunkData {
                buffer = new byte[data.Length],
                length = data.Length
            };
            Buffer.BlockCopy(data, 0, pooled.buffer, 0, data.Length);
            AudioHeaders[streamId] = pooled;
        }

        public void Dispose() {
            if(disposed) return;
            disposed = true;

            workAvailable.Set();
            workerThread?.Join(2000);

            fileStream?.Dispose();
            workAvailable?.Dispose();
        }
    }
}