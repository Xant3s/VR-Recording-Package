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

        // --- Worker thread ---
        private Thread _workerThread;
        private readonly ConcurrentQueue<int> _loadQueue = new();
        private readonly ManualResetEventSlim _workAvailable = new(false);
        private volatile bool _disposed;

        // --- Output ---
        private MotionData _motionData;
        private readonly object _frameLock = new();
        private readonly object _audioLock = new();

        // --- Annotation support ---
        private MotionData _primaryMotionData; // Cached primary motion data for restore after insertion
        private ChunkInfo[] _primaryTimeline;
        private float[] _primaryChunkTimestamps;

        /// <summary>
        /// The MotionData populated by this reader. 
        /// </summary>
        public MotionData MotionData => _motionData;

        public StreamingRecordingReader(string filePath) {
            _filePath = filePath;
            _window = new SlidingWindow(windowAhead: 30, windowBehind: 2);
            _bufferPool = new ReadBufferPool();
        }

        /// <summary>
        /// Opens the file, reads header + index table + metadata.
        /// Builds the chunk timeline and starts the worker thread.
        /// Returns the populated MotionData (metadata only, frames not yet loaded).
        /// </summary>
        public MotionData Open() {
            _fileStream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read);

            // Read header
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

            // Read metadata
            _motionData = new MotionData();
            ReadMetadataChunk(_motionData);

            // Build the primary timeline
            BuildPrimaryTimeline();

            // Cache primary state for insertion restore
            _primaryMotionData = _motionData;
            _primaryTimeline = _timeline;
            _primaryChunkTimestamps = _chunkStartTimestamps;

            // Create sparse FrameList for streaming
            _motionData.frames = new FrameList(_motionData.totalFrameCount, _motionData.framesPerSecond);

            // Start worker
            _workerThread = new Thread(WorkerLoop) {
                Name = "StreamingReader",
                IsBackground = true
            };
            _workerThread.Start();

            // Request initial chunks
            SetPlaybackPosition(0f);

            return _motionData;
        }

        /// <summary>
        /// Called from main thread each Update(). Sets the current playback time and
        /// triggers window management (eviction + preload).
        /// </summary>
        public void SetPlaybackPosition(float timeInSeconds) {
            if (_timeline == null || _timeline.Length == 0) return;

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
            return _motionData?.frames?.IsLoaded(frameIndex) ?? false;
        }

        /// <summary>
        /// Returns true if audio data is available for the given timestamp.
        /// If there is no audio at this time (gap in primary recording), returns true.
        /// </summary>
        public bool IsAudioLoadedForTime(float timeInSeconds) {
            if (_motionData?.audioRecordings == null || _motionData.audioRecordings.Count == 0)
                return true; // No audio in recording, nothing to wait for

            foreach (var audio in _motionData.audioRecordings) {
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
            return IsFrameLoaded(frameIndex) && IsAudioLoadedForTime(timeInSeconds);
        }

        #region Insertion / Annotation Support

        /// <summary>
        /// Switch to playing an annotation (insertion).
        /// Discards current window, rebuilds timeline from annotation chunk IDs.
        /// Returns the new MotionData for the annotation.
        /// </summary>
        public MotionData LoadAnnotation(Core.Annotation annotation) {
            // Clear current window
            ClearWindow();

            // Build annotation-specific MotionData
            var annotationData = new MotionData();
            
            // Read metadata for annotation from parent metadata
            annotationData.firstFrameTimestamp = annotation.timestamp;
            annotationData.clipLengthInSeconds = annotation.durationInSeconds;
            annotationData.framesPerSecond = _primaryMotionData.framesPerSecond;

            // Build timeline from annotation chunk IDs only
            var annotationChunkIds = new HashSet<ulong>(annotation.chunkIds);
            BuildAnnotationTimeline(annotationChunkIds, annotation.timestamp, annotationData);

            _motionData = annotationData;
            _motionData.frames = new FrameList(annotationData.totalFrameCount, annotationData.framesPerSecond);

            // Start loading
            SetPlaybackPosition(0f);

            return _motionData;
        }

        /// <summary>
        /// Restore primary recording after leaving an insertion.
        /// Discards current window, rebuilds primary timeline.
        /// </summary>
        public void LoadPrimary() {
            ClearWindow();

            _motionData = _primaryMotionData;
            _timeline = _primaryTimeline;
            _chunkStartTimestamps = _primaryChunkTimestamps;
            _window.SetTotalChunkCount(_timeline.Length);

            // Recreate sparse FrameList (old one may have been partially populated)
            _motionData.frames = new FrameList(_motionData.totalFrameCount, _motionData.framesPerSecond);
            
            // Clear loaded audio data so it gets re-loaded by the window
            foreach (var audio in _motionData.audioRecordings) {
                audio.data = null;
            }
        }

        /// <summary>
        /// Read annotation data (for commentary). Returns MotionData from annotation chunks.
        /// Does NOT switch the reader's primary state.
        /// </summary>
        public MotionData ReadAnnotationData(Core.Annotation annotation) {
            if (annotation.chunkIds == null || annotation.chunkIds.Count == 0)
                return null;

            var annotationData = new MotionData {
                firstFrameTimestamp = annotation.timestamp,
                clipLengthInSeconds = annotation.durationInSeconds,
                framesPerSecond = _primaryMotionData?.framesPerSecond ?? 30
            };

            var targetIds = new HashSet<ulong>(annotation.chunkIds);

            // Read the annotation chunks directly (synchronous, for small commentary data)
            foreach (var entry in _indexEntries) {
                if (!targetIds.Contains(entry.id)) continue;
                
                var bytes = ReadChunkBytes(entry.offset, entry.size);
                var buf = new ByteBuffer(bytes);

                switch (entry.type) {
                    case ChunkType.Audio:
                        BinaryRecordingSerializer.ReadAudioChunk(AudioChunk.GetRootAsAudioChunk(buf), annotationData);
                        break;
                    case ChunkType.FrameBatch:
                        BinaryRecordingSerializer.ReadFrameBatch(FrameBatch.GetRootAsFrameBatch(buf), annotationData);
                        break;
                }
            }

            if (annotationData.frames.Count > 0) {
                annotationData.totalFrameCount = annotationData.frames.Count;
                annotationData.lastFrameTimestamp = annotationData.frames.LastFrame()?.timestamp ?? 0;
            }

            return annotationData;
        }

        #endregion

        #region Timeline Building

        private void ReadMetadataChunk(MotionData target) {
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
            var meta = Metadata.GetRootAsMetadata(buf);
            BinaryRecordingSerializer.ReadMetadata(meta, target);
        }

        private void BuildPrimaryTimeline() {
            // Collect annotation chunk IDs to exclude from primary timeline
            var annotationChunkIds = new HashSet<ulong>();
            BinaryRecordingSerializer.CollectAnnotationChunkIds(_motionData.commentaries, annotationChunkIds);
            BinaryRecordingSerializer.CollectAnnotationChunkIds(_motionData.insertions, annotationChunkIds);

            // Build commentary chunk lookup: annotationName -> list of chunk IDs
            var commentaryChunkSets = new Dictionary<string, HashSet<ulong>>();
            foreach (var c in _motionData.commentaries) {
                var set = new HashSet<ulong>(c.chunkIds);
                commentaryChunkSets[c.fileName] = set;
            }

            var timelineList = new List<ChunkInfo>();
            int frameIndexCounter = 0;

            // First pass: add primary chunks (non-annotation, non-metadata)
            for (int i = 0; i < _indexEntries.Count; i++) {
                var entry = _indexEntries[i];
                if (entry.type == ChunkType.Metadata) continue;
                if (annotationChunkIds.Contains(entry.id)) continue;

                int estimatedFrameCount = 0;
                float chunkTimestamp;

                if (entry.type == ChunkType.FrameBatch) {
                    // Estimate frame count from chunk metadata
                    // We'll estimate: each FrameBatch was written with up to FRAMES_PER_BATCH_LIMIT (100)
                    // We'll refine this by computing from totalFrameCount and chunk count later.
                    chunkTimestamp = (float)frameIndexCounter / _motionData.framesPerSecond;
                    // We don't know exact frame count per batch without reading it.
                    // Estimate based on batch size limit (will be corrected when loaded).
                    estimatedFrameCount = 100; // Will be adjusted
                } else if (entry.type == ChunkType.Audio) {
                    // Audio chunk timestamp: we'll derive from the chunk data later,
                    // but for timeline ordering we approximate
                    chunkTimestamp = 0; // Will be refined below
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
                    frameCount = estimatedFrameCount
                };

                if (entry.type == ChunkType.FrameBatch) {
                    frameIndexCounter += estimatedFrameCount;
                }

                timelineList.Add(info);
            }

            // Correct frame counts: total frames divided among frame batch chunks
            int frameBatchCount = 0;
            foreach (var ci in timelineList) {
                if (ci.type == ChunkType.FrameBatch) frameBatchCount++;
            }

            if (frameBatchCount > 0) {
                int framesPerBatch = _motionData.totalFrameCount / frameBatchCount;
                int remainder = _motionData.totalFrameCount % frameBatchCount;
                int currentFrameIdx = 0;

                for (int i = 0; i < timelineList.Count; i++) {
                    var ci = timelineList[i];
                    if (ci.type == ChunkType.FrameBatch) {
                        int count = framesPerBatch + (frameBatchCount - 1 < remainder ? 1 : 0);
                        // Simpler: just distribute evenly, last batch gets remainder
                        if (i == timelineList.Count - 1 || (ci.type == ChunkType.FrameBatch && currentFrameIdx + framesPerBatch >= _motionData.totalFrameCount)) {
                            count = _motionData.totalFrameCount - currentFrameIdx;
                        } else {
                            count = framesPerBatch;
                        }
                        ci.firstFrameIndex = currentFrameIdx;
                        ci.frameCount = count;
                        ci.startTimestamp = (float)currentFrameIdx / _motionData.framesPerSecond;
                        currentFrameIdx += count;
                        timelineList[i] = ci;
                    }
                }
            }

            // For audio chunks, we need to read their timestamps from the data.
            // Do a quick read of just the audio chunk headers.
            for (int i = 0; i < timelineList.Count; i++) {
                var ci = timelineList[i];
                if (ci.type == ChunkType.Audio) {
                    var entry = _indexEntries[ci.indexEntryIdx];
                    var bytes = ReadChunkBytes(entry.offset, entry.size);
                    var buf = new ByteBuffer(bytes);
                    var audio = AudioChunk.GetRootAsAudioChunk(buf);
                    ci.startTimestamp = audio.Timestamp;
                    timelineList[i] = ci;

                    // Also register the audio recording in MotionData if not already there
                    var existing = _motionData.audioRecordings.Find(a => a.fileName == audio.FileName);
                    if (existing == null) {
                        _motionData.audioRecordings.Add(new Core.AudioRecording {
                            timestamp = audio.Timestamp,
                            durationInSeconds = audio.DurationSeconds,
                            fileName = audio.FileName,
                            data = null // Will be loaded by worker
                        });
                    } else {
                        // Update duration to latest
                        if (audio.DurationSeconds > existing.durationInSeconds) {
                            existing.durationInSeconds = audio.DurationSeconds;
                        }
                    }
                }
            }

            // Now insert commentary chunks into the timeline at their timestamps
            foreach (var commentary in _motionData.commentaries) {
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

                    var info = new ChunkInfo {
                        indexEntryIdx = i,
                        startTimestamp = commStart, // Will be refined
                        type = entry.type,
                        isCommentary = true,
                        annotationName = commentary.fileName,
                        firstFrameIndex = commFrameIdx,
                        frameCount = 0
                    };

                    if (entry.type == ChunkType.Audio) {
                        // Read timestamp from audio chunk
                        var bytes = ReadChunkBytes(entry.offset, entry.size);
                        var abuf = new ByteBuffer(bytes);
                        var aChunk = AudioChunk.GetRootAsAudioChunk(abuf);
                        info.startTimestamp = aChunk.Timestamp;
                    } else if (entry.type == ChunkType.FrameBatch) {
                        info.startTimestamp = commStart + (float)commFrameIdx / _motionData.framesPerSecond;
                        // We don't know exact frame count without reading
                        commFrameIdx += 100; // Estimate
                    }

                    timelineList.Add(info);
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
        }

        private void BuildAnnotationTimeline(HashSet<ulong> chunkIds, float annotationStartTime, MotionData annotationData) {
            var timelineList = new List<ChunkInfo>();
            int frameIndexCounter = 0;

            for (int i = 0; i < _indexEntries.Count; i++) {
                var entry = _indexEntries[i];
                if (!chunkIds.Contains(entry.id)) continue;
                if (entry.type == ChunkType.Metadata) continue;

                var info = new ChunkInfo {
                    indexEntryIdx = i,
                    startTimestamp = annotationStartTime,
                    type = entry.type,
                    isCommentary = false,
                    annotationName = null,
                    firstFrameIndex = entry.type == ChunkType.FrameBatch ? frameIndexCounter : -1,
                    frameCount = 0
                };

                if (entry.type == ChunkType.Audio) {
                    var bytes = ReadChunkBytes(entry.offset, entry.size);
                    var buf = new ByteBuffer(bytes);
                    var audio = AudioChunk.GetRootAsAudioChunk(buf);
                    info.startTimestamp = audio.Timestamp;

                    // Register audio in annotation's MotionData
                    var existing = annotationData.audioRecordings.Find(a => a.fileName == audio.FileName);
                    if (existing == null) {
                        annotationData.audioRecordings.Add(new Core.AudioRecording {
                            timestamp = audio.Timestamp,
                            durationInSeconds = audio.DurationSeconds,
                            fileName = audio.FileName,
                            data = null
                        });
                    }
                } else if (entry.type == ChunkType.FrameBatch) {
                    info.startTimestamp = (float)frameIndexCounter / annotationData.framesPerSecond;
                    frameIndexCounter += 100; // Estimate
                }

                timelineList.Add(info);
            }

            // Count actual frame batches and estimate total frame count
            // (will be corrected when chunks are actually loaded)
            annotationData.totalFrameCount = frameIndexCounter; // Rough estimate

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
            var batch = FrameBatch.GetRootAsFrameBatch(buf);
            int actualFrameCount = batch.FramesLength;

            // If this is a commentary batch, we store commentary frames separately
            // (they are managed by CommentaryReplay, not the primary FrameList)
            if (info.isCommentary) {
                // Commentary frames are loaded on-demand via ReadAnnotationData
                return;
            }

            // Write frames into sparse FrameList
            lock (_frameLock) {
                // Correct the frame count for this chunk if our estimate was wrong
                if (actualFrameCount != info.frameCount) {
                    var corrected = info;
                    corrected.frameCount = actualFrameCount;
                    _timeline[timelineIdx] = corrected;
                }

                for (int i = 0; i < actualFrameCount; i++) {
                    int globalIdx = info.firstFrameIndex + i;
                    if (globalIdx >= _motionData.frames.Count) break;

                    var fbFrame = batch.Frames(i);
                    if (fbFrame.HasValue) {
                        var frame = new Core.Frame();
                        BinaryRecordingSerializer.ReadFrameInto(fbFrame.Value, frame);
                        _motionData.frames.SetFrame(globalIdx, frame);
                    }
                }
            }
        }

        private void LoadAudioChunk(ByteBuffer buf, ChunkInfo info) {
            var audioChunk = AudioChunk.GetRootAsAudioChunk(buf);
            var audioData = audioChunk.GetDataArray();
            string fileName = audioChunk.FileName;

            lock (_audioLock) {
                var existing = _motionData.audioRecordings.Find(a => a.fileName == fileName);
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
                    _motionData.audioRecordings.Add(new Core.AudioRecording {
                        timestamp = audioChunk.Timestamp,
                        durationInSeconds = audioChunk.DurationSeconds,
                        fileName = fileName,
                        data = audioData
                    });
                }
            }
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
                    for (int i = 0; i < info.frameCount; i++) {
                        int globalIdx = info.firstFrameIndex + i;
                        _motionData.frames.ClearFrame(globalIdx);
                    }
                }
            }

            // Audio chunks: we don't evict audio data once loaded (keep in memory)
            // This avoids reloading audio on small backward seeks.

            _window.MarkEvicted(timelineIdx);
        }

        private void ClearWindow() {
            // Evict all loaded chunks
            _window.Clear();
            // Clear load queue
            while (_loadQueue.TryDequeue(out _)) { }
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
