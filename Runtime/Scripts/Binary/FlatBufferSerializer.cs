using System;
using System.Collections.Generic;
using Google.FlatBuffers;

namespace VRRecorder.Binary {
    /// <summary>
    /// Pure-function serialization helpers: converts Core domain objects to FlatBuffers offsets.
    /// Used by both VRRecordingWriter and StreamingRecordingWriter.
    /// </summary>
    internal static class FlatBufferSerializer {
        [ThreadStatic] private static List<Offset<ObjectData>> ObjectOffsetBuffer;
        [ThreadStatic] private static List<Offset<EventData>> EventOffsetBuffer;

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
                    var streamIdOffset = builder.CreateString(c.streamId ?? "");
                    var chunkIdsVector = Annotation.CreateChunkIdsVector(builder, c.chunkIds.ToArray());
                    annotationOffsets[i] = Annotation.CreateAnnotation(builder, c.timestamp, c.durationInSeconds,
                        streamIdOffset, chunkIdsVector);
                }

                commentariesVector = Metadata.CreateCommentariesVector(builder, annotationOffsets);
            }

            // Insertions
            VectorOffset insertionsVector = default;
            if(data.insertions != null && data.insertions.Count > 0) {
                var annotationOffsets = new Offset<Annotation>[data.insertions.Count];
                for(var i = 0; i < data.insertions.Count; i++) {
                    var ins = data.insertions[i];
                    var streamIdOffset = builder.CreateString(ins.streamId ?? "");
                    var chunkIdsVector = Annotation.CreateChunkIdsVector(builder, ins.chunkIds.ToArray());
                    annotationOffsets[i] = Annotation.CreateAnnotation(builder, ins.timestamp, ins.durationInSeconds,
                        streamIdOffset, chunkIdsVector);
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
    }
}
