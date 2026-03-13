using System;
using System.Collections.Generic;
using Google.FlatBuffers;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Scans binary index entries and produces a PlaybackTimeline.
    /// Pure builder — returns all results without mutating external state.
    /// </summary>
    public class TimelineBuilder {
        private readonly Func<ulong, uint, byte[]> readChunkBytes;

        public struct TimelineBuildResult {
            public PlaybackTimeline timeline;
            public List<(int frameIndex, List<Event> events)> eventIndex;
            public Dictionary<string, StreamingRecordingReader.AudioChunkData> audioHeaders;
            public List<Core.AudioRecording> audioRecordings;
            public int totalFrameCount;
        }

        public TimelineBuilder(Func<ulong, uint, byte[]> readChunkBytes) {
            this.readChunkBytes = readChunkBytes;
        }

        public TimelineBuildResult BuildPrimary(List<ChunkEntry> entries, Core.Metadata meta) {
            var annotationChunkIds = CollectAllAnnotationChunkIds(meta);
            var timelineList = new List<PlaybackChunkInfo>();
            var eventIndex = new List<(int frameIndex, List<Event> events)>();
            var audioHeaders = new Dictionary<string, StreamingRecordingReader.AudioChunkData>();
            var audioRecordings = new List<Core.AudioRecording>();

            var frameCount = ScanPrimaryEntries(entries, annotationChunkIds, timelineList,
                eventIndex, audioHeaders, audioRecordings);

            foreach(var commentary in meta.commentaries) {
                var chunkIds = new HashSet<ulong>(commentary.chunkIds);
                ScanAnnotationEntries(entries, chunkIds, commentary.streamId,
                    isCommentary: true, timestampOffset: 0, timelineList, audioHeaders, audioRecordings);
            }

            return new TimelineBuildResult {
                timeline = FinalizeTimeline(timelineList),
                eventIndex = eventIndex,
                audioHeaders = audioHeaders,
                audioRecordings = audioRecordings,
                totalFrameCount = frameCount
            };
        }

        public TimelineBuildResult BuildAnnotation(List<ChunkEntry> entries,
            HashSet<ulong> chunkIds, float annotationStartTime, string annotationStreamId) {
            var timelineList = new List<PlaybackChunkInfo>();
            var audioHeaders = new Dictionary<string, StreamingRecordingReader.AudioChunkData>();
            var audioRecordings = new List<Core.AudioRecording>();

            var frameCount = ScanAnnotationEntries(entries, chunkIds, annotationStreamId,
                isCommentary: false, timestampOffset: -annotationStartTime,
                timelineList, audioHeaders, audioRecordings);

            return new TimelineBuildResult {
                timeline = FinalizeTimeline(timelineList),
                audioHeaders = audioHeaders,
                audioRecordings = audioRecordings,
                totalFrameCount = frameCount
            };
        }

        // --- Scanning ---

        private int ScanPrimaryEntries(List<ChunkEntry> entries, HashSet<ulong> annotationChunkIds,
            List<PlaybackChunkInfo> timelineList, List<(int frameIndex, List<Event> events)> eventIndex,
            Dictionary<string, StreamingRecordingReader.AudioChunkData> audioHeaders,
            List<Core.AudioRecording> audioRecordings) {
            var frameIndexCounter = 0;

            for(var i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                if(entry.type == ChunkType.Metadata || annotationChunkIds.Contains(entry.id)) continue;

                if(entry.type == ChunkType.FrameBatch) {
                    var batch = ReadBatch(entry);
                    var (count, ts) = ReadBatchHeader(batch);
                    ExtractEvents(batch, frameIndexCounter, eventIndex);

                    timelineList.Add(CreateChunkInfo(i, ts, entry.type,
                        isCommentary: false, annotationName: null, firstFrameIndex: frameIndexCounter));
                    frameIndexCounter += count;
                }
                else if(entry.type == ChunkType.Audio) {
                    ProcessAudioEntry(i, entry, timelineList, audioHeaders, audioRecordings,
                        isCommentary: false, annotationName: null, timestampOffset: 0);
                }
            }

            return frameIndexCounter;
        }

        private int ScanAnnotationEntries(List<ChunkEntry> entries, HashSet<ulong> chunkIds,
            string annotationName, bool isCommentary, float timestampOffset,
            List<PlaybackChunkInfo> timelineList,
            Dictionary<string, StreamingRecordingReader.AudioChunkData> audioHeaders,
            List<Core.AudioRecording> audioRecordings) {
            var frameIndexCounter = 0;

            for(var i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                if(!chunkIds.Contains(entry.id) || entry.type == ChunkType.Metadata) continue;

                if(entry.type == ChunkType.FrameBatch) {
                    var (count, ts) = ReadBatchHeader(ReadBatch(entry));

                    timelineList.Add(CreateChunkInfo(i, ts + timestampOffset, entry.type,
                        isCommentary, annotationName, firstFrameIndex: frameIndexCounter));
                    frameIndexCounter += count;
                }
                else if(entry.type == ChunkType.Audio) {
                    ProcessAudioEntry(i, entry, timelineList, audioHeaders, audioRecordings,
                        isCommentary, annotationName, timestampOffset);
                }
            }

            return frameIndexCounter;
        }

        private void ProcessAudioEntry(int entryIndex, ChunkEntry entry,
            List<PlaybackChunkInfo> timelineList,
            Dictionary<string, StreamingRecordingReader.AudioChunkData> audioHeaders,
            List<Core.AudioRecording> audioRecordings,
            bool isCommentary, string annotationName, float timestampOffset) {
            var header = ReadAudioChunkHeader(entry);
            var isHeader = TryCacheAudioHeader(audioHeaders, header.streamId, header.data);
            RegisterAudioRecording(audioRecordings, header.streamId,
                header.timestamp + timestampOffset, header.duration);

            timelineList.Add(CreateChunkInfo(entryIndex, header.timestamp + timestampOffset, entry.type,
                isCommentary, annotationName, audioStreamId: header.streamId, isHeaderChunk: isHeader));
        }

        // --- PlaybackChunkInfo construction ---

        private static PlaybackChunkInfo CreateChunkInfo(int globalIndexEntryIdx, float startTimestamp,
            ChunkType type, bool isCommentary, string annotationName,
            int firstFrameIndex = -1, string audioStreamId = null, bool isHeaderChunk = false) {
            return new PlaybackChunkInfo {
                globalIndexEntryIdx = globalIndexEntryIdx,
                startTimestamp = startTimestamp,
                type = type,
                isCommentary = isCommentary,
                annotationName = annotationName,
                firstFrameIndex = firstFrameIndex,
                audioStreamId = audioStreamId,
                isHeaderChunk = isHeaderChunk
            };
        }

        // --- FrameBatch I/O ---

        private FrameBatch ReadBatch(ChunkEntry entry) {
            var bytes = readChunkBytes(entry.offset, entry.size);
            return FrameBatch.GetRootAsFrameBatch(new ByteBuffer(bytes));
        }

        private static (int count, float timestamp) ReadBatchHeader(FrameBatch batch) {
            var count = batch.FramesLength;
            var ts = count > 0 && batch.Frames(0).HasValue ? batch.Frames(0).Value.Timestamp : 0;
            return (count, ts);
        }

        private static void ExtractEvents(FrameBatch batch, int firstFrameIndex,
            List<(int frameIndex, List<Event> events)> eventIndex) {
            for(var i = 0; i < batch.FramesLength; i++) {
                var f = batch.Frames(i);
                if(!f.HasValue || f.Value.EventsLength == 0) continue;
                var events = new List<Event>(f.Value.EventsLength);
                for(var j = 0; j < f.Value.EventsLength; j++) {
                    var evt = f.Value.Events(j);
                    if(evt.HasValue) events.Add(BinaryRecordingSerializer.ReadEventData(evt.Value));
                }

                if(events.Count > 0) eventIndex.Add((firstFrameIndex + i, events));
            }
        }

        // --- Audio I/O ---

        private struct AudioChunkHeader {
            public string streamId;
            public float timestamp;
            public float duration;
            public byte[] data;
        }

        private AudioChunkHeader ReadAudioChunkHeader(ChunkEntry entry) {
            var chunkBytes = readChunkBytes(entry.offset, entry.size);
            var audioBuf = AudioChunk.GetRootAsAudioChunk(new ByteBuffer(chunkBytes));
            return new AudioChunkHeader {
                streamId = audioBuf.StreamId,
                timestamp = audioBuf.Timestamp,
                duration = audioBuf.DurationSeconds,
                data = audioBuf.GetDataArray()
            };
        }

        private static bool TryCacheAudioHeader(Dictionary<string, StreamingRecordingReader.AudioChunkData> headers,
            string streamId, byte[] data) {
            if(headers.ContainsKey(streamId)) return false;
            var pooled = new StreamingRecordingReader.AudioChunkData {
                buffer = new byte[data.Length],
                length = data.Length
            };
            Buffer.BlockCopy(data, 0, pooled.buffer, 0, data.Length);
            headers[streamId] = pooled;
            return true;
        }

        private static void RegisterAudioRecording(List<Core.AudioRecording> recordings, string streamId,
            float timestamp, float duration) {
            var existing = recordings.Find(a => a.streamId == streamId);
            if(existing == null) {
                recordings.Add(new Core.AudioRecording {
                    timestamp = timestamp,
                    durationInSeconds = duration,
                    streamId = streamId,
                    data = null
                });
            }
            else if(duration > existing.durationInSeconds) {
                existing.durationInSeconds = duration;
            }
        }

        // --- Helpers ---

        private static HashSet<ulong> CollectAllAnnotationChunkIds(Core.Metadata meta) {
            var ids = new HashSet<ulong>();
            BinaryRecordingSerializer.CollectAnnotationChunkIds(meta.commentaries, ids);
            BinaryRecordingSerializer.CollectAnnotationChunkIds(meta.insertions, ids);
            return ids;
        }

        private static PlaybackTimeline FinalizeTimeline(List<PlaybackChunkInfo> timelineList) {
            timelineList.Sort((a, b) => a.startTimestamp.CompareTo(b.startTimestamp));
            return new PlaybackTimeline(timelineList.ToArray());
        }
    }
}
