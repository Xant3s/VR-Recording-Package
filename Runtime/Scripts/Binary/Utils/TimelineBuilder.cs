using System;
using System.Collections.Generic;
using Google.FlatBuffers;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Scans binary index entries and produces a PlaybackTimeline.
    /// Uses metadata stored in index entries to avoid reading chunk data from disk.
    /// Only reads chunks when needed: FrameBatches with events, and first audio chunk per stream (header cache).
    /// </summary>
    public class TimelineBuilder {
        private readonly Func<ulong, uint, byte[]> readChunkBytes;
        private readonly Func<byte[], ulong, uint, byte[]> readChunkBytesInto;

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
            public byte[] scanBuffer;
        }

        public TimelineBuilder(Func<ulong, uint, byte[]> readChunkBytes, Func<byte[], ulong, uint, byte[]> readChunkBytesInto) {
            this.readChunkBytes = readChunkBytes;
            this.readChunkBytesInto = readChunkBytesInto;
        }

        public TimelineBuildResult BuildPrimary(List<ChunkEntry> entries, Core.Metadata metadata) {
            var annotationChunkIds = CollectAllAnnotationChunkIds(metadata);
            var context = new BuildContext();
            var eventIndex = new List<(int frameIndex, List<Event> events)>();
            var frameCount = ScanPrimaryEntries(entries, annotationChunkIds, metadata, context, eventIndex);

            foreach(var voiceover in metadata.Voiceovers) {
                var chunkIds = new HashSet<ulong>(voiceover.chunkIds);
                ScanAnnotationEntries(entries, chunkIds, voiceover.streamId, isVoiceover: true, timestampOffset: 0, metadata.framesPerSecond, context);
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
            var eventIndex = new List<(int frameIndex, List<Event> events)>();

            // Annotation chunks already have relative timestamps (starting at 0).
            // We must NOT apply -annotationStartTime as an offset — that would make them negative.
            var frameCount = ScanAnnotationEntries(entries, chunkIds, annotationStreamId,
                isVoiceover: false, timestampOffset: 0, 0, context, eventIndex);

            return new TimelineBuildResult {
                timeline = FinalizeTimeline(context.chunks),
                eventIndex = eventIndex,
                audioHeaders = context.audioHeaders,
                audioRecordings = context.audioRecordings,
                totalFrameCount = frameCount
            };
        }

        // --- Scanning ---

        private int ScanPrimaryEntries(List<ChunkEntry> entries, HashSet<ulong> annotationChunkIds, Core.Metadata meta,
            BuildContext context, List<(int frameIndex, List<Event> events)> eventIndex) {
            var frameIndexCounter = 0;

            for(var i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                if(entry.type == ChunkType.Metadata || annotationChunkIds.Contains(entry.id)) continue;

                if(entry.type == ChunkType.FrameBatch) {
                    if(entry.hasEvents) {
                        ExtractEvents(ReadBatch(entry, context), frameIndexCounter, eventIndex);
                    }

                    context.chunks.Add(CreateChunkInfo(i, entry.timestamp, entry.type, firstFrameIndex: frameIndexCounter,
                        durationSeconds: meta.framesPerSecond > 0 ? (float)entry.frameCount / meta.framesPerSecond : 0));
                    frameIndexCounter += entry.frameCount;
                }
                else if(entry.type == ChunkType.Audio) {
                    AddAudioChunkInfo(i, entry, context, timestampOffset: 0);
                }
            }

            return frameIndexCounter;
        }

        private int ScanAnnotationEntries(List<ChunkEntry> entries, HashSet<ulong> chunkIds, string annotationName,
            bool isVoiceover, float timestampOffset, int fps, BuildContext context, List<(int frameIndex, List<Event> events)> eventIndex = null) {
            var frameIndexCounter = 0;

            for(var i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                if(!chunkIds.Contains(entry.id) || entry.type == ChunkType.Metadata) continue;

                if(entry.type == ChunkType.FrameBatch) {
                    if(eventIndex != null && entry.hasEvents) {
                        ExtractEvents(ReadBatch(entry, context), frameIndexCounter, eventIndex);
                    }

                    context.chunks.Add(CreateChunkInfo(i, entry.timestamp + timestampOffset, entry.type,
                        isVoiceover: isVoiceover, annotationName: annotationName, firstFrameIndex: frameIndexCounter,
                        durationSeconds: fps > 0 ? (float)entry.frameCount / fps : 0));
                    frameIndexCounter += entry.frameCount;
                }
                else if(entry.type == ChunkType.Audio) {
                    AddAudioChunkInfo(i, entry, context, timestampOffset, isVoiceover, annotationName);
                }
            }

            return frameIndexCounter;
        }

        private void AddAudioChunkInfo(int entryIndex, ChunkEntry entry, BuildContext context,
            float timestampOffset, bool isVoiceover = false, string annotationName = null) {
            var isHeader = !context.audioHeaders.ContainsKey(entry.streamId);
            if(isHeader) {
                CacheAudioHeader(context.audioHeaders, entry.streamId, entry);
            }
            if(!isVoiceover) {
                RegisterAudioRecording(context.audioRecordings, entry.streamId, entry.timestamp + timestampOffset, entry.durationSeconds);
            }

            context.chunks.Add(CreateChunkInfo(entryIndex, entry.timestamp + timestampOffset, entry.type,
                isVoiceover: isVoiceover, annotationName: annotationName, audioStreamId: entry.streamId, isHeaderChunk: isHeader,
                durationSeconds: entry.durationSeconds));
        }

        // --- PlaybackChunkInfo construction ---

        private static PlaybackChunkInfo CreateChunkInfo(int globalIndexEntryIdx, float startTimestamp, ChunkType type,
            bool isVoiceover = false, string annotationName = null,
            int firstFrameIndex = -1, string audioStreamId = null, bool isHeaderChunk = false, float durationSeconds = 0) {
            return new PlaybackChunkInfo {
                globalIndexEntryIdx = globalIndexEntryIdx,
                startTimestamp = startTimestamp,
                type = type,
                isVoiceover = isVoiceover,
                annotationName = annotationName,
                firstFrameIndex = firstFrameIndex,
                audioStreamId = audioStreamId,
                isHeaderChunk = isHeaderChunk,
                durationSeconds = durationSeconds
            };
        }

        // --- FrameBatch I/O (only for event extraction) ---

        private FrameBatch ReadBatch(ChunkEntry entry, BuildContext context) {
            context.scanBuffer = readChunkBytesInto(context.scanBuffer, entry.offset, entry.size);
            return FrameBatch.GetRootAsFrameBatch(new ByteBuffer(context.scanBuffer));
        }

        private static void ExtractEvents(FrameBatch batch, int firstFrameIndex,
            List<(int frameIndex, List<Event> events)> eventIndex) {
            for(var i = 0; i < batch.FramesLength; i++) {
                var frame = batch.Frames(i);
                if(!frame.HasValue || frame.Value.EventsLength == 0) continue;
                var events = new List<Event>(frame.Value.EventsLength);
                for(var j = 0; j < frame.Value.EventsLength; j++) {
                    var evt = frame.Value.Events(j);
                    if(evt.HasValue) events.Add(FlatBufferDeserializer.ReadEventData(evt.Value));
                }

                if(events.Count > 0) eventIndex.Add((firstFrameIndex + i, events));
            }
        }

        // --- Audio I/O (only for header caching) ---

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
            BinaryRecordingParser.CollectAnnotationChunkIds(meta.Voiceovers, ids);
            BinaryRecordingParser.CollectAnnotationChunkIds(meta.BranchingRecordings, ids);
            return ids;
        }

        private static PlaybackTimeline FinalizeTimeline(List<PlaybackChunkInfo> timelineList) {
            timelineList.Sort((a, b) => a.startTimestamp.CompareTo(b.startTimestamp));
            return new PlaybackTimeline(timelineList.ToArray());
        }
    }
}
