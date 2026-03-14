using System;
using System.Buffers;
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
    /// Streaming binary recording reader. Manages file I/O lifecycle, worker thread,
    /// and orchestrates TimelineBuilder + ChunkCache.
    /// </summary>
    public class StreamingRecordingReader : IDisposable {
        // --- File state ---
        private FileStream fileStream;
        private readonly string filePath;
        private List<ChunkEntry> indexEntries;

        // --- Timeline & Sliding Window ---
        private readonly SlidingWindow slidingWindow = new();
        private PlaybackTimeline primaryTimeline;
        private volatile bool timelineReady;
        private readonly TimelineBuilder timelineBuilder;

        // --- Sliding window handling ---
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

        // --- Pools & Cache ---
        private readonly FrameBatchPool batchPool;
        private readonly AudioRawBufferPool audioPool;
        private readonly ChunkStore chunkStore;

        public struct AudioChunkData {
            public byte[] buffer;
            public int length;
        }

        // Cached headers for Ogg stream seeks
        public Dictionary<string, AudioChunkData> AudioHeaders { get; private set; } = new();

        public PlaybackTimeline Timeline => slidingWindow.Timeline;
        public bool IsRefreshing { get; private set; }
        public Core.Metadata Metadata => metadata;
        public List<(int frameIndex, List<Core.Event> events)> EventIndex { get; private set; }

        public StreamingRecordingReader(string filePath) {
            this.filePath = filePath;
            var settings = StreamingSettings.Instance;
            batchPool = new FrameBatchPool(settings.readerBatchPoolSize, settings.readerFramesPerBatch);
            audioPool = new AudioRawBufferPool(settings.audioRawBufferPoolSize, settings.audioRawBufferSize);
            chunkStore = new ChunkStore(batchPool, audioPool);
            timelineBuilder = new TimelineBuilder(ReadChunkBytes);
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

                    var result = timelineBuilder.BuildPrimary(newIndex, newMetadata);

                    ClearWindow();
                    chunkStore.Clear();
                    indexEntries = newIndex;
                    metadata = newMetadata;
                    ApplyBuildResult(result);
                    primaryMetadata = metadata;
                    primaryTimeline = Timeline;
                    timelineReady = true;
                }
                catch(Exception e) {
                    Debug.LogError($"[StreamingReader] Failed to refresh metadata: {e}");
                }
                finally {
                    IsRefreshing = false;
                }
            });
        }

        public void SetPlaybackPosition(float timeInSeconds) {
            if(!timelineReady) return;

            slidingWindow.Update(timeInSeconds, toLoad, toEvict);
            chunkStore.UpdateWindow(toLoad, toEvict, loadQueue, workAvailable);
        }

        public ReplayFrameBatch GetBatchForFrame(int globalFrameIndex, string annotationName, out int localIndex) {
            return chunkStore.GetBatchForFrame(globalFrameIndex, annotationName, Timeline.Chunks, out localIndex);
        }

        public VRRecorder.Core.Frame? GetFrame(int globalFrameIndex, string annotationName = null) {
            return chunkStore.GetFrame(globalFrameIndex, Timeline.Chunks, annotationName);
        }

        public bool TryGetAudioChunk(int timelineIndex, out AudioChunkData data) {
            return chunkStore.TryGetAudioChunk(timelineIndex, out data);
        }

        public bool IsReadyForPlayback(int frameIndex, float timeInSeconds) {
            if(metadata != null && frameIndex >= metadata.totalFrameCount) return true;

            if(GetFrame(frameIndex) == null) return false;

            var timeline = Timeline;
            var currentIdx = timeline.FindChunkForTime(timeInSeconds);
            for(var i = Math.Max(0, currentIdx - 2); i <= Math.Min(timeline.ChunkCount - 1, currentIdx + 2); i++) {
                var info = timeline.Chunks[i];
                if(info.type == ChunkType.Audio && !chunkStore.IsAudioLoaded(i)) {
                    if(timeInSeconds >= info.startTimestamp) {
                        return false;
                    }
                }
            }

            return true;
        }

        // --- Insertions / Overrides ---
        public Core.Metadata LoadAnnotation(VRRecorder.Core.Annotation annotation) {
            ClearWindow();
            chunkStore.Clear();

            var chunkIds = new HashSet<ulong>(annotation.chunkIds);
            var result = timelineBuilder.BuildAnnotation(indexEntries, chunkIds,
                annotation.timestamp, annotation.streamId);

            var annotationData = new Core.Metadata {
                firstFrameTimestamp = 0,
                clipLengthInSeconds = annotation.durationInSeconds,
                framesPerSecond = primaryMetadata.framesPerSecond,
                totalFrameCount = result.totalFrameCount,
                audioRecordings = result.audioRecordings
            };

            metadata = annotationData;
            slidingWindow.SetTimeline(result.timeline);
            SetPlaybackPosition(0f);
            return metadata;
        }

        public void LoadPrimary() {
            ClearWindow();
            chunkStore.Clear();
            metadata = primaryMetadata;
            slidingWindow.SetTimeline(primaryTimeline);
        }

        public void SubscribeToAudioChunks(Action<PlaybackChunkInfo, AudioChunkData> callback) {
            chunkStore.SubscribeToAudioChunks(callback, Timeline.Chunks);
        }

        public void UnsubscribeFromAudioChunks(Action<PlaybackChunkInfo, AudioChunkData> callback) {
            chunkStore.UnsubscribeFromAudioChunks(callback);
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
            var buffer = ArrayPool<byte>.Shared.Rent((int)entry.size);

            lock(fileStream) {
                fileStream.Seek((long)entry.offset, SeekOrigin.Begin);
                BinaryFileIO.ReadFully(fileStream, buffer, (int)entry.size);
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

            ArrayPool<byte>.Shared.Return(buffer);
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
                    FlatBufferDeserializer.ReadFrameInto(fbFrame.Value, ref decodedBatch.frames[i]);
                }
            }

            chunkStore.StoreFrameBatch(info, decodedBatch);
        }

        private void LoadAudioChunk(ByteBuffer buf, PlaybackChunkInfo info) {
            var audioChunk = AudioChunk.GetRootAsAudioChunk(buf);
            var audioData = audioChunk.GetDataArray();

            var pooledData = audioPool.Acquire(audioData.Length);
            Buffer.BlockCopy(audioData, 0, pooledData.buffer, 0, audioData.Length);
            pooledData.length = audioData.Length;

            chunkStore.StoreAudioChunk(info, pooledData);
        }

        private void ClearWindow() {
            chunkStore.Reset(slidingWindow, toEvict, loadQueue);
        }

        // --- File I/O ---
        private void ReadHeaderAndIndex() {
            indexEntries = ReadIndexTableInternal();
        }

        private List<ChunkEntry> ReadIndexTableInternal() {
            lock(fileStream) {
                fileStream.Seek(0, SeekOrigin.Begin);
                var header = new byte[16];
                BinaryFileIO.ReadFully(fileStream, header, 16);
                var indexOffset = BitConverter.ToInt64(header, 8);

                fileStream.Seek(indexOffset, SeekOrigin.Begin);
                var indexSize = (int)(fileStream.Length - indexOffset);
                var indexBytes = new byte[indexSize];
                BinaryFileIO.ReadFully(fileStream, indexBytes, indexSize);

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
            BinaryRecordingParser.ReadMetadata(meta, target);
        }

        private byte[] ReadChunkBytes(ulong offset, uint size) {
            var bytes = new byte[size];
            lock(fileStream) {
                fileStream.Seek((long)offset, SeekOrigin.Begin);
                BinaryFileIO.ReadFully(fileStream, bytes, (int)size);
            }

            return bytes;
        }

        private void BuildPrimaryTimeline() {
            var result = timelineBuilder.BuildPrimary(indexEntries, metadata);
            ApplyBuildResult(result);
        }

        private void ApplyBuildResult(TimelineBuilder.TimelineBuildResult result) {
            slidingWindow.SetTimeline(result.timeline);
            EventIndex = result.eventIndex;
            metadata.totalFrameCount = result.totalFrameCount;
            if(result.audioHeaders != null) AudioHeaders = result.audioHeaders;
            if(result.audioRecordings != null) metadata.audioRecordings = result.audioRecordings;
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
