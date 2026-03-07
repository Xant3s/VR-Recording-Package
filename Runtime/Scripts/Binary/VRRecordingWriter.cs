using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Google.FlatBuffers;

namespace VRRecorder.Binary {
    public class VRRecordingWriter : IDisposable {
        [ThreadStatic] private static List<Offset<ObjectData>> ObjectOffsetBuffer;
        [ThreadStatic] private static List<Offset<EventData>> EventOffsetBuffer;

        private const int targetChunkSize = 128 * 1024; // 128KB target for frame batches
        private const int framesPerBatchLimit = 100; // Hard limit for frames per batch

        private readonly BinaryWriter writer;
        private readonly Stream stream;
        private readonly long headerPosition;

        // State
        private FlatBufferBuilder currentBuilder;
        private List<Offset<Frame>> currentBatchFrames;
        private ulong idCounter = 1;
        private readonly List<(ulong id, ulong offset, uint size, ChunkType type)> indexEntries;
        public IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> IndexEntries => indexEntries;

        public VRRecordingWriter(Stream stream, bool append = false) {
            this.stream = stream;
            writer = new BinaryWriter(this.stream);
            indexEntries = new List<(ulong id, ulong offset, uint size, ChunkType type)>();

            // Initialize Builder
            currentBuilder = new FlatBufferBuilder(targetChunkSize);
            currentBatchFrames = new List<Offset<Frame>>();

            headerPosition = 0; // standard header start

            if(!append) {
                // Write Header
                var magicBytes = Encoding.ASCII.GetBytes(BinaryFormatConstants.fileIdentifier);
                writer.Write(magicBytes);
                writer.Write(BinaryFormatConstants.version);
                writer.Write((long)0); // Placeholder for Index Offset
            }
        }

        private void FlushCurrentBatch() {
            if(currentBatchFrames.Count == 0) return;

            FrameBatch.StartFramesVector(currentBuilder, currentBatchFrames.Count);
            for(var i = currentBatchFrames.Count - 1; i >= 0; i--) {
                currentBuilder.AddOffset(currentBatchFrames[i].Value);
            }

            var framesVector = currentBuilder.EndVector();

            FrameBatch.StartFrameBatch(currentBuilder);
            FrameBatch.AddFrames(currentBuilder, framesVector);
            var batchRoot = FrameBatch.EndFrameBatch(currentBuilder);

            currentBuilder.Finish(batchRoot.Value);

            WriteChunk(currentBuilder, ChunkType.FrameBatch);

            currentBuilder.Clear();
            currentBatchFrames.Clear();
        }

        private void WriteChunk(FlatBufferBuilder builder, ChunkType type) {
            var chunkBytes = builder.SizedByteArray();
            var offset = stream.Position;

            writer.Write(chunkBytes);

            indexEntries.Add((idCounter++, (ulong)offset, (uint)chunkBytes.Length, type));
        }

        private void WriteIndexTable() {
            var builder = new FlatBufferBuilder(1024 + indexEntries.Count * 32);
            var entryOffsets = new Offset<IndexEntry>[indexEntries.Count];

            for(var i = 0; i < indexEntries.Count; i++) {
                var e = indexEntries[i];
                entryOffsets[i] = IndexEntry.CreateIndexEntry(builder, e.id, e.offset, e.size, e.type);
            }

            var entriesVector = IndexTable.CreateEntriesVector(builder, entryOffsets);
            var indexOffset = IndexTable.CreateIndexTable(builder, entriesVector);
            builder.Finish(indexOffset.Value);

            var chunkBytes = builder.SizedByteArray();
            var finalIndexOffset = stream.Position;
            writer.Write(chunkBytes);

            var currentPos = stream.Position;
            stream.Position = headerPosition + 8;
            writer.Write((long)finalIndexOffset);
            stream.Position = currentPos;
        }

        public void Dispose() {
            if(currentBatchFrames.Count > 0) {
                FlushCurrentBatch();
            }

            WriteIndexTable();
            writer.Flush();
        }

        #region Serialization Helpers

