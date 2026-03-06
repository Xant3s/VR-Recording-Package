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
    /// Streaming binary recording reader. Loads chunks requested by the PlaybackTimeline
    /// on a worker thread. Zero dynamic allocation during steady-state streaming.
    /// </summary>
    public class StreamingRecordingReader : IDisposable {
        // --- File state ---
        private FileStream _fileStream;
        private readonly string _filePath;
        private List<(ulong id, ulong offset, uint size, ChunkType type)> _indexEntries;

        // --- Timeline ---
        public PlaybackTimeline Timeline { get; private set; }
        private PlaybackTimeline _primaryTimeline;
        private volatile bool _timelineReady;

        // --- Sliding window handling ---
        private readonly ReadBufferPool _bufferPool;
        private readonly List<PlaybackChunkInfo> _toLoad = new();
        private readonly List<PlaybackChunkInfo> _toEvict = new();
        
        // --- Worker thread ---
        private Thread _workerThread;
        private readonly ConcurrentQueue<PlaybackChunkInfo> _loadQueue = new();
        private readonly ManualResetEventSlim _workAvailable = new(false);
        private volatile bool _disposed;

        // --- Output State ---
        private Core.Metadata metadata;
        private Core.Metadata primaryMetadata;
        
        public Action<PlaybackChunkInfo, AudioChunkData> OnAudioChunkLoaded;

        private readonly object _stateLock = new();
        
        // --- Pools & Caches ---
        private readonly FrameBatchPool _batchPool;
        private readonly Dictionary<int, ReplayFrameBatch> _loadedBatches = new();
        
        public struct AudioChunkData {
            public byte[] Buffer;
            public int Length;
        }
        private readonly AudioRawBufferPool _audioPool;
        private readonly Dictionary<int, AudioChunkData> _loadedAudio = new();
        private readonly HashSet<int> _loadingOrLoadedChunks = new();
        
        // Cached headers for Ogg stream seeks
        public Dictionary<string, AudioChunkData> AudioHeaders { get; private set; } = new();

        public Core.Metadata Metadata => metadata;
        public List<(int frameIndex, List<Core.Event> events)> EventIndex { get; private set; }

        public StreamingRecordingReader(string filePath, int batchPoolSize = 40, int framesPerBatch = 150) {
            _filePath = filePath;
            _bufferPool = new ReadBufferPool();
            _batchPool = new FrameBatchPool(batchPoolSize, framesPerBatch);
            _audioPool = new AudioRawBufferPool(40, 1024 * 128); // 40 max buffers, ~128KB each
            Timeline = new PlaybackTimeline();
        }

        public Core.Metadata Open() {
            _fileStream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            ReadHeaderAndIndex();
            metadata = new Core.Metadata();
            ReadMetadataChunk(metadata);

            _workerThread = new Thread(WorkerLoop) {
                Name = "StreamingReader",
                IsBackground = true,
                Priority = System.Threading.ThreadPriority.AboveNormal
            };
            _workerThread.Start();

            System.Threading.Tasks.Task.Run(InitializeTimeline);
            return metadata;
        }

        private void InitializeTimeline() {
            BuildPrimaryTimeline();
            primaryMetadata = metadata;
            _primaryTimeline = Timeline;
            ClearWindow();
            _timelineReady = true;
            SetPlaybackPosition(0f);
        }

        public void RefreshMetadata() {
            _timelineReady = false;
            ReadHeaderAndIndex();
            ReadMetadataChunk(metadata);
            System.Threading.Tasks.Task.Run(InitializeTimeline);
        }

        // Sets position, calculates chunks to load/evict, and queues loading
        public void SetPlaybackPosition(float timeInSeconds) {
            if (!_timelineReady) return;

            lock (_stateLock) {
                Timeline.Update(timeInSeconds, _toLoad, _toEvict);

                foreach (var chunk in _toEvict) {
                    EvictChunk(chunk.TimelineIndex);
                }

                bool addedWork = false;
                foreach (var chunk in _toLoad) {
                    if (!_loadingOrLoadedChunks.Contains(chunk.TimelineIndex)) {
                        Debug.Log($"[StreamingReader] Queueing chunk {chunk.TimelineIndex} for load.");
                        _loadingOrLoadedChunks.Add(chunk.TimelineIndex);
                        _loadQueue.Enqueue(chunk);
                        addedWork = true;
                    }
                }

                if (addedWork) {
                    _workAvailable.Set();
                }
            }
        }

        public ReplayFrameBatch GetBatchForFrame(int globalFrameIndex, string annotationName, out int localIndex) {
            lock (_stateLock) {
                foreach (var kvp in _loadedBatches) {
                    var info = Timeline.Chunks[kvp.Key];
                    // Match primary (null/empty annotation) or specific commentary
                    if ((string.IsNullOrEmpty(annotationName) && !info.IsCommentary) ||
                        (info.IsCommentary && info.AnnotationName == annotationName)) {
                        
                        var batch = kvp.Value;
                        int idx = globalFrameIndex - batch.GlobalStartFrameIndex;
                        if (idx >= 0 && idx < batch.FrameCount) {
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
            var batch = GetBatchForFrame(globalFrameIndex, annotationName, out int localIndex);
            if (batch != null) return batch.Frames[localIndex];
            return null;
        }

        public bool TryGetAudioChunk(int timelineIndex, out AudioChunkData data) {
            lock (_stateLock) {
                return _loadedAudio.TryGetValue(timelineIndex, out data);
            }
        }

        public bool IsReadyForPlayback(int frameIndex, float timeInSeconds) {
            if (metadata != null && frameIndex >= metadata.totalFrameCount) return true;
            
            bool frameLoaded = GetFrame(frameIndex) != null;
            if (!frameLoaded) return false;

            // Audio is ready if the window has no pending primary audio chunks around this time
            lock (_stateLock) {
                int currentIdx = Timeline.FindChunkForTime(timeInSeconds);
                for (int i = Math.Max(0, currentIdx - 2); i <= Math.Min(Timeline.Count - 1, currentIdx + 2); i++) {
                    var info = Timeline.Chunks[i];
                    // Check all audio chunks in the current timeline, regardless of IsCommentary flag
                    if (info.Type == ChunkType.Audio && !_loadedAudio.ContainsKey(i)) {
                        if (timeInSeconds >= info.StartTimestamp) {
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
            BuildAnnotationTimeline(newTimeline, chunkIds, annotation.timestamp, annotationData, annotation.fileName);

            metadata = annotationData;
            Timeline = newTimeline;
            SetPlaybackPosition(0f);
            return metadata;
        }

        public void LoadPrimary() {
            ClearWindow();
            ClearPlaybackCaches();
            metadata = primaryMetadata;
            Timeline = _primaryTimeline;
        }

        private void ClearPlaybackCaches() {
            lock (_stateLock) {
                _loadedAudio.Clear();
                _loadingOrLoadedChunks.Clear();
                _loadedBatches.Clear();
                // We keep AudioHeaders as they are shared across timelines
            }
        }

        // --- Worker Thread ---
        private void WorkerLoop() {
            while (!_disposed) {
                _workAvailable.Wait();
                _workAvailable.Reset();

                while (_loadQueue.TryDequeue(out PlaybackChunkInfo chunk)) {
                    if (_disposed) return;

                    try {
                        LoadChunk(chunk);
                    } catch (Exception e) {
                        Debug.LogError($"[StreamingReader] Error loading chunk {chunk.TimelineIndex}: {e}");
                    }
                }
            }
        }

        private void LoadChunk(PlaybackChunkInfo info) {
            var entry = _indexEntries[info.GlobalIndexEntryIdx];
            var buffer = _bufferPool.Acquire((int)entry.size);
            
            lock (_fileStream) {
                _fileStream.Seek((long)entry.offset, SeekOrigin.Begin);
                _fileStream.Read(buffer, 0, (int)entry.size);
            }

            var buf = new ByteBuffer(buffer, 0);

            switch (entry.type) {
                case ChunkType.FrameBatch:
                    LoadFrameBatch(buf, info);
                    break;
                case ChunkType.Audio:
                    Debug.Log($"[StreamingReader] Worker loading Audio Chunk {info.TimelineIndex}.");
                    LoadAudioChunk(buf, info);
                    break;
            }

            _bufferPool.Release(buffer);
        }

        private void LoadFrameBatch(ByteBuffer buf, PlaybackChunkInfo info) {
            var fbBatch = FrameBatch.GetRootAsFrameBatch(buf);
            int count = fbBatch.FramesLength;

            var decodedBatch = _batchPool.Acquire();
            decodedBatch.GlobalStartFrameIndex = info.FirstFrameIndex;
            decodedBatch.FrameCount = count;

            for (int i = 0; i < count; i++) {
                var fbFrame = fbBatch.Frames(i);
                if (fbFrame.HasValue && i < decodedBatch.Frames.Length) {
                    BinaryRecordingSerializer.ReadFrameInto(fbFrame.Value, ref decodedBatch.Frames[i]);
                }
            }

            lock (_stateLock) {
                if (_loadingOrLoadedChunks.Contains(info.TimelineIndex)) {
                    _loadedBatches[info.TimelineIndex] = decodedBatch;
                } else {
                    _batchPool.Release(decodedBatch); // Evicted before it finished loading
                }
            }
        }

        private void LoadAudioChunk(ByteBuffer buf, PlaybackChunkInfo info) {
            var audioChunk = AudioChunk.GetRootAsAudioChunk(buf);
            var audioData = audioChunk.GetDataArray();
            
            // Acquire pooled array for this chunk
            var pooledData = _audioPool.Acquire(audioData.Length);
            Buffer.BlockCopy(audioData, 0, pooledData.Buffer, 0, audioData.Length);
            pooledData.Length = audioData.Length;

            lock (_stateLock) {
                if (_loadingOrLoadedChunks.Contains(info.TimelineIndex)) {
                    _loadedAudio[info.TimelineIndex] = pooledData;
                } else {
                    Debug.LogWarning($"[StreamingReader] Audio Chunk {info.TimelineIndex} loaded but immediately evicted!");
                    _audioPool.Release(pooledData);
                    return; // Evicted
                }
                
                // Notify listeners while holding state lock to serialize with SubscribeToAudioChunks
                Debug.Log($"[StreamingReader] Firing OnAudioChunkLoaded for {info.TimelineIndex}.");
                OnAudioChunkLoaded?.Invoke(info, pooledData);
            }
        }

        private void EvictChunk(int timelineIdx) {
            _loadingOrLoadedChunks.Remove(timelineIdx);
            
            if (_loadedBatches.TryGetValue(timelineIdx, out var batch)) {
                _loadedBatches.Remove(timelineIdx);
                _batchPool.Release(batch);
            }
            
            if (_loadedAudio.TryGetValue(timelineIdx, out var audio)) {
                _loadedAudio.Remove(timelineIdx);
                _audioPool.Release(audio);
            }
        }

        private void ClearWindow() {
            lock (_stateLock) {
                Timeline?.EvictAll(_toEvict);
                foreach (var chunk in _toEvict) {
                    EvictChunk(chunk.TimelineIndex);
                }
                while (_loadQueue.TryDequeue(out _)) { }
                _loadingOrLoadedChunks.Clear();
            }
        }

        public void SubscribeToAudioChunks(Action<PlaybackChunkInfo, AudioChunkData> callback) {
            lock (_stateLock) {
                var sortedIndices = new List<int>(_loadedAudio.Keys);
                sortedIndices.Sort();
                foreach (var idx in sortedIndices) {
                    callback(Timeline.Chunks[idx], _loadedAudio[idx]);
                }
                OnAudioChunkLoaded += callback;
            }
        }

        public void UnsubscribeFromAudioChunks(Action<PlaybackChunkInfo, AudioChunkData> callback) {
            lock (_stateLock) {
                OnAudioChunkLoaded -= callback;
            }
        }

        // --- Builders & I/O Setup (Same as before, modified to output PlaybackChunkInfo) ---
        private void ReadHeaderAndIndex() {
            _fileStream.Seek(0, SeekOrigin.Begin);
            var header = new byte[16];
            _fileStream.Read(header, 0, 16);
            long indexOffset = BitConverter.ToInt64(header, 8);

            _fileStream.Seek(indexOffset, SeekOrigin.Begin);
            int indexSize = (int)(_fileStream.Length - indexOffset);
            var indexBytes = new byte[indexSize];
            _fileStream.Read(indexBytes, 0, indexSize);

            var indexBuf = new ByteBuffer(indexBytes);
            var indexTable = IndexTable.GetRootAsIndexTable(indexBuf);

            _indexEntries = new List<(ulong, ulong, uint, ChunkType)>();
            for (int i = 0; i < indexTable.EntriesLength; i++) {
                var e = indexTable.Entries(i);
                if (e.HasValue) _indexEntries.Add((e.Value.Id, e.Value.Offset, e.Value.Size, e.Value.Type));
            }
        }

        private void ReadMetadataChunk(Core.Metadata target) {
            (ulong id, ulong offset, uint size, ChunkType type) metaEntry = default;
            for (int i = _indexEntries.Count - 1; i >= 0; i--) {
                if (_indexEntries[i].type == ChunkType.Metadata) {
                    metaEntry = _indexEntries[i]; break;
                }
            }
            var bytes = ReadChunkBytes(metaEntry.offset, metaEntry.size);
            var meta = Binary.Metadata.GetRootAsMetadata(new ByteBuffer(bytes));
            BinaryRecordingSerializer.ReadMetadata(meta, target);
        }
        
        private byte[] ReadChunkBytes(ulong offset, uint size) {
            var bytes = new byte[size];
            lock (_fileStream) {
                _fileStream.Seek((long)offset, SeekOrigin.Begin);
                _fileStream.Read(bytes, 0, (int)size);
            }
            return bytes;
        }
        
        private float GetAudioChunkTimestamp(ulong offset, uint size) {
            byte[] bytes = ReadChunkBytes(offset, size);
            var audio = AudioChunk.GetRootAsAudioChunk(new ByteBuffer(bytes));
            return audio.Timestamp;
        }
        
        private (int count, float ts) GetFrameBatchMetaData(ulong offset, uint size, int firstFrameIndex = -1, List<(int frameIndex, List<Core.Event> events)> eventAccumulator = null) {
            byte[] bytes = ReadChunkBytes(offset, size);
            var batch = FrameBatch.GetRootAsFrameBatch(new ByteBuffer(bytes));
            int count = batch.FramesLength;
            float ts = count > 0 && batch.Frames(0).HasValue ? batch.Frames(0).Value.Timestamp : 0;
            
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

        private void BuildPrimaryTimeline() {
            var annotationChunkIds = new HashSet<ulong>();
            BinaryRecordingSerializer.CollectAnnotationChunkIds(metadata.commentaries, annotationChunkIds);
            BinaryRecordingSerializer.CollectAnnotationChunkIds(metadata.insertions, annotationChunkIds);

            var commentaryChunkSets = new Dictionary<string, HashSet<ulong>>();
            foreach (var c in metadata.commentaries) {
                commentaryChunkSets[c.fileName] = new HashSet<ulong>(c.chunkIds);
            }

            var timelineList = new List<PlaybackChunkInfo>();
            int frameIndexCounter = 0;
            var localEventIndex = new List<(int frameIndex, List<Core.Event> events)>();

            var foundHeadersInThisBuild = new HashSet<string>();
            for (int i = 0; i < _indexEntries.Count; i++) {
                var entry = _indexEntries[i];
                if (entry.type == ChunkType.Metadata || annotationChunkIds.Contains(entry.id)) continue;

                float ts = 0; int count = 0;
                string audioFile = null;

                bool isHeader = false;
                if (entry.type == ChunkType.FrameBatch) {
                    (count, ts) = GetFrameBatchMetaData(entry.offset, entry.size, frameIndexCounter, localEventIndex);
                } else if (entry.type == ChunkType.Audio) {
                    ts = GetAudioChunkTimestamp(entry.offset, entry.size);
                    var chunkBytes = ReadChunkBytes(entry.offset, entry.size);
                    var audioBuf = AudioChunk.GetRootAsAudioChunk(new ByteBuffer(chunkBytes));
                    audioFile = audioBuf.FileName;
                    
                    if (!foundHeadersInThisBuild.Contains(audioFile)) {
                        foundHeadersInThisBuild.Add(audioFile);
                        if (!AudioHeaders.ContainsKey(audioFile)) {
                            CacheAudioHeader(audioFile, audioBuf.GetDataArray());
                        }
                        isHeader = true;
                    }

                    if (metadata.audioRecordings == null) metadata.audioRecordings = new System.Collections.Generic.List<Core.AudioRecording>();
                    var existingAudio = metadata.audioRecordings.Find(a => a.fileName == audioFile);
                    if (existingAudio == null) {
                        metadata.audioRecordings.Add(new Core.AudioRecording {
                            timestamp = audioBuf.Timestamp,
                            durationInSeconds = audioBuf.DurationSeconds,
                            fileName = audioFile,
                            data = null
                        });
                    } else if (audioBuf.DurationSeconds > existingAudio.durationInSeconds) {
                        existingAudio.durationInSeconds = audioBuf.DurationSeconds;
                    }
                } else { continue; }

                timelineList.Add(new PlaybackChunkInfo {
                    GlobalIndexEntryIdx = i,
                    StartTimestamp = ts,
                    Type = entry.type,
                    IsCommentary = false,
                    IsHeaderChunk = isHeader,
                    FirstFrameIndex = entry.type == ChunkType.FrameBatch ? frameIndexCounter : -1,
                    FrameCount = count,
                    AudioFileName = audioFile
                });
                
                if (entry.type == ChunkType.FrameBatch) frameIndexCounter += count;
            }
            
            metadata.totalFrameCount = frameIndexCounter;

            foreach (var commentary in metadata.commentaries) {
                if (!commentaryChunkSets.ContainsKey(commentary.fileName)) continue;
                var chunkIds = commentaryChunkSets[commentary.fileName];

                int commFrameIdx = 0;
                for (int i = 0; i < _indexEntries.Count; i++) {
                    var entry = _indexEntries[i];
                    if (!chunkIds.Contains(entry.id) || entry.type == ChunkType.Metadata) continue;

                    float ts = commentary.timestamp; int count = 0;
                    string audioFile = null;

                    bool isHeader = false;
                    if (entry.type == ChunkType.FrameBatch) {
                        (count, ts) = GetFrameBatchMetaData(entry.offset, entry.size);
                    } else if (entry.type == ChunkType.Audio) {
                        ts = GetAudioChunkTimestamp(entry.offset, entry.size);
                        var chunkBytes = ReadChunkBytes(entry.offset, entry.size);
                        var audioBuf = AudioChunk.GetRootAsAudioChunk(new ByteBuffer(chunkBytes));
                        audioFile = audioBuf.FileName;
                        
                        if (!AudioHeaders.ContainsKey(audioFile)) {
                            CacheAudioHeader(audioFile, audioBuf.GetDataArray());
                            isHeader = true;
                        }
                    }

                    timelineList.Add(new PlaybackChunkInfo {
                        GlobalIndexEntryIdx = i,
                        StartTimestamp = ts,
                        Type = entry.type,
                        IsCommentary = true,
                        AnnotationName = commentary.fileName,
                        IsHeaderChunk = isHeader,
                        FirstFrameIndex = entry.type == ChunkType.FrameBatch ? commFrameIdx : -1,
                        FrameCount = count,
                        AudioFileName = audioFile
                    });
                    
                    if (entry.type == ChunkType.FrameBatch) commFrameIdx += count;
                }
            }

            timelineList.Sort((a, b) => a.StartTimestamp.CompareTo(b.StartTimestamp));
            var finalChunks = timelineList.ToArray();
            for (int j = 0; j < finalChunks.Length; j++) finalChunks[j].TimelineIndex = j;
            Timeline.SetTimeline(finalChunks);
            EventIndex = localEventIndex;

            Debug.Log($"[StreamingReader] Primary timeline built with {finalChunks.Length} chunks.");
            foreach (var c in finalChunks) {
                if (c.Type == ChunkType.Audio)
                    Debug.Log($"  [Timeline] Chunk {c.TimelineIndex}: Audio, File={c.AudioFileName}, IsHeader={c.IsHeaderChunk}, Comm={c.IsCommentary}, Annot={c.AnnotationName}");
            }
        }

        private void BuildAnnotationTimeline(PlaybackTimeline timeline, HashSet<ulong> chunkIds, float annotationStartTime, Core.Metadata annotationData, string annotationFileName) {
            var timelineList = new List<PlaybackChunkInfo>();
            int frameIndexCounter = 0;

            var foundHeadersInThisBuild = new HashSet<string>();
            for (int i = 0; i < _indexEntries.Count; i++) {
                var entry = _indexEntries[i];
                if (!chunkIds.Contains(entry.id) || entry.type == ChunkType.Metadata) continue;

                float ts = annotationStartTime; int count = 0;
                string audioFile = null;

                bool isHeader = false;
                if (entry.type == ChunkType.FrameBatch) {
                    (count, ts) = GetFrameBatchMetaData(entry.offset, entry.size);
                } else if (entry.type == ChunkType.Audio) {
                    ts = GetAudioChunkTimestamp(entry.offset, entry.size);
                    var chunkBytes = ReadChunkBytes(entry.offset, entry.size);
                    var audioBuf = AudioChunk.GetRootAsAudioChunk(new ByteBuffer(chunkBytes));
                    audioFile = audioBuf.FileName;
                    
                    if (!foundHeadersInThisBuild.Contains(audioFile)) {
                        foundHeadersInThisBuild.Add(audioFile);
                        if (!AudioHeaders.ContainsKey(audioFile)) {
                            CacheAudioHeader(audioFile, audioBuf.GetDataArray());
                        }
                        isHeader = true;
                    }

                    if (annotationData.audioRecordings == null) annotationData.audioRecordings = new System.Collections.Generic.List<Core.AudioRecording>();
                    var existingAudio = annotationData.audioRecordings.Find(a => a.fileName == audioFile);
                    if (existingAudio == null) {
                        annotationData.audioRecordings.Add(new Core.AudioRecording {
                            timestamp = audioBuf.Timestamp - annotationStartTime,
                            durationInSeconds = audioBuf.DurationSeconds,
                            fileName = audioFile,
                            data = null
                        });
                    } else if (audioBuf.DurationSeconds > existingAudio.durationInSeconds) {
                        existingAudio.durationInSeconds = audioBuf.DurationSeconds;
                    }
                }

                timelineList.Add(new PlaybackChunkInfo {
                    GlobalIndexEntryIdx = i,
                    StartTimestamp = ts - annotationStartTime,
                    Type = entry.type,
                    IsCommentary = false,
                    AnnotationName = annotationFileName,
                    IsHeaderChunk = isHeader,
                    FirstFrameIndex = entry.type == ChunkType.FrameBatch ? frameIndexCounter : -1,
                    FrameCount = count,
                    AudioFileName = audioFile
                });
                
                if (entry.type == ChunkType.FrameBatch) frameIndexCounter += count;
            }

            annotationData.firstFrameTimestamp = 0;
            annotationData.totalFrameCount = frameIndexCounter;
            timelineList.Sort((a, b) => a.StartTimestamp.CompareTo(b.StartTimestamp));
            var finalChunks = timelineList.ToArray();
            for (int j = 0; j < finalChunks.Length; j++) finalChunks[j].TimelineIndex = j;
            timeline.SetTimeline(finalChunks);

            Debug.Log($"[StreamingReader] Annotation timeline built for {annotationFileName} with {finalChunks.Length} chunks.");
            foreach (var c in finalChunks) {
                if (c.Type == ChunkType.Audio)
                    Debug.Log($"  [Timeline] Chunk {c.TimelineIndex}: Audio, File={c.AudioFileName}, IsHeader={c.IsHeaderChunk}, Comm={c.IsCommentary}, Annot={c.AnnotationName}");
            }
        }

        private void CacheAudioHeader(string fileName, byte[] data) {
            var pooled = new AudioChunkData {
                Buffer = new byte[data.Length],
                Length = data.Length
            };
            Buffer.BlockCopy(data, 0, pooled.Buffer, 0, data.Length);
            AudioHeaders[fileName] = pooled;
        }

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;

            _workAvailable.Set();
            _workerThread?.Join(2000);

            _fileStream?.Dispose();
            _workAvailable?.Dispose();
        }
    }
}
