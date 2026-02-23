using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Concurrent;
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

        // Streams
        private readonly List<IStream> _activeStreams = new();
        private ChunkMap _primaryChunkMap;
        
        // Primary References (for API access)
        private FrameStream _primaryFrameStream;
        private AudioStream _primaryAudioStream;

        // Annotation References
        private FrameStream _annotationFrameStream;
        private AudioStream _annotationAudioStream;
        private ChunkMap _annotationChunkMap;
        private float _activeAnnotationTimestamp; // offset for annotation streams

        // Saved state for Insertion Swap
        private ChunkMap _savedPrimaryChunkMap;
        private FrameStream _savedPrimaryFrameStream;
        private AudioStream _savedPrimaryAudioStream;

        public int LoadedFrameCount => _loadedFrameCount;
        public ChunkMap PrimaryChunkMap => _primaryChunkMap;
        public IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> IndexEntries => _indexEntries;

        /// <summary>
        /// Opens a .rec file. Reads header, index table, and metadata synchronously.
        /// Builds a ChunkMap (including audio metadata scan), creates a FrameWindow/AudioWindow,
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

            // ---- Create Streams ----
            _primaryFrameStream = new FrameStream(_primaryChunkMap, _bufferPool, _indexEntries, _fileStream, _fileStreamLock);
            _primaryAudioStream = new AudioStream(_primaryChunkMap, _bufferPool, _indexEntries, _fileStream, _fileStreamLock);

            _activeStreams.Add(_primaryFrameStream);
            _activeStreams.Add(_primaryAudioStream);

            // Use ChunkMap's total frame count (actual frames scanned) over metadata's declared count
            motionData.totalFrameCount = _primaryChunkMap.TotalFrameCount;

            // Replace MotionData.frames with window-backed FrameList
            motionData.frames = new FrameList(
                _primaryFrameStream.Window,
                _primaryChunkMap.AllTimestamps,
                _primaryChunkMap.TotalFrameCount,
                _primaryChunkMap.EventIndex);
            
            // ---- Start background thread ----
            _producerTask = Task.Run(() => WindowServiceLoop(_cts.Token));
        }

        #region Synchronous Initialization (Constructor)

        private void ReadHeaderAndIndex() {
            var header = new byte[16];
            _fileStream.Seek(0, SeekOrigin.Begin);
            _fileStream.Read(header, 0, 16);
            var magic = Encoding.ASCII.GetString(header, 0, 4);
            if (magic != FILE_IDENTIFIER) throw new Exception("Invalid file identifier");
            long indexOffset = BitConverter.ToInt64(header, 8);

            var indexSize = (int)(_fileStream.Length - indexOffset);
            var indexBytes = new byte[indexSize];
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
                // Use pooled read helper
                var chunkBytes = ReadBytesWithPool(entry.offset, entry.size);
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
        private static void PopulateAudioMetadata(MotionData motionData, ChunkMap chunkMap, float timestampOffset = 0) {
            foreach (var audioInfo in chunkMap.AudioChunks) {
                var existing = motionData.audioRecordings.Find(a => a.fileName == audioInfo.fileName);
                if (existing != null) {
                    // Update metadata from later chunks (duration may accumulate)
                    if (audioInfo.durationInSeconds > existing.durationInSeconds)
                        existing.durationInSeconds = audioInfo.durationInSeconds;
                } else {
                    motionData.audioRecordings.Add(new Core.AudioRecording {
                        timestamp = audioInfo.timestamp + timestampOffset,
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
            float time = 0;
            if (_primaryChunkMap != null && frameIndex >= 0 && frameIndex < _primaryChunkMap.AllTimestamps.Length) {
                time = _primaryChunkMap.AllTimestamps[frameIndex];
            }

            // Update Primary Streams
            _primaryFrameStream?.UpdatePosition(time, frameIndex);
            _primaryAudioStream?.UpdatePosition(time, frameIndex);
            
            // Update Annotation Streams (with offset)
            if (_annotationFrameStream != null || _annotationAudioStream != null) {
                float annotTime = time - _activeAnnotationTimestamp;
                // For frames, we need index. Map time -> index for annotation
                int annotFrameIndex = 0;
                if (_annotationChunkMap != null) {
                    annotFrameIndex = _annotationChunkMap.FindFrameForTimestamp(annotTime); // O(log n)
                }

                _annotationFrameStream?.UpdatePosition(annotTime, annotFrameIndex);
                _annotationAudioStream?.UpdatePosition(annotTime, annotFrameIndex);
            }
            
            _windowChangedEvent.Set();
        }

        /// <summary>
        /// Re-reads the index table and metadata from disk. 
        /// Updates the ChunkMap and streams to reflect newly appended data.
        /// </summary>
        public void Refresh(MotionData motionData) {
            lock (_fileStreamLock) {
                _indexEntries.Clear();
                _annotationChunkIds.Clear();
                
                motionData.bookmarks.Clear();
                motionData.audioRecordings.Clear();
                motionData.commentaries.Clear();
                motionData.insertions.Clear();
                
                ReadHeaderAndIndex();
                ReadAllMetadata(motionData);
                
                _primaryChunkMap = ChunkMap.Build(_fileStream, _fileStreamLock, _indexEntries, _annotationChunkIds);
                PopulateAudioMetadata(motionData, _primaryChunkMap);
                
                _primaryFrameStream.UpdateChunkMap(_primaryChunkMap);
                _primaryAudioStream.UpdateChunkMap(_primaryChunkMap);
                
                motionData.totalFrameCount = _primaryChunkMap.TotalFrameCount;
                
                if (motionData.frames is FrameList windowedFrames) {
                    windowedFrames.UpdateMetadata(
                        _primaryChunkMap.AllTimestamps,
                        _primaryChunkMap.TotalFrameCount,
                        _primaryChunkMap.EventIndex);
                }
            }
        }

        /// <summary>
        /// Evicts frames and audio outside the current window.
        /// Call once per frame from ReplayManager.Update().
        /// Returns true if the primary window has the target frame loaded.
        /// </summary>
        public bool DrainResults(MotionData motionData) {
            // Eviction is now handled by Main Thread here
            foreach(var stream in _activeStreams) {
                stream.Evict();
            }
            
            // Check if primary is loaded (for stutter prevention)
            return _primaryFrameStream != null && 
                   _primaryFrameStream.Window.IsLoaded(_primaryFrameStream.Window.WindowCenter);
        }

        /// <summary>
        /// Reads annotation data for a commentary or insertion.
        /// Builds a windowed FrameList/AudioWindow for annotation.
        /// NO LONGER eager loads audio.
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

            // ---- Audio Window for Annotation ----
            var annotAudioWindow = new AudioStream(annotChunkMap, _bufferPool, _indexEntries, _fileStream, _fileStreamLock);
            PopulateAudioMetadata(annotationData, annotChunkMap, annotation.timestamp);

            if (annotChunkMap.TotalFrameCount > 0) {
                annotationData.totalFrameCount = annotChunkMap.TotalFrameCount;
                annotationData.lastFrameTimestamp =
                    annotChunkMap.AllTimestamps[annotChunkMap.TotalFrameCount - 1];

                // Create windowed frame storage for annotation
                var annotFrameStream = new FrameStream(annotChunkMap, _bufferPool, _indexEntries, _fileStream, _fileStreamLock);

                annotationData.frames = new FrameList(
                    annotFrameStream.Window,
                    annotChunkMap.AllTimestamps,
                    annotChunkMap.TotalFrameCount,
                    annotChunkMap.EventIndex);

                // Register for background thread servicing
                _activeAnnotationTimestamp = annotation.timestamp;
                _annotationChunkMap = annotChunkMap;
                
                _annotationFrameStream = annotFrameStream;
                _annotationAudioStream = annotAudioWindow;

                lock(_activeStreams) {
                    _activeStreams.Add(_annotationFrameStream);
                    _activeStreams.Add(_annotationAudioStream);
                }
                
                _windowChangedEvent.Set();
            } else {
                 // Even if no frames, we might have pure audio annotation?
            }

            return annotationData;
        }

        /// <summary>
        /// Unloads the active annotation from windowed servicing.
        /// </summary>
        public void UnloadAnnotation() {
            if (_annotationFrameStream != null || _annotationAudioStream != null) {
                lock(_activeStreams) {
                    if (_annotationFrameStream != null) {
                        _activeStreams.Remove(_annotationFrameStream);
                        _annotationFrameStream.Dispose();
                    }
                    if (_annotationAudioStream != null) {
                        _activeStreams.Remove(_annotationAudioStream);
                        _annotationAudioStream.Dispose();
                    }
                }
            }
            _annotationFrameStream = null;
            _annotationAudioStream = null;
            _annotationChunkMap = null;
        }

        /// <summary>
        /// Swaps the primary window to serve an insertion's data.
        /// Returns a windowed MotionData for the insertion.
        /// </summary>
        /// <summary>
        /// Swaps the primary window to serve an insertion's data.
        /// Returns a windowed MotionData for the insertion.
        /// </summary>
        public MotionData SwapPrimaryToAnnotation(Core.Annotation insertion) {
            // Save current primary streams
            _savedPrimaryChunkMap = _primaryChunkMap;
            _savedPrimaryFrameStream = _primaryFrameStream;
            _savedPrimaryAudioStream = _primaryAudioStream;

            // Clear active streams (pauses primary)
            lock(_activeStreams) {
                _activeStreams.Clear();
            }

            var targetIds = new HashSet<ulong>(insertion.chunkIds);

            // Build ChunkMap for insertion
            var insertionChunkMap = ChunkMap.BuildForAnnotation(
                _fileStream, _fileStreamLock, _indexEntries, targetIds);

            var insertionData = new MotionData();
            insertionData.firstFrameTimestamp = insertion.timestamp;
            insertionData.clipLengthInSeconds = insertion.durationInSeconds;
            insertionData.framesPerSecond = 30;

            // Audio Stream
            var insertionAudioStream = new AudioStream(insertionChunkMap, _bufferPool, _indexEntries, _fileStream, _fileStreamLock);
            PopulateAudioMetadata(insertionData, insertionChunkMap, insertion.timestamp);

            // Frame Stream
            var insertionFrameStream = new FrameStream(insertionChunkMap, _bufferPool, _indexEntries, _fileStream, _fileStreamLock);
            
            insertionData.totalFrameCount = insertionChunkMap.TotalFrameCount;
            insertionData.frames = new FrameList(
                insertionFrameStream.Window,
                insertionChunkMap.AllTimestamps,
                insertionChunkMap.TotalFrameCount,
                insertionChunkMap.EventIndex);

            if (insertionChunkMap.TotalFrameCount > 0) {
                insertionData.lastFrameTimestamp =
                    insertionChunkMap.AllTimestamps[insertionChunkMap.TotalFrameCount - 1];
            }

            // Swap primary to insertion
            _primaryChunkMap = insertionChunkMap;
            _primaryFrameStream = insertionFrameStream;
            _primaryAudioStream = insertionAudioStream;
            
            // Activate insertion streams
            lock(_activeStreams) {
                _activeStreams.Add(_primaryFrameStream);
                _activeStreams.Add(_primaryAudioStream);
            }
            
            _windowChangedEvent.Set();

            return insertionData;
        }

        /// <summary>
        /// Restores the primary window after an insertion swap.
        /// </summary>
        public void RestorePrimary() {
            if (_savedPrimaryChunkMap != null) {
                // Dispose insertion streams
                _primaryFrameStream?.Dispose();
                _primaryAudioStream?.Dispose();
                
                // Restore
                _primaryChunkMap = _savedPrimaryChunkMap;
                _primaryFrameStream = _savedPrimaryFrameStream;
                _primaryAudioStream = _savedPrimaryAudioStream;
                
                _savedPrimaryChunkMap = null;
                _savedPrimaryFrameStream = null;
                _savedPrimaryAudioStream = null;
                
                // Reset Active Streams
                lock(_activeStreams) {
                    _activeStreams.Clear();
                    if (_primaryFrameStream != null) _activeStreams.Add(_primaryFrameStream);
                    if (_primaryAudioStream != null) _activeStreams.Add(_primaryAudioStream);
                }
                
                _windowChangedEvent.Set();
            }
        }

        /// <summary>
        /// Returns a list of (ChunkIndex, Size, IsAnnotation) for all audio chunks belonging to the given file.
        /// Used by StreamingAudioDecoder to build a virtual stream.
        /// </summary>
        public List<(int chunkIndex, int size, bool isAnnotation)> GetAudioChunkList(string fileName) {
            var result = new List<(int chunkIndex, int size, bool isAnnotation)>();
            
            // Check primary map
            if (_primaryChunkMap != null && _primaryChunkMap.HasAudioFile(fileName)) {
                var indices = _primaryChunkMap.GetAudioChunkIndicesForFile(fileName);
                foreach (var idx in indices) {
                    var audioInfo = _primaryChunkMap.AudioChunks[idx];
                    result.Add((idx, audioInfo.payloadSize, false));
                }
            }
            // Check annotation map (if active)
            else if (_annotationChunkMap != null && _annotationChunkMap.HasAudioFile(fileName)) {
                var indices = _annotationChunkMap.GetAudioChunkIndicesForFile(fileName);
                foreach (var idx in indices) {
                    var audioInfo = _annotationChunkMap.AudioChunks[idx];
                    result.Add((idx, audioInfo.payloadSize, true));
                }
            }
            
            return result;
        }

        /// <summary>
        /// Reads a specific audio chunk by its global index in the active ChunkMap.
        /// </summary>
        public AudioWindow.AudioBuffer GetAudioChunkData(int chunkIndex, bool isAnnotation) {
            AudioStream stream = isAnnotation ? _annotationAudioStream : _primaryAudioStream;
            if (stream == null || stream.Window == null) return default;
            
            return stream.Window.GetChunkData(chunkIndex);
        }

        public void RequestAudioChunk(int chunkIndex, bool isAnnotation) {
            AudioStream stream = isAnnotation ? _annotationAudioStream : _primaryAudioStream;
            stream?.RequestChunk(chunkIndex);
            _windowChangedEvent.Set();
        }

        public bool IsAudioChunkLoaded(int chunkIndex, bool isAnnotation) {
             AudioStream stream = isAnnotation ? _annotationAudioStream : _primaryAudioStream;
             if (stream == null || stream.Window == null) return false;
             return stream.Window.IsLoaded(chunkIndex);
        }

        /// <summary>
        /// Returns a wait handle that is signaled whenever an audio chunk finishes loading.
        /// Used by StreamingAudioDecoder to efficiently wait for chunks instead of polling.
        /// </summary>
        public ManualResetEventSlim GetAudioChunkLoadedEvent(bool isAnnotation) {
            AudioStream stream = isAnnotation ? _annotationAudioStream : _primaryAudioStream;
            return stream?.Window?.ChunkLoadedEvent;
        }

        /// <summary>
        /// Returns per-chunk timestamp info for the given audio file.
        /// Used by ChunkedAudioStream for chunk-aware seeking.
        /// </summary>
        public List<(float startTime, float duration)> GetAudioChunkTimestamps(string fileName) {
            var result = new List<(float startTime, float duration)>();
            
            ChunkMap map = null;
            if (_primaryChunkMap != null && _primaryChunkMap.HasAudioFile(fileName))
                map = _primaryChunkMap;
            else if (_annotationChunkMap != null && _annotationChunkMap.HasAudioFile(fileName))
                map = _annotationChunkMap;
            
            if (map == null) return result;
            
            var indices = map.GetAudioChunkIndicesForFile(fileName);
            float prevCumulativeDuration = 0f;
            foreach (var idx in indices) {
                var info = map.AudioChunks[idx];
                // info.timestamp is the session start (same for all chunks of the same file).
                // info.durationInSeconds is the cumulative total up to and including this chunk.
                // Convert to per-chunk start time and duration for correct binary search in ChunkedAudioStream.
                float chunkStartTime = info.timestamp + prevCumulativeDuration;
                float chunkDuration = info.durationInSeconds - prevCumulativeDuration;
                result.Add((chunkStartTime, chunkDuration));
                prevCumulativeDuration = info.durationInSeconds;
            }
            return result;
        }



        #endregion

        #region Background Thread

        private void WindowServiceLoop(CancellationToken ct) {
            try {
                while (!ct.IsCancellationRequested) {
                    _windowChangedEvent.Wait(100, ct);
                    _windowChangedEvent.Reset();

                    // Snapshot under lock, service outside lock.
                    // This prevents UnloadAnnotation on the main thread from blocking
                    // while the background thread does file I/O inside Service().
                    IStream[] snapshot;
                    lock(_activeStreams) {
                        snapshot = _activeStreams.ToArray();
                    }
                    for(int i=0; i<snapshot.Length; i++) {
                        snapshot[i].Service(ct);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) {
                Debug.LogError($"[StreamingRecordingReader] Window service error: {e}");
            }
        }



        #endregion

        #region Helpers

        /// <summary>
        /// Reads bytes using the buffer pool to avoid large temporary allocations.
        /// Returns a new byte[] of exact size.
        /// </summary>
        private byte[] ReadBytesWithPool(ulong offset, uint size) {
            var buffer = _bufferPool.Acquire((int)size);
            try {
                ReadIntoBufferLocked(offset, buffer, (int)size);
                
                var result = new byte[size];
                Buffer.BlockCopy(buffer, 0, result, 0, (int)size);
                return result;
            }
            finally {
                _bufferPool.Release(buffer);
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
            _windowChangedEvent?.Set();

            try {
                _producerTask?.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException) { }

            _fileStream?.Dispose();
            _cts?.Dispose();
            _windowChangedEvent?.Dispose();
            
            lock(_activeStreams) {
                foreach(var s in _activeStreams) s.Dispose();
                _activeStreams.Clear();
            }
        }

        #endregion
    }
}
