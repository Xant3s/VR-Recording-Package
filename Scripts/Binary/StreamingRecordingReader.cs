using System;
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
    /// Streaming binary recording reader — always uses a sliding window.
    /// Metadata is loaded synchronously during construction.
    /// Audio metadata is scanned during init; byte data is loaded lazily on first access.
    /// Frames are loaded by a single background thread that services both primary and annotation windows.
    /// </summary>
    public class StreamingRecordingReader : IDisposable {
        private const string FILE_IDENTIFIER = "VRRC";
        private const int POOL_SIZE = 8;
        private const int TARGET_BUFFER_SIZE = 128 * 1024;
        private const int WINDOW_AHEAD = 1800; // 60s at 30fps

        // IO
        private readonly FileStream _fileStream;
        private readonly object _fileStreamLock = new object();

        // Index
        private readonly List<(ulong id, ulong offset, uint size, ChunkType type)> _indexEntries;
        private readonly HashSet<ulong> _annotationChunkIds;

        // Buffer pool + background thread
        private readonly ReadBufferPool _bufferPool;
        private readonly Task _producerTask;
        private readonly CancellationTokenSource _cts;
        private readonly ManualResetEventSlim _windowChangedEvent;

        // State
        private bool _disposed;
        private int _loadedFrameCount;

        // Primary window
        private ChunkMap _primaryChunkMap;
        private FrameWindow _primaryWindow;
        private volatile int _targetCenter;

        // Annotation window (set by ReadAnnotationData for active commentary)
        private volatile FrameWindow _annotationWindow;
        private volatile ChunkMap _annotationChunkMap;
        private volatile float _activeAnnotationTimestamp;

        // Insertion swap (saved state)
        private ChunkMap _savedPrimaryChunkMap;
        private FrameWindow _savedPrimaryWindow;

        public int LoadedFrameCount => _loadedFrameCount;
        public ChunkMap PrimaryChunkMap => _primaryChunkMap;
        public IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> IndexEntries => _indexEntries;

        /// <summary>
        /// Opens a .binrec file. Reads header, index table, and metadata synchronously.
        /// Builds a ChunkMap (including audio metadata scan), creates a FrameWindow,
        /// populates audioRecordings with metadata (data=null for lazy loading),
        /// and starts the background window service thread.
        /// </summary>
        public StreamingRecordingReader(string filePath, out MotionData motionData) {
            _fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            _indexEntries = new List<(ulong id, ulong offset, uint size, ChunkType type)>();
            _annotationChunkIds = new HashSet<ulong>();
            _cts = new CancellationTokenSource();
            _bufferPool = new ReadBufferPool(POOL_SIZE, TARGET_BUFFER_SIZE);
            _windowChangedEvent = new ManualResetEventSlim(false);

            motionData = new MotionData();

            // ---- SYNCHRONOUS: Header + Index + Metadata ----
            ReadHeaderAndIndex();
            ReadAllMetadata(motionData);

            // ---- Build ChunkMap (scans FrameBatch + Audio headers) ----
            _primaryChunkMap = ChunkMap.Build(_fileStream, _fileStreamLock, _indexEntries, _annotationChunkIds);

            // ---- Populate audioRecordings with metadata (data = null, loaded lazily) ----
            PopulateAudioMetadata(motionData, _primaryChunkMap);

            // ---- Create windowed frame storage ----
            _primaryWindow = new FrameWindow(WINDOW_AHEAD);
            _primaryWindow.SetTotalFrameCount(_primaryChunkMap.TotalFrameCount);

            // Use ChunkMap's total frame count (actual frames scanned) over metadata's declared count
            motionData.totalFrameCount = _primaryChunkMap.TotalFrameCount;

            // Replace MotionData.frames with window-backed FrameList
            motionData.frames = new FrameList(
                _primaryWindow,
                _primaryChunkMap.AllTimestamps,
                _primaryChunkMap.TotalFrameCount,
                _primaryChunkMap.EventIndex);

            Debug.Log($"[StreamingRecordingReader] Windowed mode: {_primaryChunkMap.TotalFrameCount} frames, " +
                      $"{_primaryChunkMap.Chunks.Length} frame chunks, {_primaryChunkMap.AudioChunks.Length} audio chunks, " +
                      $"window ahead={WINDOW_AHEAD}");

            // ---- Start background thread ----
            _producerTask = Task.Run(() => WindowServiceLoop(_cts.Token));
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
        }

        /// <summary>
        /// Populates motionData.audioRecordings from ChunkMap's audio metadata.
        /// Sets data = null — byte data is loaded lazily by AudioReplay.EnsureAudioDataLoaded.
        /// </summary>
        private static void PopulateAudioMetadata(MotionData motionData, ChunkMap chunkMap) {
            foreach (var audioInfo in chunkMap.AudioChunks) {
                var existing = motionData.audioRecordings.Find(a => a.fileName == audioInfo.fileName);
                if (existing != null) {
                    // Update metadata from later chunks (duration may accumulate)
                    if (audioInfo.durationInSeconds > existing.durationInSeconds)
                        existing.durationInSeconds = audioInfo.durationInSeconds;
                } else {
                    motionData.audioRecordings.Add(new Core.AudioRecording {
                        timestamp = audioInfo.timestamp,
                        durationInSeconds = audioInfo.durationInSeconds,
                        fileName = audioInfo.fileName,
                        data = null // Lazy — loaded on first access
                    });
                }
            }
        }

        #endregion

        #region Public API

        /// <summary>
        /// Updates the playback position for window management.
        /// Call from main thread each Update().
        /// </summary>
        public void SetPlaybackPosition(int frameIndex) {
            _targetCenter = frameIndex;
            _primaryWindow?.UpdateWindow(frameIndex);
            _windowChangedEvent.Set();
        }

        /// <summary>
        /// Evicts frames outside the current window for both primary and annotation.
        /// Call once per frame from ReplayManager.Update().
        /// Returns true if the primary window has the target frame loaded.
        /// </summary>
        public bool DrainResults(MotionData motionData) {
            _primaryWindow?.Evict(_primaryChunkMap);
            _annotationWindow?.Evict(_annotationChunkMap);
            return _primaryWindow != null && _primaryWindow.IsLoaded(_targetCenter);
        }

        /// <summary>
        /// Reads annotation data for a commentary or insertion.
        /// Builds a windowed FrameList for annotation frames.
        /// Loads annotation audio eagerly (annotations are typically short).
        /// Registers annotation window for background thread servicing.
        /// </summary>
        public MotionData ReadAnnotationData(Core.Annotation annotation) {
            if (annotation.chunkIds == null || annotation.chunkIds.Count == 0) return new MotionData();

            var targetIds = new HashSet<ulong>(annotation.chunkIds);

            // Build ChunkMap for annotation
            var annotChunkMap = ChunkMap.BuildForAnnotation(
                _fileStream, _fileStreamLock, _indexEntries, targetIds);

            var annotationData = new MotionData();
            annotationData.firstFrameTimestamp = annotation.timestamp;
            annotationData.clipLengthInSeconds = annotation.durationInSeconds;
            annotationData.framesPerSecond = 30;

            // Load annotation audio eagerly (annotations are typically short)
            LoadAudioChunksInto(annotationData, targetIds);

            if (annotChunkMap.TotalFrameCount > 0) {
                annotationData.totalFrameCount = annotChunkMap.TotalFrameCount;
                annotationData.lastFrameTimestamp =
                    annotChunkMap.AllTimestamps[annotChunkMap.TotalFrameCount - 1];

                // Create windowed frame storage for annotation
                var annotWindow = new FrameWindow(WINDOW_AHEAD);
                annotWindow.SetTotalFrameCount(annotChunkMap.TotalFrameCount);

                annotationData.frames = new FrameList(
                    annotWindow,
                    annotChunkMap.AllTimestamps,
                    annotChunkMap.TotalFrameCount,
                    annotChunkMap.EventIndex);

                // Register for background thread servicing
                _activeAnnotationTimestamp = annotation.timestamp;
                _annotationChunkMap = annotChunkMap;
                _annotationWindow = annotWindow;
                _windowChangedEvent.Set();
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

            var targetIds = new HashSet<ulong>(insertion.chunkIds);

            // Build ChunkMap for insertion
            var insertionChunkMap = ChunkMap.BuildForAnnotation(
                _fileStream, _fileStreamLock, _indexEntries, targetIds);

            var insertionData = new MotionData();
            insertionData.firstFrameTimestamp = insertion.timestamp;
            insertionData.clipLengthInSeconds = insertion.durationInSeconds;
            insertionData.framesPerSecond = 30;

            // Load insertion audio eagerly (insertions are typically short)
            LoadAudioChunksInto(insertionData, targetIds);

            // Create windowed frame storage for insertion
            var insertionWindow = new FrameWindow(WINDOW_AHEAD);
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
        /// Synchronous — called lazily from AudioReplay.EnsureAudioDataLoaded.
        /// Uses ChunkMap's audio index to find matching chunks.
        /// </summary>
        public byte[] ReadAudioData(string fileName) {
            var indices = _primaryChunkMap.GetAudioChunkIndicesForFile(fileName);
            if (indices.Count == 0) return null;

            var segments = new List<byte[]>(indices.Count);
            foreach (var idx in indices) {
                var audioInfo = _primaryChunkMap.AudioChunks[idx];
                var entry = _indexEntries[audioInfo.indexEntryIdx];

                var chunkBytes = ReadChunkBytesLocked(entry.offset, entry.size);
                var buf = new ByteBuffer(chunkBytes);
                var audioChunk = AudioChunk.GetRootAsAudioChunk(buf);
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

        #region Background Thread

        /// <summary>
        /// Single background thread that services both primary and annotation windows.
        /// Waits on _windowChangedEvent, then loads needed chunks forward from center.
        /// </summary>
        private void WindowServiceLoop(CancellationToken ct) {
            try {
                while (!ct.IsCancellationRequested) {
                    _windowChangedEvent.Wait(100, ct);
                    _windowChangedEvent.Reset();

                    // Service primary window
                    ServiceWindow(_primaryWindow, _primaryChunkMap, _targetCenter, ct);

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
                Debug.LogError($"[StreamingRecordingReader] Window service error: {e}");
            }
        }

        /// <summary>
        /// Forward-only chunk loading: loads from center chunk forward to the end of the window.
        /// No backward expansion. Center chunk first, then center+1, center+2, etc.
        /// Preempts if _targetCenter jumps significantly (>300 frames).
        /// </summary>
        private void ServiceWindow(FrameWindow window, ChunkMap chunkMap, int centerFrame, CancellationToken ct) {
            if (window == null || chunkMap == null || chunkMap.Chunks.Length == 0) return;

            int winEnd = Math.Min(chunkMap.TotalFrameCount, centerFrame + WINDOW_AHEAD);

            // Get chunk range: from center forward only
            int centerChunk = chunkMap.GetChunkIndexForFrame(
                Math.Min(centerFrame, chunkMap.TotalFrameCount - 1));
            if (centerChunk < 0) centerChunk = 0;

            var (_, lastChunk) = chunkMap.GetChunksForRange(centerFrame, winEnd);

            // Load center chunk first if not loaded
            if (!window.IsChunkLoaded(centerChunk)) {
                LoadChunkIntoWindow(window, chunkMap, centerChunk, ct);
            }

            // Load forward from center
            for (int c = centerChunk + 1; c <= lastChunk; c++) {
                if (ct.IsCancellationRequested) return;

                // Check for preemption (target changed significantly)
                if (window == _primaryWindow && Math.Abs(_targetCenter - centerFrame) > 300) return;

                if (!window.IsChunkLoaded(c))
                    LoadChunkIntoWindow(window, chunkMap, c, ct);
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

        #region Helpers

        /// <summary>
        /// Loads all audio chunks matching targetIds into motionData.audioRecordings.
        /// Used for annotation/insertion audio which is loaded eagerly (typically small).
        /// </summary>
        private void LoadAudioChunksInto(MotionData motionData, HashSet<ulong> targetIds) {
            foreach (var entry in _indexEntries) {
                if (!targetIds.Contains(entry.id)) continue;
                if (entry.type != ChunkType.Audio) continue;
                var chunkBytes = ReadChunkBytesLocked(entry.offset, entry.size);
                var buf = new ByteBuffer(chunkBytes);
                BinaryRecordingSerializer.ReadAudioChunk(AudioChunk.GetRootAsAudioChunk(buf), motionData);
            }
        }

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

        #region Dispose

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;

            _cts.Cancel();
            _windowChangedEvent?.Set(); // Unblock the wait

            try {
                _producerTask?.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException) { }

            _fileStream?.Dispose();
            _cts?.Dispose();
            _windowChangedEvent?.Dispose();
        }

        #endregion
    }
}
