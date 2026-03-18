using System;
using System.Collections.Generic;
using Google.FlatBuffers;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Scans binary index entries and produces a PlaybackTimeline.
    /// </summary>
    public class TimelineBuilder {
        private readonly Func<ulong, uint, byte[]> readChunkBytes;
        private readonly Func<byte[], ulong, uint, byte[]> readChunkBytesInto;
        private byte[] scanBuffer;

        public struct TimelineBuildResult {
            public PlaybackTimeline timeline;
            public List<(int frameIndex, List<Event> events)> eventIndex;
            public Dictionary<string, StreamingRecordingReader.AudioChunkData> audioHeaders;
            public List<Core.AudioRecording> audioRecordings;
            public int totalFrameCount;
        }

        private class BuildContext {
            public readonly List<PlaybackChunkInfo> chunks = new();
            public readonly Dictionary<string, StreamingRecordingReader.AudioChunkData> audioHeaders = new();
            public readonly List<Core.AudioRecording> audioRecordings = new();
        }

        public TimelineBuilder(Func<ulong, uint, byte[]> readChunkBytes, Func<byte[], ulong, uint, byte[]> readChunkBytesInto) {
            this.readChunkBytes = readChunkBytes;
            this.readChunkBytesInto = readChunkBytesInto;
        }

        public TimelineBuildResult BuildPrimary(List<ChunkEntry> entries, Core.Metadata meta) {
            var annotationChunkIds = CollectAllAnnotationChunkIds(meta);
            var context = new BuildContext();
            var eventIndex = new List<(int frameIndex, List<Event> events)>();

            var frameCount = ScanPrimaryEntries(entries, annotationChunkIds, context, eventIndex);

            foreach(var commentary in meta.commentaries) {
                var chunkIds = new HashSet<ulong>(commentary.chunkIds);
                ScanAnnotationEntries(entries, chunkIds, commentary.streamId, isCommentary: true, timestampOffset: 0, context);
            }

            return new TimelineBuildResult {
                timeline = FinalizeTimeline(context.chunks),
                eventIndex = eventIndex,
                audioHeaders = context.audioHeaders,
                audioRecordings = context.audioRecordings,
                totalFrameCount = frameCount
            };
        }

        public TimelineBuildResult BuildAnnotation(List<ChunkEntry> entries, HashSet<ulong> chunkIds, float annotationStartTime, string annotationStreamId) {
            var context = new BuildContext();

            var frameCount = ScanAnnotationEntries(entries, chunkIds, annotationStreamId,
                isCommentary: false, timestampOffset: -annotationStartTime, context);

            return new TimelineBuildResult {
                timeline = FinalizeTimeline(context.chunks),
                audioHeaders = context.audioHeaders,
                audioRecordings = context.audioRecordings,
                totalFrameCount = frameCount
            };
        }

        // --- Scanning ---

        private int ScanPrimaryEntries(List<ChunkEntry> entries, HashSet<ulong> annotationChunkIds,
            BuildContext context, List<(int frameIndex, List<Event> events)> eventIndex) {
            var frameIndexCounter = 0;

            for(var i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                if(entry.type == ChunkType.Metadata || annotationChunkIds.Contains(entry.id)) continue;

                if(entry.type == ChunkType.FrameBatch) {
                    var batch = ReadBatch(entry);
                    var (count, ts) = ReadBatchHeader(batch);
                    ExtractEvents(batch, frameIndexCounter, eventIndex);

                    context.chunks.Add(CreateChunkInfo(i, ts, entry.type, firstFrameIndex: frameIndexCounter));
                    frameIndexCounter += count;
                }
                else if(entry.type == ChunkType.Audio) {
                    AddAudioChunkInfo(i, entry, context, timestampOffset: 0);
                }
            }

            return frameIndexCounter;
        }

        private int ScanAnnotationEntries(List<ChunkEntry> entries, HashSet<ulong> chunkIds,
            string annotationName, bool isCommentary, float timestampOffset, BuildContext context) {
            var frameIndexCounter = 0;

            for(var i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                if(!chunkIds.Contains(entry.id) || entry.type == ChunkType.Metadata) continue;

                if(entry.type == ChunkType.FrameBatch) {
                    var (count, ts) = ReadBatchHeader(ReadBatch(entry));

                    context.chunks.Add(CreateChunkInfo(i, ts + timestampOffset, entry.type,
                        isCommentary: isCommentary, annotationName: annotationName, firstFrameIndex: frameIndexCounter));
                    frameIndexCounter += count;
                }
                else if(entry.type == ChunkType.Audio) {
                    AddAudioChunkInfo(i, entry, context, timestampOffset, isCommentary, annotationName);
                }
            }

            return frameIndexCounter;
        }

        private void AddAudioChunkInfo(int entryIndex, ChunkEntry entry, BuildContext context,
            float timestampOffset, bool isCommentary = false, string annotationName = null) {
            var header = ReadAudioChunkHeader(entry);
            var isHeader = !context.audioHeaders.ContainsKey(header.streamId);
            if(isHeader) {
                CacheAudioHeader(context.audioHeaders, header.streamId, entry);
            }
            RegisterAudioRecording(context.audioRecordings, header.streamId, header.timestamp + timestampOffset, header.duration);

            context.chunks.Add(CreateChunkInfo(entryIndex, header.timestamp + timestampOffset, entry.type,
                isCommentary: isCommentary, annotationName: annotationName, audioStreamId: header.streamId, isHeaderChunk: isHeader));
        }

        // --- PlaybackChunkInfo construction ---

        private static PlaybackChunkInfo CreateChunkInfo(int globalIndexEntryIdx, float startTimestamp, ChunkType type,
            bool isCommentary = false, string annotationName = null,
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
            scanBuffer = readChunkBytesInto(scanBuffer, entry.offset, entry.size);
            return FrameBatch.GetRootAsFrameBatch(new ByteBuffer(scanBuffer));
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
                    if(evt.HasValue) events.Add(FlatBufferDeserializer.ReadEventData(evt.Value));
                }

                if(events.Count > 0) eventIndex.Add((firstFrameIndex + i, events));
            }
        }

        // --- Audio I/O ---

        private struct AudioChunkHeader {
            public string streamId;
            public float timestamp;
            public float duration;
        }

        private AudioChunkHeader ReadAudioChunkHeader(ChunkEntry entry) {
            scanBuffer = readChunkBytesInto(scanBuffer, entry.offset, entry.size);
            var audioBuf = AudioChunk.GetRootAsAudioChunk(new ByteBuffer(scanBuffer));
            return new AudioChunkHeader {
                streamId = audioBuf.StreamId,
                timestamp = audioBuf.Timestamp,
                duration = audioBuf.DurationSeconds
            };
        }

        private void CacheAudioHeader(Dictionary<string, StreamingRecordingReader.AudioChunkData> headers, string streamId, ChunkEntry entry) {
            var chunkBytes = readChunkBytes(entry.offset, entry.size);
            var audioBuf = AudioChunk.GetRootAsAudioChunk(new ByteBuffer(chunkBytes));
            var data = audioBuf.GetDataArray();
            headers[streamId] = new StreamingRecordingReader.AudioChunkData {
                buffer = data,
                length = data.Length
            };
        }

        private static void RegisterAudioRecording(List<Core.AudioRecording> recordings, string streamId, float timestamp, float duration) {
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
            BinaryRecordingParser.CollectAnnotationChunkIds(meta.commentaries, ids);
            BinaryRecordingParser.CollectAnnotationChunkIds(meta.insertions, ids);
            return ids;
        }

        private static PlaybackTimeline FinalizeTimeline(List<PlaybackChunkInfo> timelineList) {
            timelineList.Sort((a, b) => a.startTimestamp.CompareTo(b.startTimestamp));
            return new PlaybackTimeline(timelineList.ToArray());
        }
    }
}
