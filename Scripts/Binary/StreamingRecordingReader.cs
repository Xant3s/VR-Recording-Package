using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Google.FlatBuffers;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {

    /// <summary>
    /// Info about a chunk in the timeline, sorted by temporal order.
    /// </summary>
    public struct ChunkInfo {
        public int indexEntryIdx;       // Index into the IndexEntry array
        public float startTimestamp;    // When this chunk's data starts
        public ChunkType type;          // FrameBatch or Audio
        public bool isCommentary;       // If true, this is part of a commentary annotation
        public string annotationName;   // Which annotation this belongs to (null for primary)
        
        // For FrameBatch: which frame indices this chunk covers
        public int firstFrameIndex;
        public int frameCount;
    }

    /// <summary>
    /// Streaming binary recording reader. Loads chunks on a worker thread using a sliding window.
    /// Main thread never blocks. Zero dynamic allocation during steady-state streaming.
    /// </summary>
    public class StreamingRecordingReader : IDisposable {
        
        // --- File state ---
        private FileStream _fileStream;
        private readonly string _filePath;
        private List<(ulong id, ulong offset, uint size, ChunkType type)> _indexEntries;

        // --- Timeline ---
        private ChunkInfo[] _timeline;
        private float[] _chunkStartTimestamps; // Parallel to _timeline, for binary search

        // --- Sliding window ---
        private readonly SlidingWindow _window;
        private readonly ReadBufferPool _bufferPool;
        private int _playbackChunkIdx;
        private volatile bool _timelineReady;

        // --- Frame batch pool ---
        private readonly FrameBatchPool _batchPool;
        private readonly Dictionary<int, ReplayFrameBatch> _loadedBatches = new();

        // --- Worker thread ---
        private Thread _workerThread;
        private readonly ConcurrentQueue<int> _loadQueue = new();
        private readonly ManualResetEventSlim _workAvailable = new(false);
        private volatile bool _disposed;

        // --- Output ---
        private Core.Metadata metadata;
        private readonly object _frameLock = new();
        private readonly object _audioLock = new();

        // --- Annotation support ---
        private Core.Metadata primaryMetadata; // Cached primary motion data for restore after insertion
        private ChunkInfo[] _primaryTimeline;
        private float[] _primaryChunkTimestamps;

        /// <summary>
        /// The MotionData populated by this reader.
        /// </summary>
        public Core.Metadata Metadata => metadata;

        /// <summary>
        /// All events in the primary recording, sorted by frame index.
        /// Populated during timeline initialization on the background thread.
        /// Null until initialization completes.
        /// </summary>
        public List<(int frameIndex, List<Core.Event> events)> EventIndex { get; private set; }

        public StreamingRecordingReader(string filePath, int batchPoolSize = 40, int framesPerBatch = 150) {
            _filePath = filePath;
            _window = new SlidingWindow();
            _bufferPool = new ReadBufferPool();
            _batchPool = new FrameBatchPool(batchPoolSize, framesPerBatch);
        }

        /// <summary>
        /// Opens the file, reads header + index table + metadata.
        /// Builds the chunk timeline and starts the worker thread.
        /// Returns the populated MotionData (metadata only, frames not yet loaded).
        /// </summary>
        public Core.Metadata Open() {
            _fileStream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

            ReadHeaderAndIndex();
            metadata = new Core.Metadata();
            ReadMetadataChunk(metadata);

            _workerThread = new Thread(WorkerLoop) {
                Name = "StreamingReader",
                IsBackground = true
            };
            _workerThread.Start();

            System.Threading.Tasks.Task.Run(InitializeTimeline);

            return metadata;
        }

        private void InitializeTimeline() {
            BuildPrimaryTimeline();
            primaryMetadata = metadata;
            _primaryTimeline = _timeline;
            _primaryChunkTimestamps = _chunkStartTimestamps;
            ClearWindow();
            _timelineReady = true;
            SetPlaybackPosition(0f);
        }

        /// <summary>
        /// Re-reads the file index and metadata from disk. 
        /// Used to hot-reload annotations without restarting the reader.
        /// </summary>
        public void RefreshMetadata() {
            _timelineReady = false;
            ReadHeaderAndIndex();
            ReadMetadataChunk(metadata);
            System.Threading.Tasks.Task.Run(InitializeTimeline);
        }

        private void ReadHeaderAndIndex() {
            // Read header
            _fileStream.Seek(0, SeekOrigin.Begin);
            var header = new byte[16];
            _fileStream.Read(header, 0, 16);
            var magic = System.Text.Encoding.ASCII.GetString(header, 0, 4);
            if (magic != "VRRC") throw new Exception("Invalid file identifier");
            long indexOffset = BitConverter.ToInt64(header, 8);

            // Read index table
            _fileStream.Seek(indexOffset, SeekOrigin.Begin);
            int indexSize = (int)(_fileStream.Length - indexOffset);
            var indexBytes = new byte[indexSize];
            _fileStream.Read(indexBytes, 0, indexSize);

            var indexBuf = new ByteBuffer(indexBytes);
            var indexTable = IndexTable.GetRootAsIndexTable(indexBuf);

            _indexEntries = new List<(ulong, ulong, uint, ChunkType)>();
            for (int i = 0; i < indexTable.EntriesLength; i++) {
                var e = indexTable.Entries(i);
                if (e.HasValue) {
                    _indexEntries.Add((e.Value.Id, e.Value.Offset, e.Value.Size, e.Value.Type));
                }
            }
        }

        /// <summary>
        /// Called from main thread each Update(). Sets the current playback time and
        /// triggers window management (eviction + preload).
        /// </summary>
        public void SetPlaybackPosition(float timeInSeconds) {
            if (!_timelineReady) return;

            // Binary search for the chunk at this time
            _playbackChunkIdx = FindChunkForTime(timeInSeconds);

            // Evict chunks outside window
            var toEvict = _window.GetChunksToEvict(_playbackChunkIdx);
            foreach (var idx in toEvict) {
                EvictChunk(idx);
            }

            // Enqueue chunks that need loading
            var toLoad = _window.GetChunksToLoad(_playbackChunkIdx);
            foreach (var idx in toLoad) {
                _loadQueue.Enqueue(idx);
            }

            if (toLoad.Count > 0) {
                _workAvailable.Set();
            }
        }

        /// <summary>
        /// Returns true if the frame at the given index is loaded and available.
        /// </summary>
        public bool IsFrameLoaded(int frameIndex) {
            return GetFrame(frameIndex) != null;
        }

        /// <summary>
        /// Returns the Frame at the given global index, or null if not loaded.
        /// </summary>
        public VRRecorder.Core.Frame? GetFrame(int globalFrameIndex) {
            lock (_frameLock) {
                foreach (var kvp in _loadedBatches) {
                    var batch = kvp.Value;
                    int localIdx = globalFrameIndex - batch.GlobalStartFrameIndex;
                    if (localIdx >= 0 && localIdx < batch.FrameCount)
                        return batch.Frames[localIdx];
                }
            }
            return null;
        }

        /// <summary>
        /// Returns the DecodedFrameBatch containing the given global frame index,
        /// along with the local offset into that batch. Returns null if not loaded.
        /// </summary>
        public ReplayFrameBatch GetBatchForFrame(int globalFrameIndex, out int localIndex) {
            lock (_frameLock) {
                foreach (var kvp in _loadedBatches) {
                    var batch = kvp.Value;
                    int idx = globalFrameIndex - batch.GlobalStartFrameIndex;
                    if (idx >= 0 && idx < batch.FrameCount) {
                        localIndex = idx;
                        return batch;
                    }
                }
            }
            localIndex = -1;
            return null;
        }

        /// <summary>
        /// Returns true if audio data is available for the given timestamp.
        /// If there is no audio at this time (gap in primary recording), returns true.
        /// </summary>
        public bool IsAudioLoadedForTime(float timeInSeconds) {
            if (metadata?.audioRecordings == null || metadata.audioRecordings.Count == 0)
                return true; // No audio in recording, nothing to wait for

            foreach (var audio in metadata.audioRecordings) {
                float audioEnd = audio.timestamp + audio.durationInSeconds;
                if (timeInSeconds >= audio.timestamp && timeInSeconds < audioEnd) {
                    // This audio covers our time — check if data is loaded
                    return audio.data != null && audio.data.Length > 0;
                }
            }

            // No audio covers this time (gap in primary recording)
            return true;
        }

        /// <summary>
        /// Returns true if all data needed to play from the given frame/time is loaded.
        /// </summary>
        public bool IsReadyForPlayback(int frameIndex, float timeInSeconds) {
            if (metadata != null && frameIndex >= metadata.totalFrameCount) return true;
            return IsFrameLoaded(frameIndex) && IsAudioLoadedForTime(timeInSeconds);
        }

        #region Insertion / Annotation Support

        /// <summary>
        /// Switch to playing an annotation (insertion).
        /// Discards current window, rebuilds timeline from annotation chunk IDs.
        /// Returns the new MotionData for the annotation.
        /// </summary>
        public Core.Metadata LoadAnnotation(VRRecorder.Core.Annotation annotation) {
            // Clear current window and release all pooled batches
            ClearWindow();

            // Build annotation-specific MotionData
            var annotationData = new Core.Metadata();
            
            // Read metadata for annotation from parent metadata
            annotationData.firstFrameTimestamp = annotation.timestamp;
            annotationData.clipLengthInSeconds = annotation.durationInSeconds;
            annotationData.framesPerSecond = primaryMetadata.framesPerSecond;

            // Build timeline from annotation chunk IDs only
            var annotationChunkIds = new HashSet<ulong>(annotation.chunkIds);
            BuildAnnotationTimeline(annotationChunkIds, annotation.timestamp, annotationData);

            metadata = annotationData;

            // Start loading via pool
            SetPlaybackPosition(0f);

            return metadata;
        }

        /// <summary>
        /// Restore primary recording after leaving an insertion.
        /// Discards current window, rebuilds primary timeline.
        /// </summary>
        public void LoadPrimary() {
            ClearWindow();
            metadata = primaryMetadata;
            _timeline = _primaryTimeline;
            _chunkStartTimestamps = _primaryChunkTimestamps;
            _window.SetTotalChunkCount(_timeline.Length);
        }

        /// <summary>
        /// Read annotation data (for commentary). Returns MotionData + pooled frame batches.
        /// Frame batches are acquired from the pool. Caller is responsible for releasing them
        /// via ReleaseAnnotationBatches when the commentary ends.
        /// Does NOT switch the reader's primary state.
        /// </summary>
        public (Core.Metadata metadata, List<ReplayFrameBatch> frameBatches) ReadAnnotationData(VRRecorder.Core.Annotation annotation) {
            if (annotation.chunkIds == null || annotation.chunkIds.Count == 0)
                return (null, null);

            var annotationData = new Core.Metadata {
                firstFrameTimestamp = annotation.timestamp,
                clipLengthInSeconds = annotation.durationInSeconds,
                framesPerSecond = primaryMetadata?.framesPerSecond ?? 30
            };

            var targetIds = new HashSet<ulong>(annotation.chunkIds);
            var batches = new List<ReplayFrameBatch>();
            int frameCounter = 0;

            // Read the annotation chunks directly (synchronous)
            foreach (var entry in _indexEntries) {
                if (!targetIds.Contains(entry.id)) continue;
                
                var bytes = ReadChunkBytes(entry.offset, entry.size);
                var buf = new ByteBuffer(bytes);

                switch (entry.type) {
                    case ChunkType.Audio:
                        BinaryRecordingSerializer.ReadAudioChunk(AudioChunk.GetRootAsAudioChunk(buf), annotationData);
                        break;
                    case ChunkType.FrameBatch:
                        var fbBatch = FrameBatch.GetRootAsFrameBatch(buf);
                        int count = fbBatch.FramesLength;
                        if (count > 0) {
                            var decodedBatch = _batchPool.Acquire();
                            decodedBatch.GlobalStartFrameIndex = frameCounter;
                            decodedBatch.FrameCount = count;
                            for (int i = 0; i < count; i++) {
                                var fbFrame = fbBatch.Frames(i);
                                if (fbFrame.HasValue) {
                                    if (i < decodedBatch.Frames.Length) {
                                        BinaryRecordingSerializer.ReadFrameInto(fbFrame.Value, ref decodedBatch.Frames[i]);
                                    }
                                }
                            }
                            batches.Add(decodedBatch);
                            frameCounter += count;
                        }
                        break;
                }
            }

            annotationData.totalFrameCount = frameCounter;
            if (frameCounter > 0 && batches.Count > 0) {
                var lastBatch = batches[^1];
                annotationData.lastFrameTimestamp = lastBatch.Frames[lastBatch.FrameCount - 1].timestamp;
            }

            return (annotationData, batches);
        }

        /// <summary>
        /// Release annotation frame batches back to the pool.
        /// Call when a commentary ends.
        /// </summary>
        public void ReleaseAnnotationBatches(List<ReplayFrameBatch> batches) {
            if (batches == null) return;
            foreach (var batch in batches) {
                _batchPool.Release(batch);
            }
            batches.Clear();
        }

        #endregion

        #region Timeline Building

        private void ReadMetadataChunk(Core.Metadata target) {
            // Find last metadata entry
            (ulong id, ulong offset, uint size, ChunkType type) metaEntry = default;
            bool found = false;
            for (int i = _indexEntries.Count - 1; i >= 0; i--) {
                if (_indexEntries[i].type == ChunkType.Metadata) {
                    metaEntry = _indexEntries[i];
                    found = true;
                    break;
                }
            }
            if (!found) throw new Exception("No metadata chunk found in recording");

            var bytes = ReadChunkBytes(metaEntry.offset, metaEntry.size);
            var buf = new ByteBuffer(bytes);
            var meta = Binary.Metadata.GetRootAsMetadata(buf);
            BinaryRecordingSerializer.ReadMetadata(meta, target);
        }

        private void BuildPrimaryTimeline() {
            // Collect annotation chunk IDs to exclude from primary timeline
            var annotationChunkIds = new HashSet<ulong>();
            BinaryRecordingSerializer.CollectAnnotationChunkIds(metadata.commentaries, annotationChunkIds);
            BinaryRecordingSerializer.CollectAnnotationChunkIds(metadata.insertions, annotationChunkIds);

            // Build commentary chunk lookup: annotationName -> list of chunk IDs
            var commentaryChunkSets = new Dictionary<string, HashSet<ulong>>();
            foreach (var c in metadata.commentaries) {
                var set = new HashSet<ulong>(c.chunkIds);
                commentaryChunkSets[c.fileName] = set;
            }

            var timelineList = new List<ChunkInfo>();
            int frameIndexCounter = 0;
            var localEventIndex = new List<(int frameIndex, List<Core.Event> events)>();

            // First pass: add primary chunks (non-annotation, non-metadata)
            for (int i = 0; i < _indexEntries.Count; i++) {
                var entry = _indexEntries[i];
                if (entry.type == ChunkType.Metadata) continue;
                if (annotationChunkIds.Contains(entry.id)) continue;

                int actualFrameCount = 0;
                float chunkTimestamp = 0;

                if (entry.type == ChunkType.FrameBatch) {
                    var (count, ts) = GetFrameBatchMetaData(entry.offset, entry.size, frameIndexCounter, localEventIndex);
                    actualFrameCount = count;
                    chunkTimestamp = ts;
                } else if (entry.type == ChunkType.Audio) {
                    // Audio chunk timestamp: read it from header
                    chunkTimestamp = GetAudioChunkTimestamp(entry.offset, entry.size);
                } else {
                    continue;
                }

                var info = new ChunkInfo {
                    indexEntryIdx = i,
                    startTimestamp = chunkTimestamp,
                    type = entry.type,
                    isCommentary = false,
                    annotationName = null,
                    firstFrameIndex = entry.type == ChunkType.FrameBatch ? frameIndexCounter : -1,
                    frameCount = actualFrameCount
                };

                if (entry.type == ChunkType.FrameBatch) {
                    frameIndexCounter += actualFrameCount;
                }

                timelineList.Add(info);
            }

            metadata.totalFrameCount = frameIndexCounter;

            foreach (var ci in timelineList) {
                if (ci.type == ChunkType.Audio) {
                    var entry = _indexEntries[ci.indexEntryIdx];
                    var bytes = ReadChunkBytes(entry.offset, entry.size);
                    var buf = new ByteBuffer(bytes);
                    var audio = AudioChunk.GetRootAsAudioChunk(buf);

                    var existing = metadata.audioRecordings.Find(a => a.fileName == audio.FileName);
                    if (existing == null) {
                        metadata.audioRecordings.Add(new Core.AudioRecording {
                            timestamp = audio.Timestamp,
                            durationInSeconds = audio.DurationSeconds,
                            fileName = audio.FileName,
                            data = null
                        });
                    }
                }
            }

            // Now insert commentary chunks into the timeline at their timestamps
            foreach (var commentary in metadata.commentaries) {
                if (!commentaryChunkSets.ContainsKey(commentary.fileName)) continue;
                var chunkIds = commentaryChunkSets[commentary.fileName];

                // Remove primary audio chunks that fall within commentary time range
                float commStart = commentary.timestamp;
                float commEnd = commentary.timestamp + commentary.durationInSeconds;
                timelineList.RemoveAll(ci =>
                    ci.type == ChunkType.Audio && !ci.isCommentary &&
                    ci.startTimestamp >= commStart && ci.startTimestamp < commEnd);

                // Add commentary chunks
                int commFrameIdx = 0;
                for (int i = 0; i < _indexEntries.Count; i++) {
                    var entry = _indexEntries[i];
                    if (!chunkIds.Contains(entry.id)) continue;
                    if (entry.type == ChunkType.Metadata) continue;

                    if (entry.type == ChunkType.Audio) {
                        var info = new ChunkInfo {
                            indexEntryIdx = i,
                            startTimestamp = commStart, // Will be refined
                            type = entry.type,
                            isCommentary = true,
                            annotationName = commentary.fileName,
                            firstFrameIndex = commFrameIdx,
                            frameCount = 0
                        };

                        // Read timestamp from audio chunk
                        var bytes = ReadChunkBytes(entry.offset, entry.size);
                        var abuf = new ByteBuffer(bytes);
                        var aChunk = AudioChunk.GetRootAsAudioChunk(abuf);
                        info.startTimestamp = aChunk.Timestamp;
                        timelineList.Add(info);
                    } else if (entry.type == ChunkType.FrameBatch) {
                        // Ignore commentary frame batches in the primary timeline
                        // They are loaded on-demand by CommentaryReplay
                    }
                }
            }

            // Sort timeline by timestamp
            timelineList.Sort((a, b) => a.startTimestamp.CompareTo(b.startTimestamp));

            _timeline = timelineList.ToArray();
            _chunkStartTimestamps = new float[_timeline.Length];
            for (int i = 0; i < _timeline.Length; i++) {
                _chunkStartTimestamps[i] = _timeline[i].startTimestamp;
            }

            _window.SetTotalChunkCount(_timeline.Length);
            EventIndex = localEventIndex;
        }

        private void BuildAnnotationTimeline(HashSet<ulong> chunkIds, float annotationStartTime, Core.Metadata annotationData) {
            var timelineList = new List<ChunkInfo>();
            int frameIndexCounter = 0;

            for (int i = 0; i < _indexEntries.Count; i++) {
                var entry = _indexEntries[i];
                if (!chunkIds.Contains(entry.id)) continue;
                if (entry.type == ChunkType.Metadata) continue;

                int actualFrameCount = 0;
                float chunkTimestamp = annotationStartTime;

                if(entry.type == ChunkType.Audio) {
                    chunkTimestamp = GetAudioChunkTimestamp(entry.offset, entry.size);
                } else if (entry.type == ChunkType.FrameBatch) {
                    var (count, ts) = GetFrameBatchMetaData(entry.offset, entry.size);
                    actualFrameCount = count;
                    chunkTimestamp = ts;
                }

                var info = new ChunkInfo {
                    indexEntryIdx = i,
                    startTimestamp = chunkTimestamp,
                    type = entry.type,
                    isCommentary = false,
                    annotationName = null,
                    firstFrameIndex = entry.type == ChunkType.FrameBatch ? frameIndexCounter : -1,
                    frameCount = actualFrameCount
                };

                if (entry.type == ChunkType.FrameBatch) {
                    frameIndexCounter += actualFrameCount;
                }

                timelineList.Add(info);
            }

            annotationData.totalFrameCount = frameIndexCounter;

            timelineList.Sort((a, b) => a.startTimestamp.CompareTo(b.startTimestamp));

            _timeline = timelineList.ToArray();
            _chunkStartTimestamps = new float[_timeline.Length];
            for (int i = 0; i < _timeline.Length; i++) {
                _chunkStartTimestamps[i] = _timeline[i].startTimestamp;
            }

            _window.SetTotalChunkCount(_timeline.Length);
        }

        #endregion

        #region Worker Thread

        private void WorkerLoop() {
            while (!_disposed) {
                _workAvailable.Wait();
                _workAvailable.Reset();

                while (_loadQueue.TryDequeue(out int chunkIdx)) {
                    if (_disposed) return;
                    if (_window.IsLoaded(chunkIdx)) continue;
                    if (chunkIdx < 0 || chunkIdx >= _timeline.Length) continue;

                    try {
                        LoadChunk(chunkIdx);
                    } catch (Exception e) {
                        Debug.LogError($"[StreamingReader] Error loading chunk {chunkIdx}: {e}");
                    }
                }
            }
        }

        private void LoadChunk(int timelineIdx) {
            var info = _timeline[timelineIdx];
            var entry = _indexEntries[info.indexEntryIdx];

            // Acquire read buffer
            var buffer = _bufferPool.Acquire((int)entry.size);
            int bytesRead;

            lock (_fileStream) {
                _fileStream.Seek((long)entry.offset, SeekOrigin.Begin);
                bytesRead = _fileStream.Read(buffer, 0, (int)entry.size);
            }

            var buf = new ByteBuffer(buffer, 0);

            switch (entry.type) {
                case ChunkType.FrameBatch:
                    LoadFrameBatch(buf, info, timelineIdx);
                    break;
                case ChunkType.Audio:
                    LoadAudioChunk(buf, info);
                    break;
            }

            _bufferPool.Release(buffer);
            _window.MarkLoaded(timelineIdx);
        }

        private void LoadFrameBatch(ByteBuffer buf, ChunkInfo info, int timelineIdx) {
            var fbBatch = FrameBatch.GetRootAsFrameBatch(buf);
            int actualFrameCount = fbBatch.FramesLength;

            // Commentary frames are loaded on-demand via ReadAnnotationData
            if (info.isCommentary) {
                return;
            }

            var decodedBatch = _batchPool.Acquire();
            decodedBatch.GlobalStartFrameIndex = info.firstFrameIndex;
            decodedBatch.FrameCount = actualFrameCount;

            for (int i = 0; i < actualFrameCount; i++) {
                var fbFrame = fbBatch.Frames(i);
                if (fbFrame.HasValue && i < decodedBatch.Frames.Length) {
                    BinaryRecordingSerializer.ReadFrameInto(fbFrame.Value, ref decodedBatch.Frames[i]);
                }
            }

            lock (_frameLock) {
                // Correct the frame count for this chunk if our estimate was wrong
                if (actualFrameCount != info.frameCount) {
                    var corrected = info;
                    corrected.frameCount = actualFrameCount;
                    _timeline[timelineIdx] = corrected;
                }

                _loadedBatches[timelineIdx] = decodedBatch;
            }
        }

        private void LoadAudioChunk(ByteBuffer buf, ChunkInfo info) {
            var audioChunk = AudioChunk.GetRootAsAudioChunk(buf);
            var audioData = audioChunk.GetDataArray();
            string fileName = audioChunk.FileName;

            lock (_audioLock) {
                var existing = metadata.audioRecordings.Find(a => a.fileName == fileName);
                if (existing != null) {
                    if (existing.data == null) {
                        existing.data = audioData;
                    } else {
                        // Concatenate
                        var combined = new byte[existing.data.Length + audioData.Length];
                        Buffer.BlockCopy(existing.data, 0, combined, 0, existing.data.Length);
                        Buffer.BlockCopy(audioData, 0, combined, existing.data.Length, audioData.Length);
                        existing.data = combined;
                    }
                    existing.durationInSeconds = audioChunk.DurationSeconds;
                } else {
                    metadata.audioRecordings.Add(new Core.AudioRecording {
                        timestamp = audioChunk.Timestamp,
                        durationInSeconds = audioChunk.DurationSeconds,
                        fileName = fileName,
                        data = audioData
                    });
                }
            }
        }

        private (int count, float firstTimestamp) GetFrameBatchMetaData(ulong offset, uint size,
            int firstFrameIndex = -1, List<(int frameIndex, List<Core.Event> events)> eventAccumulator = null) {
            byte[] bytes = ReadChunkBytes(offset, size);
            var buf = new ByteBuffer(bytes);
            var batch = FrameBatch.GetRootAsFrameBatch(buf);
            int count = batch.FramesLength;
            float ts = 0;
            if (count > 0) {
                var f = batch.Frames(0);
                if (f.HasValue) ts = f.Value.Timestamp;
            }
            if (firstFrameIndex >= 0 && eventAccumulator != null) {
                for (int i = 0; i < count; i++) {
                    var f = batch.Frames(i);
                    if (!f.HasValue || f.Value.EventsLength == 0) continue;
                    var events = new List<Core.Event>(f.Value.EventsLength);
                    for (int j = 0; j < f.Value.EventsLength; j++) {
                        var evt = f.Value.Events(j);
                        if (evt.HasValue) events.Add(BinaryRecordingSerializer.ReadEventData(evt.Value));
                    }
                    if (events.Count > 0) eventAccumulator.Add((firstFrameIndex + i, events));
                }
            }
            return (count, ts);
        }

        private float GetAudioChunkTimestamp(ulong offset, uint size) {
            byte[] bytes = ReadChunkBytes(offset, size);
            var buf = new ByteBuffer(bytes);
            var audio = AudioChunk.GetRootAsAudioChunk(buf);
            return audio.Timestamp;
        }

        #endregion

        #region Helpers

        private byte[] ReadChunkBytes(ulong offset, uint size) {
            var bytes = new byte[size];
            lock (_fileStream) {
                _fileStream.Seek((long)offset, SeekOrigin.Begin);
                _fileStream.Read(bytes, 0, (int)size);
            }
            return bytes;
        }

        private int FindChunkForTime(float time) {
            if (_chunkStartTimestamps == null || _chunkStartTimestamps.Length == 0) return 0;

            int lo = 0, hi = _chunkStartTimestamps.Length - 1;
            while (lo < hi) {
                int mid = lo + (hi - lo) / 2;
                if (_chunkStartTimestamps[mid] < time)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            // lo is the first chunk with timestamp >= time
            // We want the chunk that contains this time, so go one back if needed
            if (lo > 0 && _chunkStartTimestamps[lo] > time) {
                lo--;
            }
            return lo;
        }

        private void EvictChunk(int timelineIdx) {
            if (timelineIdx < 0 || timelineIdx >= _timeline.Length) return;
            var info = _timeline[timelineIdx];

            if (info.type == ChunkType.FrameBatch && !info.isCommentary) {
                lock (_frameLock) {
                    if (_loadedBatches.TryGetValue(timelineIdx, out var batch)) {
                        _loadedBatches.Remove(timelineIdx);
                        _batchPool.Release(batch);
                    }
                }
            }

            // Audio chunks: we don't evict audio data once loaded (keep in memory)
            // This avoids reloading audio on small backward seeks.

            _window.MarkEvicted(timelineIdx);
        }

        private void ClearWindow() {
            _window.Clear();
            while (_loadQueue.TryDequeue(out _)) { }
            lock (_frameLock) {
                foreach (var batch in _loadedBatches.Values) {
                    _batchPool.Release(batch);
                }
                _loadedBatches.Clear();
            }
        }

        #endregion

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;

            _workAvailable.Set(); // Wake up worker so it can exit
            _workerThread?.Join(2000);

            _fileStream?.Dispose();
            _workAvailable?.Dispose();
        }
    }
}