        internal static Offset<Metadata> CreateMetadata(FlatBufferBuilder builder, Core.Metadata data) {
            var savegameIdOffset = builder.CreateString(data.savegameId ?? "");

            // Bookmarks
            VectorOffset bookmarksVector = default;
            if(data.bookmarks != null && data.bookmarks.Count > 0) {
                var bookmarkOffsets = new Offset<Bookmark>[data.bookmarks.Count];
                for(var i = 0; i < data.bookmarks.Count; i++) {
                    bookmarkOffsets[i] = Bookmark.CreateBookmark(builder, data.bookmarks[i].timestamp);
                }

                bookmarksVector = Metadata.CreateBookmarksVector(builder, bookmarkOffsets);
            }

            // Commentaries
            VectorOffset commentariesVector = default;
            if(data.commentaries != null && data.commentaries.Count > 0) {
                var annotationOffsets = new Offset<Annotation>[data.commentaries.Count];
                for(var i = 0; i < data.commentaries.Count; i++) {
                    var c = data.commentaries[i];
                    var fnOffset = builder.CreateString(c.fileName ?? "");
                    var chunkIdsVector = Annotation.CreateChunkIdsVector(builder, c.chunkIds.ToArray());
                    annotationOffsets[i] = Annotation.CreateAnnotation(builder, c.timestamp, c.durationInSeconds,
                        fnOffset, chunkIdsVector);
                }

                commentariesVector = Metadata.CreateCommentariesVector(builder, annotationOffsets);
            }

            // Insertions
            VectorOffset insertionsVector = default;
            if(data.insertions != null && data.insertions.Count > 0) {
                var annotationOffsets = new Offset<Annotation>[data.insertions.Count];
                for(var i = 0; i < data.insertions.Count; i++) {
                    var ins = data.insertions[i];
                    var fnOffset = builder.CreateString(ins.fileName ?? "");
                    var chunkIdsVector = Annotation.CreateChunkIdsVector(builder, ins.chunkIds.ToArray());
                    annotationOffsets[i] = Annotation.CreateAnnotation(builder, ins.timestamp, ins.durationInSeconds,
                        fnOffset, chunkIdsVector);
                }

                insertionsVector = Metadata.CreateInsertionsVector(builder, annotationOffsets);
            }

            Metadata.StartMetadata(builder);
            Metadata.AddSavegameId(builder, savegameIdOffset);
            Metadata.AddFramesPerSecond(builder, data.framesPerSecond);
            Metadata.AddTotalFrameCount(builder, data.totalFrameCount);
            Metadata.AddClipLengthSeconds(builder, data.clipLengthInSeconds);
            Metadata.AddFirstFrameTimestamp(builder, data.firstFrameTimestamp);
            Metadata.AddLastFrameTimestamp(builder, data.lastFrameTimestamp);
            if(bookmarksVector.Value != 0) Metadata.AddBookmarks(builder, bookmarksVector);
            if(commentariesVector.Value != 0) Metadata.AddCommentaries(builder, commentariesVector);
            if(insertionsVector.Value != 0) Metadata.AddInsertions(builder, insertionsVector);
            return Metadata.EndMetadata(builder);
        }

