using System;
using System.Collections.Generic;
using Google.FlatBuffers;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Builds PlaybackTimeline + event index + audio headers from index entries.
    /// Runs during init (Task.Run) or on main thread during LoadAnnotation.
    /// </summary>
    public class TimelineBuilder {
        private readonly Func<ulong, uint, byte[]> readChunkBytes;

        public Dictionary<string, StreamingRecordingReader.AudioChunkData> AudioHeaders { get; } = new();

        public struct TimelineBuildResult {
            public List<(int frameIndex, List<Event> events)> eventIndex;
        }

        public TimelineBuilder(Func<ulong, uint, byte[]> readChunkBytes) {
            this.readChunkBytes = readChunkBytes;
        }

        public TimelineBuildResult BuildPrimary(
            List<ChunkEntry> entries, Core.Metadata meta, PlaybackTimeline timeline) {
            var annotationChunkIds = CollectAllAnnotationChunkIds(meta);
            var timelineList = new List<PlaybackChunkInfo>();
            var eventIndex = new List<(int frameIndex, List<Event> events)>();

            var frameCount = ScanEntries(entries, timelineList, meta,
                filter: (entry) => entry.type != ChunkType.Metadata && !annotationChunkIds.Contains(entry.id),
                isCommentary: false, annotationName: null, timestampOffset: 0,
                eventIndex: eventIndex);
            meta.totalFrameCount = frameCount;

            foreach(var commentary in meta.commentaries) {
                var chunkIds = new HashSet<ulong>(commentary.chunkIds);
                ScanEntries(entries, timelineList, audioTarget: null,
                    filter: (entry) => chunkIds.Contains(entry.id) && entry.type != ChunkType.Metadata,
                    isCommentary: true, annotationName: commentary.streamId, timestampOffset: 0);
            }

            FinalizeTimeline(timeline, timelineList);
            return new TimelineBuildResult { eventIndex = eventIndex };
        }

        public void BuildAnnotation(PlaybackTimeline timeline, List<ChunkEntry> indexEntries,
            HashSet<ulong> chunkIds, float annotationStartTime, Core.Metadata annotationData,
            string annotationStreamId) {
            var timelineList = new List<PlaybackChunkInfo>();

            var frameCount = ScanEntries(indexEntries, timelineList, annotationData,
                filter: (entry) => chunkIds.Contains(entry.id) && entry.type != ChunkType.Metadata,
                isCommentary: false, annotationName: annotationStreamId,
                timestampOffset: -annotationStartTime);

            annotationData.firstFrameTimestamp = 0;
            annotationData.totalFrameCount = frameCount;
            FinalizeTimeline(timeline, timelineList);
        }

        // --- Entry scanning ---

        private int ScanEntries(List<ChunkEntry> entries, List<PlaybackChunkInfo> timelineList,
            Core.Metadata audioTarget, Func<ChunkEntry, bool> filter,
            bool isCommentary, string annotationName, float timestampOffset,
            List<(int frameIndex, List<Event> events)> eventIndex = null) {
            var frameIndexCounter = 0;

            for(var i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                if(!filter(entry)) continue;

                if(entry.type == ChunkType.FrameBatch) {
                    var batch = ReadBatch(entry);
                    var count = batch.FramesLength;
                    var ts = count > 0 && batch.Frames(0).HasValue ? batch.Frames(0).Value.Timestamp : 0;
                    if(eventIndex != null)
                        ExtractEvents(batch, frameIndexCounter, eventIndex);

                    timelineList.Add(CreateChunkInfo(i, ts + timestampOffset, entry.type,
                        isCommentary, annotationName, firstFrameIndex: frameIndexCounter));
                    frameIndexCounter += count;
                }
                else if(entry.type == ChunkType.Audio) {
                    var header = ReadAudioChunkHeader(entry);
                    var isHeader = TryCacheAudioHeader(header.streamId, header.data);
                    if(audioTarget != null)
                        RegisterAudioRecording(audioTarget, header.streamId,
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

        private bool TryCacheAudioHeader(string streamId, byte[] data) {
            if(AudioHeaders.ContainsKey(streamId)) return false;
            var pooled = new StreamingRecordingReader.AudioChunkData {
                buffer = new byte[data.Length],
                length = data.Length
            };
            Buffer.BlockCopy(data, 0, pooled.buffer, 0, data.Length);
            AudioHeaders[streamId] = pooled;
            return true;
        }

        private static void RegisterAudioRecording(Core.Metadata metadata, string streamId,
            float timestamp, float duration) {
            metadata.audioRecordings ??= new List<Core.AudioRecording>();
            var existing = metadata.audioRecordings.Find(a => a.streamId == streamId);
            if(existing == null) {
                metadata.audioRecordings.Add(new Core.AudioRecording {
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
