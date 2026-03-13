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
            public List<(int frameIndex, List<Core.Event> events)> eventIndex;
        }

        public TimelineBuilder(Func<ulong, uint, byte[]> readChunkBytes) {
            this.readChunkBytes = readChunkBytes;
        }

        public TimelineBuildResult BuildPrimary(
            List<ChunkEntry> entries, Core.Metadata meta, PlaybackTimeline timeline) {
            var annotationChunkIds = new HashSet<ulong>();
            BinaryRecordingSerializer.CollectAnnotationChunkIds(meta.commentaries, annotationChunkIds);
            BinaryRecordingSerializer.CollectAnnotationChunkIds(meta.insertions, annotationChunkIds);

            var commentaryChunkSets = new Dictionary<string, HashSet<ulong>>();
            foreach(var c in meta.commentaries) {
                commentaryChunkSets[c.streamId] = new HashSet<ulong>(c.chunkIds);
            }

            var timelineList = new List<PlaybackChunkInfo>();
            var frameIndexCounter = 0;
            var localEventIndex = new List<(int frameIndex, List<Core.Event> events)>();

            var seenHeaders = new HashSet<string>();
            for(var i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                if(entry.type == ChunkType.Metadata || annotationChunkIds.Contains(entry.id)) continue;

                float ts = 0;
                var count = 0;
                string audioFile = null;
                var isHeader = false;

                if(entry.type == ChunkType.FrameBatch) {
                    (count, ts) = GetFrameBatchMetaData(entry.offset, entry.size, frameIndexCounter, localEventIndex);
                }
                else if(entry.type == ChunkType.Audio) {
                    var result = ProcessAudioEntry(entry, meta, seenHeaders, 0);
                    ts = result.timestamp;
                    audioFile = result.audioStreamId;
                    isHeader = result.isHeader;
                }
                else {
                    continue;
                }

                timelineList.Add(new PlaybackChunkInfo {
                    globalIndexEntryIdx = i,
                    startTimestamp = ts,
                    type = entry.type,
                    isCommentary = false,
                    isHeaderChunk = isHeader,
                    firstFrameIndex = entry.type == ChunkType.FrameBatch ? frameIndexCounter : -1,
                    frameCount = count,
                    audioStreamId = audioFile
                });

                if(entry.type == ChunkType.FrameBatch) frameIndexCounter += count;
            }

            meta.totalFrameCount = frameIndexCounter;

            foreach(var commentary in meta.commentaries) {
                if(!commentaryChunkSets.ContainsKey(commentary.streamId)) continue;
                var chunkIds = commentaryChunkSets[commentary.streamId];

                var commFrameIdx = 0;
                for(var i = 0; i < entries.Count; i++) {
                    var entry = entries[i];
                    if(!chunkIds.Contains(entry.id) || entry.type == ChunkType.Metadata) continue;

                    var ts = commentary.timestamp;
                    var count = 0;
                    string audioFile = null;
                    var isHeader = false;

                    if(entry.type == ChunkType.FrameBatch) {
                        (count, ts) = GetFrameBatchMetaData(entry.offset, entry.size);
                    }
                    else if(entry.type == ChunkType.Audio) {
                        var result = ProcessAudioEntry(entry, null, null, commentary.timestamp);
                        ts = result.timestamp;
                        audioFile = result.audioStreamId;
                        isHeader = result.isHeader;
                    }

                    timelineList.Add(new PlaybackChunkInfo {
                        globalIndexEntryIdx = i,
                        startTimestamp = ts,
                        type = entry.type,
                        isCommentary = true,
                        annotationName = commentary.streamId,
                        isHeaderChunk = isHeader,
                        firstFrameIndex = entry.type == ChunkType.FrameBatch ? commFrameIdx : -1,
                        frameCount = count,
                        audioStreamId = audioFile
                    });

                    if(entry.type == ChunkType.FrameBatch) commFrameIdx += count;
                }
            }

            FinalizeTimeline(timeline, timelineList);
            return new TimelineBuildResult { eventIndex = localEventIndex };
        }

        public void BuildAnnotation(PlaybackTimeline timeline, List<ChunkEntry> indexEntries,
            HashSet<ulong> chunkIds, float annotationStartTime, Core.Metadata annotationData,
            string annotationStreamId) {
            var timelineList = new List<PlaybackChunkInfo>();
            var frameIndexCounter = 0;

            var seenHeaders = new HashSet<string>();
            for(var i = 0; i < indexEntries.Count; i++) {
                var entry = indexEntries[i];
                if(!chunkIds.Contains(entry.id) || entry.type == ChunkType.Metadata) continue;

                var ts = annotationStartTime;
                var count = 0;
                string audioFile = null;
                var isHeader = false;

                if(entry.type == ChunkType.FrameBatch) {
                    (count, ts) = GetFrameBatchMetaData(entry.offset, entry.size);
                }
                else if(entry.type == ChunkType.Audio) {
                    var result = ProcessAudioEntry(entry, annotationData, seenHeaders, -annotationStartTime);
                    ts = result.timestamp;
                    audioFile = result.audioStreamId;
                    isHeader = result.isHeader;
                }

                timelineList.Add(new PlaybackChunkInfo {
                    globalIndexEntryIdx = i,
                    startTimestamp = ts - annotationStartTime,
                    type = entry.type,
                    isCommentary = false,
                    annotationName = annotationStreamId,
                    isHeaderChunk = isHeader,
                    firstFrameIndex = entry.type == ChunkType.FrameBatch ? frameIndexCounter : -1,
                    frameCount = count,
                    audioStreamId = audioFile
                });

                if(entry.type == ChunkType.FrameBatch) frameIndexCounter += count;
            }

            annotationData.firstFrameTimestamp = 0;
            annotationData.totalFrameCount = frameIndexCounter;
            FinalizeTimeline(timeline, timelineList);
        }

        private (int count, float ts) GetFrameBatchMetaData(ulong offset, uint size, int firstFrameIndex = -1,
            List<(int frameIndex, List<Core.Event> events)> eventAccumulator = null) {
            var bytes = readChunkBytes(offset, size);
            var batch = FrameBatch.GetRootAsFrameBatch(new ByteBuffer(bytes));
            var count = batch.FramesLength;
            var ts = count > 0 && batch.Frames(0).HasValue ? batch.Frames(0).Value.Timestamp : 0;

            if(firstFrameIndex >= 0 && eventAccumulator != null) {
                for(var i = 0; i < count; i++) {
                    var f = batch.Frames(i);
                    if(!f.HasValue || f.Value.EventsLength == 0) continue;
                    var events = new List<Core.Event>(f.Value.EventsLength);
                    for(var j = 0; j < f.Value.EventsLength; j++) {
                        var evt = f.Value.Events(j);
                        if(evt.HasValue) events.Add(BinaryRecordingSerializer.ReadEventData(evt.Value));
                    }

                    if(events.Count > 0) eventAccumulator.Add((firstFrameIndex + i, events));
                }
            }

            return (count, ts);
        }

        private struct AudioEntryResult {
            public string audioStreamId;
            public bool isHeader;
            public float timestamp;
        }

        private AudioEntryResult ProcessAudioEntry(ChunkEntry entry, Core.Metadata targetMetadata,
            HashSet<string> seenHeaders, float timestampOffset) {
            var chunkBytes = readChunkBytes(entry.offset, entry.size);
            var audioBuf = AudioChunk.GetRootAsAudioChunk(new ByteBuffer(chunkBytes));
            var audioStreamId = audioBuf.StreamId;
            var ts = audioBuf.Timestamp;

            var isHeader = false;
            if(seenHeaders != null && !seenHeaders.Contains(audioStreamId)) {
                seenHeaders.Add(audioStreamId);
                if(!AudioHeaders.ContainsKey(audioStreamId)) {
                    CacheAudioHeader(audioStreamId, audioBuf.GetDataArray());
                }

                isHeader = true;
            }
            else if(seenHeaders == null && !AudioHeaders.ContainsKey(audioStreamId)) {
                CacheAudioHeader(audioStreamId, audioBuf.GetDataArray());
                isHeader = true;
            }

            if(targetMetadata != null) {
                targetMetadata.audioRecordings ??= new List<Core.AudioRecording>();
                var existingAudio = targetMetadata.audioRecordings.Find(a => a.streamId == audioStreamId);
                if(existingAudio == null) {
                    targetMetadata.audioRecordings.Add(new Core.AudioRecording {
                        timestamp = ts + timestampOffset,
                        durationInSeconds = audioBuf.DurationSeconds,
                        streamId = audioStreamId,
                        data = null
                    });
                }
                else if(audioBuf.DurationSeconds > existingAudio.durationInSeconds) {
                    existingAudio.durationInSeconds = audioBuf.DurationSeconds;
                }
            }

            return new AudioEntryResult {
                audioStreamId = audioStreamId,
                isHeader = isHeader,
                timestamp = ts
            };
        }

        private void CacheAudioHeader(string streamId, byte[] data) {
            var pooled = new StreamingRecordingReader.AudioChunkData {
                buffer = new byte[data.Length],
                length = data.Length
            };
            System.Buffer.BlockCopy(data, 0, pooled.buffer, 0, data.Length);
            AudioHeaders[streamId] = pooled;
        }

        private static void FinalizeTimeline(PlaybackTimeline timeline, List<PlaybackChunkInfo> timelineList) {
            timelineList.Sort((a, b) => a.startTimestamp.CompareTo(b.startTimestamp));
            var finalChunks = timelineList.ToArray();
            for(var j = 0; j < finalChunks.Length; j++) finalChunks[j].timelineIndex = j;
            timeline.SetTimeline(finalChunks);
        }
    }
}
