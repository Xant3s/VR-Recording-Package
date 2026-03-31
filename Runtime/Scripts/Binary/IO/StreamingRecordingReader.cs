using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Google.FlatBuffers;
using Unity.Profiling;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Streaming binary recording reader. Manages file I/O lifecycle, worker thread,
    /// and orchestrates TimelineBuilder + ChunkCache.
    /// </summary>
    public class StreamingRecordingReader : IDisposable {
        internal static readonly ProfilerMarker LoadChunkMarker = new("VRRec.LoadChunk");
        internal static readonly ProfilerMarker WindowUpdateMarker = new("VRRec.WindowUpdate");

        // --- File state ---
        private FileStream fileStream;
        private readonly string filePath;
        private readonly object fileLock = new();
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
        private List<(int frameIndex, List<Core.Event> events)> primaryEventIndex;
        private Core.Metadata primaryMetadata;
        private byte[] embeddedSavegameData;

        // --- Pools & Cache ---
        private readonly FrameBatchPool batchPool;
        private readonly AudioRawBufferPool audioPool;
        private readonly ChunkStore chunkStore;
        private const float audioMinLoadAhead = 0.2f;

        public struct AudioChunkData {
            public byte[] buffer;
            public int length;
        }

        // Cached headers for Ogg stream seeks
        public Dictionary<string, AudioChunkData> AudioHeaders { get; private set; } = new();

        public PlaybackTimeline Timeline => slidingWindow.Timeline;
        public bool IsRefreshing { get; private set; }
        public Core.Metadata Metadata { get; private set; }

        public List<(int frameIndex, List<Core.Event> events)> EventIndex { get; private set; }
        public int BatchPoolMisses => batchPool.PoolMisses;
        public int AudioPoolMisses => audioPool.PoolMisses;
        public int LoadQueueDepth => loadQueue.Count;

        public StreamingRecordingReader(string filePath) {
            this.filePath = filePath;
            var settings = StreamingSettingsProvider.Settings;
            batchPool = new FrameBatchPool(settings.readerBatchPoolSize, settings.readerFramesPerBatch);
            audioPool = new AudioRawBufferPool(settings.audioRawBufferPoolSize, settings.audioRawBufferSize);
            chunkStore = new ChunkStore(batchPool, audioPool);
            timelineBuilder = new TimelineBuilder(ReadChunkBytes, ReadChunkBytesInto);
        }

        public async Task<Core.Metadata> Open() {
            await Task.Run(() => {
                lock(fileLock) {
                    fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                }
                indexEntries = ReadIndexTableFromStream();
                var metadata = new Core.Metadata();
                ReadMetadataFromEntries(indexEntries, metadata);
                Metadata = metadata;
                ApplyPrimaryTimeline(timelineBuilder.BuildPrimary(indexEntries, Metadata));
                LoadEmbeddedSavegame(indexEntries);
            });

            workerThread = new Thread(WorkerLoop) {
                Name = "StreamingReader",
                IsBackground = true,
                Priority = System.Threading.ThreadPriority.AboveNormal
            };
            workerThread.Start();

            timelineReady = true;
            SetPlaybackPosition(0);
            return Metadata;
        }

        public async Task RefreshMetadata() {
            if(IsRefreshing) return;
            IsRefreshing = true;

            await Task.Run(() => {
                try {
                    var newIndex = ReadIndexTableFromStream();
                    var newMetadata = new Core.Metadata();
                    ReadMetadataFromEntries(newIndex, newMetadata);

                    indexEntries = newIndex;
                    Metadata = newMetadata;
                    ApplyPrimaryTimeline(timelineBuilder.BuildPrimary(newIndex, newMetadata));
                    timelineReady = true;
                }
                catch(Exception e) {
                    Debug.LogError($"[StreamingReader] Failed to refresh metadata: {e}");
                }
                finally {
                    IsRefreshing = false;
                }
            });

            SetPlaybackPosition(0);
        }

        public void SetPlaybackPosition(int frameIndex) {
            if(!timelineReady) return;
            using var _ = WindowUpdateMarker.Auto();

            slidingWindow.Update(frameIndex, toLoad, toEvict);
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
            if(Metadata == null || frameIndex >= Metadata.totalFrameCount) return true;
            if(GetFrame(frameIndex) == null) return false;

            var timeline = Timeline;
            var windowStart = timeline.GetEffectiveFrameStartIndex(frameIndex);
            var currentIdx = timeline.FindChunkForFrame(frameIndex);
            // Check ahead to ensure we have enough data to sustain playback.
            // We use lookAheadChunks to ensure all types of data (especially audio) are ready.
            var windowEnd = Math.Min(timeline.ChunkCount - 1, currentIdx + StreamingSettingsProvider.Settings.lookAheadChunks);

            for(var i = windowStart; i <= windowEnd; i++) {
                var info = timeline.Chunks[i];
                if(info.type == ChunkType.Audio && !chunkStore.IsAudioLoaded(i) &&
                   timeInSeconds + audioMinLoadAhead >= info.startTimestamp) {
                    return false;
                }
            }

            return true;
        }

        // --- Annotations ---
        public Core.Metadata LoadAnnotation(VRRecorder.Core.Annotation annotation) {
            ClearWindow();
            chunkStore.Clear();

            var chunkIds = new HashSet<ulong>(annotation.chunkIds);
            var result = timelineBuilder.BuildAnnotation(indexEntries, chunkIds,
                annotation.timestamp, annotation.streamId);

            // Update AudioHeaders for this annotation so StreamingAudioPlayback can find them
            var prevHeaderCount = AudioHeaders.Count;
            if(result.audioHeaders != null) {
                foreach(var kvp in result.audioHeaders) {
                    AudioHeaders[kvp.Key] = kvp.Value;
                }
            }

            var annotationData = new Core.Metadata {
                firstFrameTimestamp = 0,
                clipLengthInSeconds = annotation.durationInSeconds,
                framesPerSecond = primaryMetadata.framesPerSecond,
                totalFrameCount = result.totalFrameCount,
                audioRecordings = result.audioRecordings
            };

            Metadata = annotationData;
            EventIndex = result.eventIndex;
            slidingWindow.SetTimeline(result.timeline);
            SetPlaybackPosition(0);
            return Metadata;
        }

        public void LoadPrimary() {
            ClearWindow();
            chunkStore.Clear();
            Metadata = primaryMetadata;
            EventIndex = primaryEventIndex;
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
                    catch(ThreadAbortException) {
                        // Expected during Unity shutdown/stop play mode
                        return;
                    }
                    catch(Exception e) {
                        Debug.LogError($"[StreamingReader] Error loading chunk {chunk.timelineIndex}: {e}");
                    }
                }
            }
        }

        private void LoadChunk(PlaybackChunkInfo info) {
            using var _ = LoadChunkMarker.Auto();
            var entry = indexEntries[info.globalIndexEntryIdx];
            var buffer = ArrayPool<byte>.Shared.Rent((int)entry.size);

            lock(fileLock) {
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
                case ChunkType.Savegame:
                    LoadSavegameChunk(buf);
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

            var totalEvents = 0;
            for(var i = 0; i < count; i++) {
                var fbFrame = fbBatch.Frames(i);
                if(fbFrame.HasValue && i < decodedBatch.frames.Length) {
                    FlatBufferDeserializer.ReadFrameInto(fbFrame.Value, ref decodedBatch.frames[i]);
                    if(fbFrame.Value.EventsLength > 0) {
                        totalEvents += fbFrame.Value.EventsLength;
                    }
                }
            }


            chunkStore.StoreFrameBatch(info, decodedBatch);
        }

        private void LoadAudioChunk(ByteBuffer buf, PlaybackChunkInfo info) {
            var audioChunk = AudioChunk.GetRootAsAudioChunk(buf);
            var length = audioChunk.DataLength;

            var pooledData = audioPool.Acquire(length);
            for(var i = 0; i < length; i++) {
                pooledData.buffer[i] = audioChunk.Data(i);
            }
            pooledData.length = length;

            chunkStore.StoreAudioChunk(info, pooledData);
        }

        private void LoadSavegameChunk(ByteBuffer buf) {
            var chunk = SavegameChunk.GetRootAsSavegameChunk(buf);
            embeddedSavegameData = chunk.GetDataArray();
        }

        public byte[] GetEmbeddedSavegameData() => embeddedSavegameData;

        private void LoadEmbeddedSavegame(List<ChunkEntry> entries) {
            var entry = BinaryFileIO.FindLastEntry(entries, ChunkType.Savegame);
            if(entry == null) return;

            var bytes = ReadChunkBytes(entry.Value.offset, entry.Value.size);
            var chunk = SavegameChunk.GetRootAsSavegameChunk(new ByteBuffer(bytes));
            embeddedSavegameData = chunk.GetDataArray();
        }

        // --- File I/O ---
        private void ApplyPrimaryTimeline(TimelineBuilder.TimelineBuildResult result) {
            ClearWindow();
            chunkStore.Clear();
            ApplyBuildResult(result);
            primaryMetadata = Metadata;
            primaryTimeline = Timeline;
            primaryEventIndex = EventIndex;
        }

        private void ApplyBuildResult(TimelineBuilder.TimelineBuildResult result) {
            slidingWindow.SetTimeline(result.timeline);
            EventIndex = result.eventIndex;
            Metadata.totalFrameCount = result.totalFrameCount;
            if(result.audioHeaders != null) AudioHeaders = result.audioHeaders;
            if(result.audioRecordings != null) Metadata.audioRecordings = result.audioRecordings;
        }

        private void ClearWindow() {
            chunkStore.Reset(slidingWindow, toEvict, loadQueue);
        }

        private List<ChunkEntry> ReadIndexTableFromStream() {
            lock(fileLock) {
                fileStream.Seek(0, SeekOrigin.Begin);
                var indexOffset = BinaryFileIO.ReadHeaderIndexOffset(fileStream);

                var indexSize = (int)(fileStream.Length - indexOffset);
                var indexBytes = ArrayPool<byte>.Shared.Rent(indexSize);
                try {
                    fileStream.Seek(indexOffset, SeekOrigin.Begin);
                    BinaryFileIO.ReadFully(fileStream, indexBytes, indexSize);

                    return BinaryFileIO.ParseIndexEntries(
                        IndexTable.GetRootAsIndexTable(new ByteBuffer(indexBytes)));
                }
                finally {
                    ArrayPool<byte>.Shared.Return(indexBytes);
                }
            }
        }

        private void ReadMetadataFromEntries(List<ChunkEntry> entries, Core.Metadata target) {
            var metaEntry = BinaryFileIO.FindLastEntry(entries, ChunkType.Metadata);
            if(metaEntry == null) return;

            var bytes = ReadChunkBytes(metaEntry.Value.offset, metaEntry.Value.size);
            var meta = Binary.Metadata.GetRootAsMetadata(new ByteBuffer(bytes));
            BinaryRecordingParser.ReadMetadata(meta, target);
        }

        private byte[] ReadChunkBytes(ulong offset, uint size) {
            lock(fileLock) {
                return BinaryFileIO.ReadChunkBytes(fileStream, offset, size);
            }
        }

        private byte[] ReadChunkBytesInto(byte[] buffer, ulong offset, uint size) {
            lock(fileLock) {
                return BinaryFileIO.ReadChunkBytesInto(fileStream, buffer, offset, size);
            }
        }

        public void Dispose() {
            if(disposed) return;
            disposed = true;

            // Signal worker thread to stop
            workAvailable.Set();

            // Prioritize disposing the file stream to unblock any active read operations 
            // in the worker thread. ObjectDisposedException will be caught in WorkerLoop.
            // We use a small timeout for the lock as a safety measure.
            if(fileStream != null) {
                if(Monitor.TryEnter(fileLock, 500)) {
                    try {
                        fileStream.Dispose();
                        fileStream = null;
                    }
                    finally {
                        Monitor.Exit(fileLock);
                    }
                }
                else {
                    Debug.LogWarning($"[{DateTime.Now:HH:mm:ss.fff}] [StreamingReader] Could not acquire file lock for disposal within 500ms. Forcing disposal...");
                    // We still try to dispose to force unblock, but without the lock
                    try { fileStream.Dispose(); } catch { /* ignore */ }
                    fileStream = null;
                }
            }

            // Short join for the worker thread
            if(workerThread != null && workerThread.IsAlive) {
                if(!workerThread.Join(500)) {
                    Debug.LogWarning($"[{DateTime.Now:HH:mm:ss.fff}] [StreamingReader] Worker thread did not finish within 500ms.");
                }
            }

            workAvailable?.Dispose();
        }
    }
}
