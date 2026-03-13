using System;
using System.Collections.Generic;
using Google.FlatBuffers;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Pure builder that scans index entries and produces a PlaybackTimeline.
    /// Returns all discovered data (events, audio headers, audio recordings) without
    /// mutating external state — the caller decides what to do with each piece.
    /// </summary>
    public class TimelineBuilder {
        private readonly Func<ulong, uint, byte[]> readChunkBytes;

        public struct TimelineBuildResult {
            public List<(int frameIndex, List<Event> events)> eventIndex;
            public Dictionary<string, StreamingRecordingReader.AudioChunkData> audioHeaders;
            public List<Core.AudioRecording> audioRecordings;
            public int totalFrameCount;
        }

        public TimelineBuilder(Func<ulong, uint, byte[]> readChunkBytes) {
            this.readChunkBytes = readChunkBytes;
        }

        public TimelineBuildResult BuildPrimary(
            List<ChunkEntry> entries, Core.Metadata meta, PlaybackTimeline timeline) {
            var annotationChunkIds = CollectAllAnnotationChunkIds(meta);
            var timelineList = new List<PlaybackChunkInfo>();
            var context = new ScanContext();

            var frameCount = ScanEntries(entries, timelineList, context,
                filter: (entry) => entry.type != ChunkType.Metadata && !annotationChunkIds.Contains(entry.id),
                isCommentary: false, annotationName: null, timestampOffset: 0,
                extractEvents: true);

            foreach(var commentary in meta.commentaries) {
                var chunkIds = new HashSet<ulong>(commentary.chunkIds);
                ScanEntries(entries, timelineList, context,
                    filter: (entry) => chunkIds.Contains(entry.id) && entry.type != ChunkType.Metadata,
                    isCommentary: true, annotationName: commentary.streamId, timestampOffset: 0);
            }

            FinalizeTimeline(timeline, timelineList);
            return new TimelineBuildResult {
                eventIndex = context.eventIndex,
                audioHeaders = context.audioHeaders,
                audioRecordings = context.audioRecordings,
                totalFrameCount = frameCount
            };
        }

        public TimelineBuildResult BuildAnnotation(PlaybackTimeline timeline, List<ChunkEntry> indexEntries,
            HashSet<ulong> chunkIds, float annotationStartTime, string annotationStreamId) {
            var timelineList = new List<PlaybackChunkInfo>();
            var context = new ScanContext();

            var frameCount = ScanEntries(indexEntries, timelineList, context,
                filter: (entry) => chunkIds.Contains(entry.id) && entry.type != ChunkType.Metadata,
                isCommentary: false, annotationName: annotationStreamId,
                timestampOffset: -annotationStartTime);

            FinalizeTimeline(timeline, timelineList);
            return new TimelineBuildResult {
                audioHeaders = context.audioHeaders,
                audioRecordings = context.audioRecordings,
                totalFrameCount = frameCount
            };
        }

        // --- Entry scanning ---

        private class ScanContext {
            public readonly List<(int frameIndex, List<Event> events)> eventIndex = new();
            public readonly Dictionary<string, StreamingRecordingReader.AudioChunkData> audioHeaders = new();
            public readonly List<Core.AudioRecording> audioRecordings = new();
        }

        private int ScanEntries(List<ChunkEntry> entries, List<PlaybackChunkInfo> timelineList,
            ScanContext context, Func<ChunkEntry, bool> filter,
            bool isCommentary, string annotationName, float timestampOffset,
            bool extractEvents = false) {
            var frameIndexCounter = 0;

            for(var i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                if(!filter(entry)) continue;

                if(entry.type == ChunkType.FrameBatch) {
                    var batch = ReadBatch(entry);
                    var count = batch.FramesLength;
                    var ts = count > 0 && batch.Frames(0).HasValue ? batch.Frames(0).Value.Timestamp : 0;
                    if(extractEvents)
                        ExtractEvents(batch, frameIndexCounter, context.eventIndex);

                    timelineList.Add(CreateChunkInfo(i, ts + timestampOffset, entry.type,
                        isCommentary, annotationName, firstFrameIndex: frameIndexCounter));
                    frameIndexCounter += count;
                }
                else if(entry.type == ChunkType.Audio) {
                    var header = ReadAudioChunkHeader(entry);
                    var isHeader = TryCacheAudioHeader(context.audioHeaders, header.streamId, header.data);
                    RegisterAudioRecording(context.audioRecordings, header.streamId,
                        header.timestamp + timestampOffset, header.duration);

                    timelineList.Add(CreateChunkInfo(i, header.timestamp + timestampOffset, entry.type,
                        isCommentary, annotationName, audioStreamId: header.streamId, isHeaderChunk: isHeader));
                }
            }

            return frameIndexCounter;
        }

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

        private static void FinalizeTimeline(PlaybackTimeline timeline, List<PlaybackChunkInfo> timelineList) {
            timelineList.Sort((a, b) => a.startTimestamp.CompareTo(b.startTimestamp));
            timeline.SetTimeline(timelineList.ToArray());
        }
    }
}