        internal static Offset<Frame> CreateFrame(FlatBufferBuilder builder, Core.Frame frame) {
            // Left hand
            Offset<HandData>? leftHandOffset = null;
            if(frame.leftHand != null) {
                leftHandOffset = CreateHandData(builder, frame.leftHand.Value);
            }

            // Right hand
            Offset<HandData>? rightHandOffset = null;
            if(frame.rightHand != null) {
                rightHandOffset = CreateHandData(builder, frame.rightHand.Value);
            }

            // Objects
            VectorOffset objectsVector = default;
            if(frame.objects != null && frame.objects.Count > 0) {
                if(ObjectOffsetBuffer == null) ObjectOffsetBuffer = new List<Offset<ObjectData>>(32);
                ObjectOffsetBuffer.Clear();

                for(var i = 0; i < frame.objects.Count; i++) {
                    ObjectOffsetBuffer.Add(CreateObjectData(builder, frame.objects[i]));
                }

                Frame.StartObjectsVector(builder, ObjectOffsetBuffer.Count);
                for(var i = ObjectOffsetBuffer.Count - 1; i >= 0; i--) {
                    builder.AddOffset(ObjectOffsetBuffer[i].Value);
                }

                objectsVector = builder.EndVector();
            }

            // Events
            VectorOffset eventsVector = default;
            if(frame.events != null && frame.events.Count > 0) {
                if(EventOffsetBuffer == null) EventOffsetBuffer = new List<Offset<EventData>>(16);
                EventOffsetBuffer.Clear();

                for(var i = 0; i < frame.events.Count; i++) {
                    EventOffsetBuffer.Add(CreateEventData(builder, frame.events[i]));
                }

                Frame.StartEventsVector(builder, EventOffsetBuffer.Count);
                for(var i = EventOffsetBuffer.Count - 1; i >= 0; i--) {
                    builder.AddOffset(EventOffsetBuffer[i].Value);
                }

                eventsVector = builder.EndVector();
            }

            Frame.StartFrame(builder);
            Frame.AddTimestamp(builder, frame.timestamp);
            Frame.AddIsKeyframe(builder, frame.isKeyframe);
            if(leftHandOffset.HasValue) Frame.AddLeftHand(builder, leftHandOffset.Value);
            if(rightHandOffset.HasValue) Frame.AddRightHand(builder, rightHandOffset.Value);
            if(objectsVector.Value != 0) Frame.AddObjects(builder, objectsVector);
            if(eventsVector.Value != 0) Frame.AddEvents(builder, eventsVector);
            return Frame.EndFrame(builder);
        }

        internal static Offset<HandData> CreateHandData(FlatBufferBuilder builder, Core.HandData hand) {
            var animation = StringToAnimationType(hand.animationName);

            HandData.StartHandData(builder);
            var posOffset = Vec3.CreateVec3(builder, hand.position.x, hand.position.y, hand.position.z);
            HandData.AddPosition(builder, posOffset);
            var rotOffset =
                Quat.CreateQuat(builder, hand.rotation.x, hand.rotation.y, hand.rotation.z, hand.rotation.w);
            HandData.AddRotation(builder, rotOffset);
            HandData.AddAnimation(builder, animation);
            return HandData.EndHandData(builder);
        }

        internal static Offset<ObjectData> CreateObjectData(FlatBufferBuilder builder, Core.ObjectKeyframe obj) {
            var transformIdOffset = builder.CreateString(obj.transformId);

            ObjectData.StartObjectData(builder);
            var posOffset = Vec3.CreateVec3(builder, obj.position.x, obj.position.y, obj.position.z);
            ObjectData.AddPosition(builder, posOffset);
            var rotOffset = Quat.CreateQuat(builder, obj.rotation.x, obj.rotation.y, obj.rotation.z, obj.rotation.w);
            ObjectData.AddRotation(builder, rotOffset);
            ObjectData.AddTransformId(builder, transformIdOffset);
            return ObjectData.EndObjectData(builder);
        }

        internal static Offset<EventData> CreateEventData(FlatBufferBuilder builder, Core.Event evt) {
            var eventIdOffset = builder.CreateString(evt.eventID);

            VectorOffset parametersVector = default;
            if(evt.parameters != null && evt.parameters.Count > 0) {
                var paramStrings = new StringOffset[evt.parameters.Count];
                for(var i = 0; i < evt.parameters.Count; i++) {
                    paramStrings[i] = builder.CreateString(Convert.ToString(evt.parameters[i],
                        System.Globalization.CultureInfo.InvariantCulture) ?? "");
                }

                parametersVector = EventData.CreateParametersVector(builder, paramStrings);
            }

            EventData.StartEventData(builder);
            EventData.AddEventId(builder, eventIdOffset);
            if(parametersVector.Value != 0) EventData.AddParameters(builder, parametersVector);
            return EventData.EndEventData(builder);
        }

        internal static AnimationType StringToAnimationType(string animationName) {
            return animationName switch {
                "fist"  => AnimationType.Fist,
                "pinch" => AnimationType.Pinch,
                _       => AnimationType.Open
            };
        }

        #endregion
    }
}