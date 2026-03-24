using System;
using System.Collections.Generic;
using Google.FlatBuffers;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Converts Core domain objects to FlatBuffers offsets.
    /// </summary>
    internal static class FlatBufferSerializer {
        [ThreadStatic] private static List<Offset<ObjectData>> ObjectOffsetBuffer;
        [ThreadStatic] private static List<Offset<EventData>> EventOffsetBuffer;
        
        /// <summary>
        /// Initial capacity for the object offset buffer. Most frames have less than 32 moving objects.
        /// </summary>
        private const int defaultObjectCapacity = 32;

        /// <summary>
        /// Initial capacity for the event offset buffer. Most frames have very few events.
        /// </summary>
        private const int defaultEventCapacity = 4;
        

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

            var voiceoverOffsets = CreateAnnotationOffsets(builder, data.Voiceovers);
            var voiceoversVector = voiceoverOffsets != null
                ? Metadata.CreateVoiceoversVector(builder, voiceoverOffsets) : default;
            var branchingRecordingOffsets = CreateAnnotationOffsets(builder, data.BranchingRecordings);
            var branchingRecordingsVector = branchingRecordingOffsets != null
                ? Metadata.CreateBranchingRecordingsVector(builder, branchingRecordingOffsets) : default;

            Metadata.StartMetadata(builder);
            Metadata.AddSavegameId(builder, savegameIdOffset);
            Metadata.AddFramesPerSecond(builder, data.framesPerSecond);
            Metadata.AddTotalFrameCount(builder, data.totalFrameCount);
            Metadata.AddClipLengthSeconds(builder, data.clipLengthInSeconds);
            Metadata.AddFirstFrameTimestamp(builder, data.firstFrameTimestamp);
            Metadata.AddLastFrameTimestamp(builder, data.lastFrameTimestamp);
            if(bookmarksVector.Value != 0) Metadata.AddBookmarks(builder, bookmarksVector);
            if(voiceoversVector.Value != 0) Metadata.AddVoiceovers(builder, voiceoversVector);
            if(branchingRecordingsVector.Value != 0) Metadata.AddBranchingRecordings(builder, branchingRecordingsVector);
            return Metadata.EndMetadata(builder);
        }

        private static Offset<Annotation>[] CreateAnnotationOffsets(FlatBufferBuilder builder, List<Core.Annotation> annotations) {
            if(annotations == null || annotations.Count == 0) return null;

            var offsets = new Offset<Annotation>[annotations.Count];
            for(var i = 0; i < annotations.Count; i++) {
                var a = annotations[i];
                var streamIdOffset = builder.CreateString(a.streamId ?? "");
                var chunkIdsVector = Annotation.CreateChunkIdsVector(builder, a.chunkIds.ToArray());
                offsets[i] = Annotation.CreateAnnotation(builder, a.timestamp, a.durationInSeconds,
                    streamIdOffset, chunkIdsVector);
            }

            return offsets;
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
                ObjectOffsetBuffer ??= new List<Offset<ObjectData>>(defaultObjectCapacity);
                ObjectOffsetBuffer.Clear();

                foreach(var objectKeyframe in frame.objects) {
                    ObjectOffsetBuffer.Add(CreateObjectData(builder, objectKeyframe));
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
                EventOffsetBuffer ??= new List<Offset<EventData>>(defaultEventCapacity);
                EventOffsetBuffer.Clear();

                foreach(var evt in frame.events) {
                    EventOffsetBuffer.Add(CreateEventData(builder, evt));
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

        private static Offset<HandData> CreateHandData(FlatBufferBuilder builder, Core.HandData hand) {
            var animation = StringToAnimationType(hand.animationName);
            HandData.StartHandData(builder);
            var posOffset = Vec3.CreateVec3(builder, hand.position.x, hand.position.y, hand.position.z);
            HandData.AddPosition(builder, posOffset);
            var rotOffset = Quat.CreateQuat(builder, hand.rotation.x, hand.rotation.y, hand.rotation.z, hand.rotation.w);
            HandData.AddRotation(builder, rotOffset);
            HandData.AddAnimation(builder, animation);
            return HandData.EndHandData(builder);
        }

        private static Offset<ObjectData> CreateObjectData(FlatBufferBuilder builder, ObjectKeyframe obj) {
            var transformIdOffset = builder.CreateString(obj.transformId);
            ObjectData.StartObjectData(builder);
            var posOffset = Vec3.CreateVec3(builder, obj.position.x, obj.position.y, obj.position.z);
            ObjectData.AddPosition(builder, posOffset);
            var rotOffset = Quat.CreateQuat(builder, obj.rotation.x, obj.rotation.y, obj.rotation.z, obj.rotation.w);
            ObjectData.AddRotation(builder, rotOffset);
            ObjectData.AddTransformId(builder, transformIdOffset);
            ObjectData.AddIsLocal(builder, obj.isLocal);
            return ObjectData.EndObjectData(builder);
        }

        private static Offset<EventData> CreateEventData(FlatBufferBuilder builder, Event evt) {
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

        internal static Offset<AudioChunk> CreateAudioChunk(FlatBufferBuilder builder, ArraySegment<byte> oggData,
            float timestamp, float durationSeconds, string streamId) {
            var dataOffset = AudioChunk.CreateDataVectorBlock(builder, oggData);
            var streamIdOffset = builder.CreateString(streamId ?? "");
            AudioChunk.StartAudioChunk(builder);
            AudioChunk.AddData(builder, dataOffset);
            AudioChunk.AddTimestamp(builder, timestamp);
            AudioChunk.AddDurationSeconds(builder, durationSeconds);
            AudioChunk.AddStreamId(builder, streamIdOffset);
            return AudioChunk.EndAudioChunk(builder);
        }

        internal static Offset<SavegameChunk> CreateSavegameChunk(FlatBufferBuilder builder, byte[] data, string savegameId) {
            var dataOffset = SavegameChunk.CreateDataVectorBlock(builder, data);
            var idOffset = builder.CreateString(savegameId ?? "");
            SavegameChunk.StartSavegameChunk(builder);
            SavegameChunk.AddData(builder, dataOffset);
            SavegameChunk.AddSavegameId(builder, idOffset);
            return SavegameChunk.EndSavegameChunk(builder);
        }

        internal static Offset<IndexTable> CreateIndexTable(FlatBufferBuilder builder, IReadOnlyList<ChunkEntry> entries) {
            // Pre-create string offsets (must be done before starting any table)
            var streamIdOffsets = new StringOffset[entries.Count];
            for(var i = 0; i < entries.Count; i++) {
                if(entries[i].streamId != null)
                    streamIdOffsets[i] = builder.CreateString(entries[i].streamId);
            }

            var entryOffsets = new Offset<IndexEntry>[entries.Count];
            for(var i = 0; i < entries.Count; i++) {
                var entry = entries[i];
                entryOffsets[i] = IndexEntry.CreateIndexEntry(builder, entry.id, entry.offset, entry.size, entry.type,
                    entry.timestamp, entry.frameCount, streamIdOffsets[i], entry.hasEvents, entry.durationSeconds);
            }

            var entriesVector = IndexTable.CreateEntriesVector(builder, entryOffsets);
            return IndexTable.CreateIndexTable(builder, entriesVector);
        }

        private static AnimationType StringToAnimationType(string animationName) {
            return animationName switch {
                "fist"  => AnimationType.Fist,
                "pinch" => AnimationType.Pinch,
                _       => AnimationType.Open
            };
        }
    }
}
