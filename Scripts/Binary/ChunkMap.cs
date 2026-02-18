using System;
using System.Collections.Generic;
using System.IO;
using Google.FlatBuffers;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Maps global frame indices to FrameBatch index entries.
    /// Also maps audio chunks for lazy loading.
    /// Built by scanning chunk headers during initialization.
    /// Provides O(1) timestamp lookup and O(log n) frame-for-timestamp search.
    /// </summary>
    public class ChunkMap {
        public struct ChunkInfo {
            /// <summary>Index into the _indexEntries list passed to Build.</summary>
            public int indexEntryIdx;
            /// <summary>Global index of the first frame in this batch.</summary>
            public int startFrame;
            /// <summary>Number of frames in this batch.</summary>
            public int frameCount;
        }

        public struct AudioChunkInfo {
            /// <summary>Index into the _indexEntries list passed to Build.</summary>
            public int indexEntryIdx;
            /// <summary>Logical file name for this audio chunk.</summary>
            public string fileName;
            /// <summary>Timestamp when this audio starts in the recording timeline.</summary>
            public float timestamp;
            /// <summary>Duration of the audio in seconds.</summary>
            public float durationInSeconds;
            /// <summary>Size of the audio payload in bytes (excluding FlatBuffer headers).</summary>
            public int payloadSize;
        }

        private readonly ChunkInfo[] _chunks;
        private readonly AudioChunkInfo[] _audioChunks;
        private readonly float[] _allTimestamps;
        private readonly List<(int frameIndex, List<VRRecorder.Core.Event> events)> _eventIndex;
        private readonly int _totalFrameCount;

        private ChunkMap(ChunkInfo[] chunks, AudioChunkInfo[] audioChunks, float[] allTimestamps,
            List<(int frameIndex, List<VRRecorder.Core.Event> events)> eventIndex, int totalFrameCount) {
            _chunks = chunks;
            _audioChunks = audioChunks;
            _allTimestamps = allTimestamps;
            _eventIndex = eventIndex;
            _totalFrameCount = totalFrameCount;
        }

        public ChunkInfo[] Chunks => _chunks;
        public AudioChunkInfo[] AudioChunks => _audioChunks;
        public float[] AllTimestamps => _allTimestamps;
        public IReadOnlyList<(int frameIndex, List<VRRecorder.Core.Event> events)> EventIndex => _eventIndex;
        public int TotalFrameCount => _totalFrameCount;

        /// <summary>
        /// Returns the indices into AudioChunks where fileName matches.
        /// </summary>
        public List<int> GetAudioChunkIndicesForFile(string fileName) {
            var result = new List<int>();
            for (int i = 0; i < _audioChunks.Length; i++) {
                if (_audioChunks[i].fileName == fileName)
                    result.Add(i);
            }
            return result;
        }

        /// <summary>
        /// Builds a ChunkMap by scanning all non-annotation FrameBatch and Audio chunks in the file.
        /// Reads each FrameBatch chunk to extract frame count, timestamps, and events.
        /// Reads each Audio chunk header to extract fileName, timestamp, duration (not byte data).
        /// Sequential I/O, O(totalFrames) time.
        /// </summary>
        public static ChunkMap Build(
            FileStream fileStream, object fileStreamLock,
            IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> indexEntries,
            HashSet<ulong> annotationChunkIds) {

            // Collect FrameBatch entries that belong to the main recording
            var frameBatchEntries = new List<(int entryIdx, ulong offset, uint size)>();
            var audioEntries = new List<(int entryIdx, ulong offset, uint size)>();
            for (int i = 0; i < indexEntries.Count; i++) {
                var entry = indexEntries[i];
                if (annotationChunkIds.Contains(entry.id)) continue;
                if (entry.type == ChunkType.FrameBatch)
                    frameBatchEntries.Add((i, entry.offset, entry.size));
                else if (entry.type == ChunkType.Audio)
                    audioEntries.Add((i, entry.offset, entry.size));
            }

            var chunks = new ChunkInfo[frameBatchEntries.Count];
            var allTimestamps = new List<float>();
            var eventIndex = new List<(int frameIndex, List<VRRecorder.Core.Event> events)>();
            int globalFrameIdx = 0;

            for (int c = 0; c < frameBatchEntries.Count; c++) {
                var (entryIdx, offset, size) = frameBatchEntries[c];

                // Read chunk bytes
                byte[] chunkBytes;
                lock (fileStreamLock) {
                    chunkBytes = new byte[size];
                    fileStream.Seek((long)offset, SeekOrigin.Begin);
                    fileStream.Read(chunkBytes, 0, (int)size);
                }

                // Parse FlatBuffer
                var fbBuf = new ByteBuffer(chunkBytes);
                var batch = FrameBatch.GetRootAsFrameBatch(fbBuf);
                int frameCount = batch.FramesLength;

                chunks[c] = new ChunkInfo {
                    indexEntryIdx = entryIdx,
                    startFrame = globalFrameIdx,
                    frameCount = frameCount
                };

                // Extract per-frame timestamps and events
                for (int f = 0; f < frameCount; f++) {
                    var frame = batch.Frames(f);
                    if (frame.HasValue) {
                        allTimestamps.Add(frame.Value.Timestamp);

                        // Build sparse event index
                        if (frame.Value.EventsLength > 0) {
                            var events = new List<VRRecorder.Core.Event>(frame.Value.EventsLength);
                            for (int e = 0; e < frame.Value.EventsLength; e++) {
                                var evt = frame.Value.Events(e);
                                if (evt.HasValue) {
                                    events.Add(BinaryRecordingSerializer.ReadEventData(evt.Value));
                                }
                            }
                            eventIndex.Add((globalFrameIdx, events));
                        }
                    } else {
                        allTimestamps.Add(0f);
                    }
                    globalFrameIdx++;
                }
            }

            // Scan audio chunks for metadata (no byte data kept)
            var audioChunks = ScanAudioChunks(fileStream, fileStreamLock, indexEntries, audioEntries);

            Debug.Log($"[ChunkMap] Built: {chunks.Length} frame chunks, {audioChunks.Length} audio chunks, " +
                      $"{globalFrameIdx} frames, {eventIndex.Count} frames with events");
            return new ChunkMap(chunks, audioChunks, allTimestamps.ToArray(), eventIndex, globalFrameIdx);
        }

        /// <summary>
        /// Builds a ChunkMap for annotation chunks only.
        /// </summary>
        public static ChunkMap BuildForAnnotation(
            FileStream fileStream, object fileStreamLock,
            IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> indexEntries,
            HashSet<ulong> chunkIds) {

            var frameBatchEntries = new List<(int entryIdx, ulong offset, uint size)>();
            var audioEntries = new List<(int entryIdx, ulong offset, uint size)>();
            for (int i = 0; i < indexEntries.Count; i++) {
                var entry = indexEntries[i];
                if (!chunkIds.Contains(entry.id)) continue;
                if (entry.type == ChunkType.FrameBatch)
                    frameBatchEntries.Add((i, entry.offset, entry.size));
                else if (entry.type == ChunkType.Audio)
                    audioEntries.Add((i, entry.offset, entry.size));
            }

            var chunks = new ChunkInfo[frameBatchEntries.Count];
            var allTimestamps = new List<float>();
            var eventIndex = new List<(int frameIndex, List<VRRecorder.Core.Event> events)>();
            int globalFrameIdx = 0;

            for (int c = 0; c < frameBatchEntries.Count; c++) {
                var (entryIdx, offset, size) = frameBatchEntries[c];

                byte[] chunkBytes;
                lock (fileStreamLock) {
                    chunkBytes = new byte[size];
                    fileStream.Seek((long)offset, SeekOrigin.Begin);
                    fileStream.Read(chunkBytes, 0, (int)size);
                }

                var fbBuf = new ByteBuffer(chunkBytes);
                var batch = FrameBatch.GetRootAsFrameBatch(fbBuf);
                int frameCount = batch.FramesLength;

                chunks[c] = new ChunkInfo {
                    indexEntryIdx = entryIdx,
                    startFrame = globalFrameIdx,
                    frameCount = frameCount
                };

                for (int f = 0; f < frameCount; f++) {
                    var frame = batch.Frames(f);
                    if (frame.HasValue) {
                        allTimestamps.Add(frame.Value.Timestamp);
                        if (frame.Value.EventsLength > 0) {
                            var events = new List<VRRecorder.Core.Event>(frame.Value.EventsLength);
                            for (int e = 0; e < frame.Value.EventsLength; e++) {
                                var evt = frame.Value.Events(e);
                                if (evt.HasValue)
                                    events.Add(BinaryRecordingSerializer.ReadEventData(evt.Value));
                            }
                            eventIndex.Add((globalFrameIdx, events));
                        }
                    } else {
                        allTimestamps.Add(0f);
                    }
                    globalFrameIdx++;
                }
            }

            // Scan annotation audio chunks for metadata
            var audioChunks = ScanAudioChunks(fileStream, fileStreamLock, indexEntries, audioEntries);

            return new ChunkMap(chunks, audioChunks, allTimestamps.ToArray(), eventIndex, globalFrameIdx);
        }

        /// <summary>
        /// Scans audio chunk headers to extract metadata (fileName, timestamp, duration).
        /// Does NOT keep byte data — that's loaded lazily on first access.
        /// </summary>
        private static AudioChunkInfo[] ScanAudioChunks(
            FileStream fileStream, object fileStreamLock,
            IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> indexEntries,
            List<(int entryIdx, ulong offset, uint size)> audioEntries) {

            var audioChunks = new AudioChunkInfo[audioEntries.Count];
            for (int a = 0; a < audioEntries.Count; a++) {
                var (entryIdx, offset, size) = audioEntries[a];

                byte[] chunkBytes;
                lock (fileStreamLock) {
                    chunkBytes = new byte[size];
                    fileStream.Seek((long)offset, SeekOrigin.Begin);
                    fileStream.Read(chunkBytes, 0, (int)size);
                }

                var fbBuf = new ByteBuffer(chunkBytes);
                var audioChunk = AudioChunk.GetRootAsAudioChunk(fbBuf);

                audioChunks[a] = new AudioChunkInfo {
                    indexEntryIdx = entryIdx,
                    fileName = audioChunk.FileName,
                    timestamp = audioChunk.Timestamp,
                    durationInSeconds = audioChunk.DurationSeconds,
                    payloadSize = audioChunk.DataLength
                };
            }

            return audioChunks;
        }

        /// <summary>
        /// Returns the chunk index that contains the given global frame index.
        /// Uses binary search on the sorted chunks array.
        /// </summary>
        public int GetChunkIndexForFrame(int globalFrame) {
            int lo = 0, hi = _chunks.Length - 1;
            while (lo <= hi) {
                int mid = lo + (hi - lo) / 2;
                int chunkStart = _chunks[mid].startFrame;
                int chunkEnd = chunkStart + _chunks[mid].frameCount - 1;
                if (globalFrame < chunkStart)
                    hi = mid - 1;
                else if (globalFrame > chunkEnd)
                    lo = mid + 1;
                else
                    return mid;
            }
            return -1; // Should not happen for valid frame indices
        }

        /// <summary>
        /// Returns the range of chunk indices that cover frames [start, end).
        /// </summary>
        public (int firstChunk, int lastChunk) GetChunksForRange(int startFrame, int endFrame) {
            if (_chunks.Length == 0) return (0, -1);
            int first = GetChunkIndexForFrame(Math.Max(0, startFrame));
            int last = GetChunkIndexForFrame(Math.Min(_totalFrameCount - 1, endFrame));
            if (first < 0) first = 0;
            if (last < 0) last = _chunks.Length - 1;
            return (first, last);
        }

        /// <summary>
        /// Binary search for the frame index closest to the given timestamp.
        /// </summary>
        public int FindFrameForTimestamp(float timestamp) {
            if (_totalFrameCount == 0) return 0;
            int lo = 0, hi = _totalFrameCount - 1;
            while (lo < hi) {
                int mid = lo + (hi - lo) / 2;
                if (_allTimestamps[mid] < timestamp)
                    lo = mid + 1;
                else
                    hi = mid;
            }
            // lo is first index >= target; check if lo-1 is closer
            if (lo > 0) {
                float deltaLo = Math.Abs(_allTimestamps[lo] - timestamp);
                float deltaPrev = Math.Abs(_allTimestamps[lo - 1] - timestamp);
                if (deltaPrev <= deltaLo)
                    return lo - 1;
            }
            return lo;
        }
        /// <summary>
        /// Checks if the map contains any audio chunks for the given file.
        /// </summary>
        public bool HasAudioFile(string fileName) {
            for (int i = 0; i < _audioChunks.Length; i++) {
                if (_audioChunks[i].fileName == fileName) return true;
            }
            return false;
        }

        /// <summary>
        /// Returns the index of the audio chunk that covers the given time for the specified file.
        /// Returns -1 if not found.
        /// </summary>
        public int GetAudioChunkIndexForTime(string fileName, float time) {
            // Linear search is okay as audio chunk count per file is relatively small manageable,
            // but we can optimize if needed.
            // AudioChunks are ordered by file, then timestamp? 
            // Currently they are ordered by appearance in file/indexEntries.
            // We'll do linear scan for now.
            for (int i = 0; i < _audioChunks.Length; i++) {
                if (_audioChunks[i].fileName != fileName) continue;
                
                float start = _audioChunks[i].timestamp;
                float end = start + _audioChunks[i].durationInSeconds;
                
                // Allow some tolerance?
                if (time >= start && time < end) return i;
            }
            return -1;
        }
    }
}
