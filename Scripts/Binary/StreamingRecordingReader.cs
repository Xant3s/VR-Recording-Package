using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Google.FlatBuffers;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Streaming binary recording reader with two modes:
    /// - Progressive mode (short recordings): loads all frames into a list via background thread.
    /// - Windowed mode (long recordings): maintains a sliding window of frames around playback position.
    /// Metadata and audio are always loaded eagerly. Audio flows through the result queue.
    /// </summary>
    public class StreamingRecordingReader : IDisposable {
        private const string FILE_IDENTIFIER = "VRRC";
        private const int POOL_SIZE = 8;
        private const int TARGET_BUFFER_SIZE = 128 * 1024;
        private const int RESULT_QUEUE_CAPACITY = 16;

        /// <summary>
        /// Recordings with at least this many frames use windowed mode (2 min at 30fps).
        /// </summary>
        public const int WINDOWING_THRESHOLD = 3600;

        private const int WINDOW_BEHIND = 1200; // 40s at 30fps
        private const int WINDOW_AHEAD = 1200;

        // IO
        private readonly FileStream _fileStream;
        private readonly object _fileStreamLock = new object();

        // Index
        private readonly List<(ulong id, ulong offset, uint size, ChunkType type)> _indexEntries;
        private readonly HashSet<ulong> _annotationChunkIds;

        // Annotation pre-loading (used in both modes)
        private readonly List<Core.Annotation> _allAnnotations;
        private readonly Dictionary<ulong, MotionData> _annotationCache;
        private readonly object _annotationCacheLock = new object();

        // Producer-consumer (audio + annotation results in both modes; frames in progressive mode only)
        private readonly BlockingCollection<IReadResult> _resultQueue;
        private readonly ReadBufferPool _bufferPool;
        private readonly Task _producerTask;
        private readonly CancellationTokenSource _cts;

        // State
        private bool _disposed;
        private volatile bool _producerDone;
        private volatile int _loadedFrameCount;

        // Windowed mode
        private readonly bool _isWindowed;
        private ChunkMap _primaryChunkMap;
        private FrameWindow _primaryWindow;
        private volatile int _targetCenter;
        private readonly ManualResetEventSlim _windowChangedEvent;

        // Annotation windowed mode (set by ReadAnnotationData for long annotations)
        private volatile FrameWindow _annotationWindow;
        private volatile ChunkMap _annotationChunkMap;
        private volatile float _activeAnnotationTimestamp;

        // Insertion swap (saved state)
        private ChunkMap _savedPrimaryChunkMap;
        private FrameWindow _savedPrimaryWindow;
        private MotionData _savedMotionData;

        public bool IsFullyLoaded => _producerDone && _resultQueue.Count == 0;
        public int LoadedFrameCount => _loadedFrameCount;
        public bool IsWindowed => _isWindowed;
        public ChunkMap PrimaryChunkMap => _primaryChunkMap;
        public IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> IndexEntries => _indexEntries;

        /// <summary>
        /// Opens a .binrec file. Reads header, index table, and metadata synchronously.
        /// For long recordings, builds a ChunkMap and starts windowed background loading.
        /// For short recordings, starts progressive background loading (loads all frames).
        /// </summary>
        public StreamingRecordingReader(string filePath, out MotionData motionData) {
            _fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            _indexEntries = new List<(ulong id, ulong offset, uint size, ChunkType type)>();
            _annotationChunkIds = new HashSet<ulong>();
            _allAnnotations = new List<Core.Annotation>();
            _annotationCache = new Dictionary<ulong, MotionData>();
            _cts = new CancellationTokenSource();
            _bufferPool = new ReadBufferPool(POOL_SIZE, TARGET_BUFFER_SIZE);
            _resultQueue = new BlockingCollection<IReadResult>(RESULT_QUEUE_CAPACITY);
            _windowChangedEvent = new ManualResetEventSlim(false);

            motionData = new MotionData();

            // ---- SYNCHRONOUS: Header + Index + Metadata ----
            ReadHeaderAndIndex();
            ReadAllMetadata(motionData);

            // ---- Decide mode based on frame count ----
            if (motionData.totalFrameCount >= WINDOWING_THRESHOLD) {
                _isWindowed = true;

                // Build ChunkMap by scanning all FrameBatch headers
                _primaryChunkMap = ChunkMap.Build(_fileStream, _fileStreamLock, _indexEntries, _annotationChunkIds);

                // Create windowed frame storage
                _primaryWindow = new FrameWindow(WINDOW_BEHIND, WINDOW_AHEAD);
                _primaryWindow.SetTotalFrameCount(motionData.totalFrameCount);

                // Replace MotionData.frames with window-backed FrameList
                motionData.frames = new FrameList(
                    _primaryWindow,
                    _primaryChunkMap.AllTimestamps,
                    motionData.totalFrameCount,
                    _primaryChunkMap.EventIndex);

                Debug.Log($"[StreamingRecordingReader] Windowed mode: {motionData.totalFrameCount} frames, " +
                          $"{_primaryChunkMap.Chunks.Length} chunks, window [{WINDOW_BEHIND},{WINDOW_AHEAD}]");

                _producerTask = Task.Run(() => WindowedProducerLoop(_cts.Token));
            } else {
                _isWindowed = false;
                _producerTask = Task.Run(() => ProgressiveProducerLoop(_cts.Token));
            }
        }

        #region Synchronous Initialization (Constructor)

        private void ReadHeaderAndIndex() {
            Debug.Log($"[StreamingRecordingReader] Reading Header at 0 (ReadHeaderAndIndex)");
            var header = new byte[16];
            _fileStream.Read(header, 0, 16);
            var magic = Encoding.ASCII.GetString(header, 0, 4);
            if (magic != FILE_IDENTIFIER) throw new Exception("Invalid file identifier");
            long indexOffset = BitConverter.ToInt64(header, 8);

            var indexSize = (int)(_fileStream.Length - indexOffset);
            var indexBytes = new byte[indexSize];
            Debug.Log($"[StreamingRecordingReader] Seeking to {indexOffset} (Index Table)");
            _fileStream.Seek(indexOffset, SeekOrigin.Begin);
            _fileStream.Read(indexBytes, 0, indexSize);

            var indexBuf = new ByteBuffer(indexBytes);
            var indexTable = IndexTable.GetRootAsIndexTable(indexBuf);

            for (int i = 0; i < indexTable.EntriesLength; i++) {
                var e = indexTable.Entries(i);
                if (e.HasValue) {
                    _indexEntries.Add((e.Value.Id, e.Value.Offset, e.Value.Size, e.Value.Type));
                }
            }
        }

        private void ReadAllMetadata(MotionData motionData) {
            foreach (var entry in _indexEntries) {
                if (entry.type != ChunkType.Metadata) continue;
                var chunkBytes = ReadChunkBytesLocked(entry.offset, entry.size);
                var buf = new ByteBuffer(chunkBytes);
                var meta = Metadata.GetRootAsMetadata(buf);
                BinaryRecordingSerializer.ReadMetadata(meta, motionData);

                BinaryRecordingSerializer.CollectAnnotationChunkIds(motionData.commentaries, _annotationChunkIds);
                BinaryRecordingSerializer.CollectAnnotationChunkIds(motionData.insertions, _annotationChunkIds);
            }

            _allAnnotations.AddRange(motionData.commentaries);
            _allAnnotations.AddRange(motionData.insertions);
        }

        #endregion

        #region Public API

        /// <summary>
        /// Updates the playback position for window management. Windowed mode only.
        /// Call from main thread each Update().
        /// </summary>
        public void SetPlaybackPosition(int frameIndex) {
            if (!_isWindowed) return;
            _targetCenter = frameIndex;
            _primaryWindow?.UpdateWindow(frameIndex);
            _windowChangedEvent.Set();
        }

        /// <summary>
        /// Drains results from the background thread into MotionData.
        /// In windowed mode: drains audio results and triggers eviction.
        /// In progressive mode: drains all results (frames + audio + annotations).
        /// Call once per frame from ReplayManager.Update().
        /// </summary>
        public bool DrainResults(MotionData motionData) {
            bool addedFrames = false;

            // Drain the result queue (audio, annotations, frames in progressive mode)
            while (_resultQueue.TryTake(out var result)) {
                switch (result) {
                    case FrameBatchResult fbr:
                        // Progressive mode only — frames go through queue
                        motionData.frames.AddRange(fbr.Frames);
                        _loadedFrameCount = motionData.frames.Count;
                        addedFrames = true;
                        break;

                    case AudioDataResult adr:
                        var existing = motionData.audioRecordings.Find(a => a.fileName == adr.FileName);
                        if (existing != null) {
                            if (existing.data == null) {
                                existing.data = adr.Data;
                            } else {
                                var combined = new byte[existing.data.Length + adr.Data.Length];
                                Buffer.BlockCopy(existing.data, 0, combined, 0, existing.data.Length);
                                Buffer.BlockCopy(adr.Data, 0, combined, existing.data.Length, adr.Data.Length);
                                existing.data = combined;
                            }
                            existing.durationInSeconds = adr.DurationSeconds;
                        } else {
                            motionData.audioRecordings.Add(new Core.AudioRecording {
                                timestamp = adr.Timestamp,
                                durationInSeconds = adr.DurationSeconds,
                                fileName = adr.FileName,
                                data = adr.Data
                            });
                        }
                        break;

                    case AnnotationCacheResult acr:
                        lock (_annotationCacheLock) {
                            _annotationCache[acr.CacheKey] = acr.Data;
                        }
                        break;

                    case CompletionResult:
                        break;
                }
            }

            // Windowed mode: evict frames outside the window
            if (_isWindowed) {
                _primaryWindow?.Evict(_primaryChunkMap);
                _annotationWindow?.Evict(_annotationChunkMap);
                addedFrames = _primaryWindow != null && _primaryWindow.IsLoaded(_targetCenter);
            }

            return addedFrames;
        }

        /// <summary>
        /// Reads annotation data. Checks cache first (may have been pre-loaded by background thread).
        /// For long annotations in windowed mode: builds a windowed MotionData and registers
        /// the annotation for background window servicing.
        /// </summary>
        public MotionData ReadAnnotationData(Core.Annotation annotation) {
            if (annotation.chunkIds == null || annotation.chunkIds.Count == 0) return new MotionData();

            var cacheKey = annotation.chunkIds[0];

            lock (_annotationCacheLock) {
                if (_annotationCache.TryGetValue(cacheKey, out var cached)) return cached;
            }

            // Synchronous fallback — same behavior as old implementation
            var targetIds = new HashSet<ulong>(annotation.chunkIds);
            var annotationData = LoadAnnotationChunksInternal(targetIds);

            annotationData.firstFrameTimestamp = annotation.timestamp;
            annotationData.clipLengthInSeconds = annotation.durationInSeconds;
            annotationData.framesPerSecond = 30;
            if (annotationData.frames.Count > 0) {
                annotationData.totalFrameCount = annotationData.frames.Count;
                annotationData.lastFrameTimestamp = annotationData.frames.LastFrame().timestamp;
            }

            lock (_annotationCacheLock) {
                _annotationCache[cacheKey] = annotationData;
            }

            // If windowed mode is active, register annotation for background servicing
            if (_isWindowed) {
                _activeAnnotationTimestamp = annotation.timestamp;
            }

            return annotationData;
        }

        /// <summary>
        /// Unloads the active annotation from windowed servicing.
        /// </summary>
        public void UnloadAnnotation() {
            _annotationWindow?.Clear();
            _annotationWindow = null;
            _annotationChunkMap = null;
        }

        /// <summary>
        /// Swaps the primary window to serve an insertion's data.
        /// Saves the current primary state for later restoration.
        /// Returns a windowed MotionData for the insertion.
        /// </summary>
        public MotionData SwapPrimaryToAnnotation(Core.Annotation insertion) {
            // Save current primary state
            _savedPrimaryChunkMap = _primaryChunkMap;
            _savedPrimaryWindow = _primaryWindow;

            // Load the insertion data
            var targetIds = new HashSet<ulong>(insertion.chunkIds);

            // Build ChunkMap for insertion
            var insertionChunkMap = ChunkMap.BuildForAnnotation(
                _fileStream, _fileStreamLock, _indexEntries, targetIds);

            var insertionData = new MotionData();
            insertionData.firstFrameTimestamp = insertion.timestamp;
            insertionData.clipLengthInSeconds = insertion.durationInSeconds;
            insertionData.framesPerSecond = 30;

            // Load audio synchronously (audio is always eager)
            foreach (var entry in _indexEntries) {
                if (!targetIds.Contains(entry.id)) continue;
                if (entry.type != ChunkType.Audio) continue;
                var chunkBytes = ReadChunkBytesLocked(entry.offset, entry.size);
                var buf = new ByteBuffer(chunkBytes);
                BinaryRecordingSerializer.ReadAudioChunk(AudioChunk.GetRootAsAudioChunk(buf), insertionData);
            }

            if (insertionChunkMap.TotalFrameCount >= WINDOWING_THRESHOLD) {
                // Windowed insertion
                var insertionWindow = new FrameWindow(WINDOW_BEHIND, WINDOW_AHEAD);
                insertionWindow.SetTotalFrameCount(insertionChunkMap.TotalFrameCount);

                insertionData.totalFrameCount = insertionChunkMap.TotalFrameCount;
                insertionData.frames = new FrameList(
                    insertionWindow,
                    insertionChunkMap.AllTimestamps,
                    insertionChunkMap.TotalFrameCount,
                    insertionChunkMap.EventIndex);

                if (insertionChunkMap.TotalFrameCount > 0) {
                    insertionData.lastFrameTimestamp =
                        insertionChunkMap.AllTimestamps[insertionChunkMap.TotalFrameCount - 1];
                }

                // Swap primary to insertion
                _primaryChunkMap = insertionChunkMap;
                _primaryWindow = insertionWindow;
                _targetCenter = 0;
                _windowChangedEvent.Set();
            } else {
                // Short insertion — load all frames synchronously
                foreach (var entry in _indexEntries) {
                    if (!targetIds.Contains(entry.id)) continue;
                    if (entry.type != ChunkType.FrameBatch) continue;
                    var chunkBytes = ReadChunkBytesLocked(entry.offset, entry.size);
                    var buf = new ByteBuffer(chunkBytes);
                    BinaryRecordingSerializer.ReadFrameBatch(FrameBatch.GetRootAsFrameBatch(buf), insertionData);
                }
                insertionData.totalFrameCount = insertionData.frames.Count;
                if (insertionData.frames.Count > 0) {
                    insertionData.lastFrameTimestamp = insertionData.frames.LastFrame().timestamp;
                }
            }

            return insertionData;
        }

        /// <summary>
        /// Restores the primary window after an insertion swap.
        /// </summary>
        public void RestorePrimary() {
            if (_savedPrimaryChunkMap != null) {
                _primaryChunkMap = _savedPrimaryChunkMap;
                _primaryWindow = _savedPrimaryWindow;
                _savedPrimaryChunkMap = null;
                _savedPrimaryWindow = null;
                _windowChangedEvent.Set();
            }
        }

        /// <summary>
        /// Reads and concatenates all audio chunk data for the given fileName.
        /// Synchronous fallback for lazy audio loading.
        /// </summary>
        public byte[] ReadAudioData(string fileName) {
            var segments = new List<byte[]>();

            foreach (var entry in _indexEntries) {
                if (entry.type != ChunkType.Audio) continue;
                if (_annotationChunkIds.Contains(entry.id)) continue;

                var chunkBytes = ReadChunkBytesLocked(entry.offset, entry.size);
                var buf = new ByteBuffer(chunkBytes);
                var audioChunk = AudioChunk.GetRootAsAudioChunk(buf);

                if (audioChunk.FileName != fileName) continue;
                segments.Add(audioChunk.GetDataArray());
            }

            if (segments.Count == 0) return null;
            if (segments.Count == 1) return segments[0];

            int totalLength = 0;
            foreach (var seg in segments) totalLength += seg.Length;
            var combined = new byte[totalLength];
            int offset = 0;
            foreach (var seg in segments) {
                Buffer.BlockCopy(seg, 0, combined, offset, seg.Length);
                offset += seg.Length;
            }
            return combined;
        }

        #endregion

        #region Progressive Producer Loop (Short Recordings)

        private void ProgressiveProducerLoop(CancellationToken ct) {
            try {
                // Phase 1: Read main recording chunks (FrameBatch + Audio, skip metadata & annotations)
                foreach (var entry in _indexEntries) {
                    if (ct.IsCancellationRequested) return;
                    if (entry.type == ChunkType.Metadata) continue;
                    if (_annotationChunkIds.Contains(entry.id)) continue;

                    switch (entry.type) {
                        case ChunkType.FrameBatch:
                            ReadFrameBatchToQueue(entry, ct);
                            break;
                        case ChunkType.Audio:
                            ReadAudioChunkToQueue(entry, ct);
                            break;
                    }
                }

                // Phase 2: Pre-load annotation data
                PreLoadAnnotations(ct);

                _resultQueue.Add(new CompletionResult(), ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) {
                Debug.LogError($"[StreamingRecordingReader] Progressive producer error: {e}");
                try { _resultQueue.Add(new CompletionResult(), CancellationToken.None); } catch { }
            }
            finally {
                _producerDone = true;
            }
        }

        #endregion

        #region Windowed Producer Loop (Long Recordings)

        private void WindowedProducerLoop(CancellationToken ct) {
            try {
                // Phase 1: Load all main audio chunks eagerly
                foreach (var entry in _indexEntries) {
                    if (ct.IsCancellationRequested) return;
                    if (entry.type != ChunkType.Audio) continue;
                    if (_annotationChunkIds.Contains(entry.id)) continue;
                    ReadAudioChunkToQueue(entry, ct);
                }

                // Phase 2: Pre-load annotation data (list mode, same as progressive)
                PreLoadAnnotations(ct);

                // Signal audio + annotations are done
                _resultQueue.Add(new CompletionResult(), ct);

                // Phase 3: Window servicing loop
                while (!ct.IsCancellationRequested) {
                    _windowChangedEvent.Wait(100, ct);
                    _windowChangedEvent.Reset();

                    // Service primary window
                    ServiceWindow(
                        _primaryWindow, _primaryChunkMap, _targetCenter, ct);

                    // Service annotation window (if active)
                    var annotWin = _annotationWindow;
                    var annotMap = _annotationChunkMap;
                    if (annotWin != null && annotMap != null) {
                        // Derive annotation center from main timestamp
                        var mainTimestamps = _primaryChunkMap?.AllTimestamps;
                        int mainCenter = _targetCenter;
                        if (mainTimestamps != null && mainCenter >= 0 && mainCenter < mainTimestamps.Length) {
                            float mainTime = mainTimestamps[mainCenter];
                            float annotTime = mainTime - _activeAnnotationTimestamp;
                            int annotCenter = Mathf.FloorToInt(annotTime * 30f);
                            annotCenter = Mathf.Clamp(annotCenter, 0, annotMap.TotalFrameCount - 1);
                            annotWin.UpdateWindow(annotCenter);
                            ServiceWindow(annotWin, annotMap, annotCenter, ct);
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) {
                Debug.LogError($"[StreamingRecordingReader] Windowed producer error: {e}");
            }
            finally {
                _producerDone = true;
            }
        }

        /// <summary>
        /// Loads chunks needed for the window centered at centerFrame.
        /// Loads center chunk first, then expands outward.
        /// Preempts if _targetCenter changes (seek happened).
        /// </summary>
        private void ServiceWindow(FrameWindow window, ChunkMap chunkMap, int centerFrame, CancellationToken ct) {
            if (window == null || chunkMap == null || chunkMap.Chunks.Length == 0) return;

            int winStart = Math.Max(0, centerFrame - WINDOW_BEHIND);
            int winEnd = Math.Min(chunkMap.TotalFrameCount, centerFrame + WINDOW_AHEAD);

            // Get the chunk range we need
            var (firstChunk, lastChunk) = chunkMap.GetChunksForRange(winStart, winEnd);

            // Find center chunk
            int centerChunk = chunkMap.GetChunkIndexForFrame(
                Math.Min(centerFrame, chunkMap.TotalFrameCount - 1));
            if (centerChunk < 0) centerChunk = firstChunk;

            // Load center chunk first if not loaded
            if (!window.IsChunkLoaded(centerChunk)) {
                LoadChunkIntoWindow(window, chunkMap, centerChunk, ct);
            }

            // Expand outward from center
            int lo = centerChunk - 1;
            int hi = centerChunk + 1;
            while (lo >= firstChunk || hi <= lastChunk) {
                if (ct.IsCancellationRequested) return;

                // Check for preemption (target changed significantly)
                if (window == _primaryWindow && Math.Abs(_targetCenter - centerFrame) > 300) return;

                if (hi <= lastChunk) {
                    if (!window.IsChunkLoaded(hi))
                        LoadChunkIntoWindow(window, chunkMap, hi, ct);
                    hi++;
                }

                if (lo >= firstChunk) {
                    if (!window.IsChunkLoaded(lo))
                        LoadChunkIntoWindow(window, chunkMap, lo, ct);
                    lo--;
                }
            }
        }

        /// <summary>
        /// Reads a single chunk from disk, deserializes it, and loads frames into the window.
        /// </summary>
        private void LoadChunkIntoWindow(FrameWindow window, ChunkMap chunkMap, int chunkIdx, CancellationToken ct) {
            if (ct.IsCancellationRequested) return;

            var chunkInfo = chunkMap.Chunks[chunkIdx];
            var entry = _indexEntries[chunkInfo.indexEntryIdx];

            var buffer = _bufferPool.Acquire((int)entry.size);
            try {
                ReadIntoBufferLocked(entry.offset, buffer, (int)entry.size);

                byte[] chunkBytes;
                if (buffer.Length == (int)entry.size) {
                    chunkBytes = buffer;
                } else {
                    chunkBytes = new byte[entry.size];
                    Buffer.BlockCopy(buffer, 0, chunkBytes, 0, (int)entry.size);
                }

                var fbBuf = new ByteBuffer(chunkBytes);
                var batch = FrameBatch.GetRootAsFrameBatch(fbBuf);
                var frames = new List<Core.Frame>(batch.FramesLength);
                for (int i = 0; i < batch.FramesLength; i++) {
                    var frame = batch.Frames(i);
                    if (frame.HasValue)
                        frames.Add(BinaryRecordingSerializer.ReadFrame(frame.Value));
                }

                // Load directly into window (thread-safe via ConcurrentDictionary)
                window.LoadBatch(chunkInfo.startFrame, frames, chunkIdx);
                Interlocked.Add(ref _loadedFrameCount, frames.Count);
            }
            finally {
                _bufferPool.Release(buffer);
            }
        }

        #endregion

        #region Shared Producer Helpers

        private void PreLoadAnnotations(CancellationToken ct) {
            foreach (var annotation in _allAnnotations) {
                if (ct.IsCancellationRequested) return;
                if (annotation.chunkIds == null || annotation.chunkIds.Count == 0) continue;

                var cacheKey = annotation.chunkIds[0];

                lock (_annotationCacheLock) {
                    if (_annotationCache.ContainsKey(cacheKey)) continue;
                }

                var targetIds = new HashSet<ulong>(annotation.chunkIds);
                var annotationData = LoadAnnotationChunksInternal(targetIds);

                annotationData.firstFrameTimestamp = annotation.timestamp;
                annotationData.clipLengthInSeconds = annotation.durationInSeconds;
                annotationData.framesPerSecond = 30;
                if (annotationData.frames.Count > 0) {
                    annotationData.totalFrameCount = annotationData.frames.Count;
                    annotationData.lastFrameTimestamp = annotationData.frames.LastFrame().timestamp;
                }

                _resultQueue.Add(new AnnotationCacheResult {
                    CacheKey = cacheKey,
                    Data = annotationData
                }, ct);
            }
        }

        private void ReadFrameBatchToQueue((ulong id, ulong offset, uint size, ChunkType type) entry, CancellationToken ct) {
            var buffer = _bufferPool.Acquire((int)entry.size);
            try {
                ReadIntoBufferLocked(entry.offset, buffer, (int)entry.size);

                byte[] chunkBytes;
                if (buffer.Length == (int)entry.size) {
                    chunkBytes = buffer;
                } else {
                    chunkBytes = new byte[entry.size];
                    Buffer.BlockCopy(buffer, 0, chunkBytes, 0, (int)entry.size);
                }

                var fbBuf = new ByteBuffer(chunkBytes);
                var batch = FrameBatch.GetRootAsFrameBatch(fbBuf);
                var frames = new List<Core.Frame>(batch.FramesLength);
                for (int i = 0; i < batch.FramesLength; i++) {
                    var frame = batch.Frames(i);
                    if (frame.HasValue)
                        frames.Add(BinaryRecordingSerializer.ReadFrame(frame.Value));
                }

                _resultQueue.Add(new FrameBatchResult { Frames = frames }, ct);
            }
            finally {
                _bufferPool.Release(buffer);
            }
        }

        private void ReadAudioChunkToQueue((ulong id, ulong offset, uint size, ChunkType type) entry, CancellationToken ct) {
            var buffer = _bufferPool.Acquire((int)entry.size);
            try {
                ReadIntoBufferLocked(entry.offset, buffer, (int)entry.size);

                byte[] chunkBytes;
                if (buffer.Length == (int)entry.size) {
                    chunkBytes = buffer;
                } else {
                    chunkBytes = new byte[entry.size];
                    Buffer.BlockCopy(buffer, 0, chunkBytes, 0, (int)entry.size);
                }

                var fbBuf = new ByteBuffer(chunkBytes);
                var audioChunk = AudioChunk.GetRootAsAudioChunk(fbBuf);

                _resultQueue.Add(new AudioDataResult {
                    Timestamp = audioChunk.Timestamp,
                    DurationSeconds = audioChunk.DurationSeconds,
                    FileName = audioChunk.FileName,
                    Data = audioChunk.GetDataArray()
                }, ct);
            }
            finally {
                _bufferPool.Release(buffer);
            }
        }

        private MotionData LoadAnnotationChunksInternal(HashSet<ulong> targetIds) {
            var annotationData = new MotionData();

            foreach (var entry in _indexEntries) {
                if (!targetIds.Contains(entry.id)) continue;

                var chunkBytes = ReadChunkBytesLocked(entry.offset, entry.size);
                var buf = new ByteBuffer(chunkBytes);

                switch (entry.type) {
                    case ChunkType.Audio:
                        BinaryRecordingSerializer.ReadAudioChunk(AudioChunk.GetRootAsAudioChunk(buf), annotationData);
                        break;
                    case ChunkType.FrameBatch:
                        BinaryRecordingSerializer.ReadFrameBatch(FrameBatch.GetRootAsFrameBatch(buf), annotationData);
                        break;
                }
            }

            return annotationData;
        }

        #endregion

        #region File I/O Helpers

        private byte[] ReadChunkBytesLocked(ulong offset, uint size) {
            lock (_fileStreamLock) {
                var bytes = new byte[size];
                _fileStream.Seek((long)offset, SeekOrigin.Begin);
                _fileStream.Read(bytes, 0, (int)size);
                return bytes;
            }
        }

        private void ReadIntoBufferLocked(ulong offset, byte[] buffer, int count) {
            lock (_fileStreamLock) {
                _fileStream.Seek((long)offset, SeekOrigin.Begin);
                _fileStream.Read(buffer, 0, count);
            }
        }

        #endregion

        #region Result Types

        private interface IReadResult { }

        private class FrameBatchResult : IReadResult {
            public List<Core.Frame> Frames;
        }

        private class AudioDataResult : IReadResult {
            public float Timestamp;
            public float DurationSeconds;
            public string FileName;
            public byte[] Data;
        }

        private class AnnotationCacheResult : IReadResult {
            public ulong CacheKey;
            public MotionData Data;
        }

        private class CompletionResult : IReadResult { }

        #endregion

        #region Dispose

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;

            _cts.Cancel();
            _windowChangedEvent?.Set(); // Unblock the wait

            try { _resultQueue?.CompleteAdding(); } catch { }

            try {
                _producerTask?.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException) { }

            if (_resultQueue != null) {
                while (_resultQueue.TryTake(out _)) { }
            }

            _fileStream?.Dispose();
            _cts?.Dispose();
            _resultQueue?.Dispose();
            _windowChangedEvent?.Dispose();
        }

        #endregion
    }
}
