// Hand-written FlatBuffers serialization for VR Recording
// Based on generated code patterns from FlatBuffers compiler

using System;
using System.Collections.Generic;
using System.IO;
using Google.FlatBuffers;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {


    /// <summary>
    /// Serializes and deserializes MotionData to/from FlatBuffers binary format.
    /// Simplified implementation - loads entire file into memory (streaming in Phase 3).
    /// </summary>
    public static class BinaryRecordingSerializer {
        private const string FILE_IDENTIFIER = "VRRC";
        private const int INITIAL_BUFFER_SIZE = 1024 * 1024; // 1MB initial

        #region Serialization (MotionData -> Binary)

        public static byte[] Serialize(MotionData motionData) {
            var builder = new FlatBufferBuilder(INITIAL_BUFFER_SIZE);

            // Build frames
            var frameOffsets = new Offset<Frame>[motionData.frames.Count];
            for (int i = 0; i < motionData.frames.Count; i++) {
                frameOffsets[i] = CreateFrame(builder, motionData.frames[i]);
            }
            var framesVector = Recording.CreateFramesVector(builder, frameOffsets);

            // Build audio recordings
            var audioOffsets = new Offset<AudioChunk>[motionData.audioRecordings.Count];
            for (int i = 0; i < motionData.audioRecordings.Count; i++) {
                audioOffsets[i] = CreateAudioChunk(builder, motionData.audioRecordings[i]);
            }
            var audioVector = Recording.CreateAudioRecordingsVector(builder, audioOffsets);

            // Build metadata
            var metadataOffset = CreateMetadata(builder, motionData);

            // Build recording
            Recording.StartRecording(builder);
            Recording.AddMetadata(builder, metadataOffset);
            Recording.AddFrames(builder, framesVector);
            Recording.AddAudioRecordings(builder, audioVector);
            var recordingOffset = Recording.EndRecording(builder);

            builder.Finish(recordingOffset.Value, FILE_IDENTIFIER);
            return builder.SizedByteArray();
        }

        private static Offset<Frame> CreateFrame(FlatBufferBuilder builder, Core.Frame frame) {
            // Left hand
            Offset<HandData>? leftHandOffset = null;
            if (frame.leftHand != null) {
                leftHandOffset = CreateHandData(builder, frame.leftHand);
            }

            // Right hand
            Offset<HandData>? rightHandOffset = null;
            if (frame.rightHand != null) {
                rightHandOffset = CreateHandData(builder, frame.rightHand);
            }

            // Objects
            VectorOffset objectsVector = default;
            if (frame.objects != null && frame.objects.Count > 0) {
                var objectOffsets = new Offset<ObjectData>[frame.objects.Count];
                for (int i = 0; i < frame.objects.Count; i++) {
                    objectOffsets[i] = CreateObjectData(builder, frame.objects[i]);
                }
                objectsVector = Frame.CreateObjectsVector(builder, objectOffsets);
            }

            // Events
            VectorOffset eventsVector = default;
            if (frame.events != null && frame.events.Count > 0) {
                var eventOffsets = new Offset<EventData>[frame.events.Count];
                for (int i = 0; i < frame.events.Count; i++) {
                    eventOffsets[i] = CreateEventData(builder, frame.events[i]);
                }
                eventsVector = Frame.CreateEventsVector(builder, eventOffsets);
            }

            Frame.StartFrame(builder);
            Frame.AddTimestamp(builder, frame.timestamp);
            if (leftHandOffset.HasValue) Frame.AddLeftHand(builder, leftHandOffset.Value);
            if (rightHandOffset.HasValue) Frame.AddRightHand(builder, rightHandOffset.Value);
            if (objectsVector.Value != 0) Frame.AddObjects(builder, objectsVector);
            if (eventsVector.Value != 0) Frame.AddEvents(builder, eventsVector);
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

        private static Offset<ObjectData> CreateObjectData(FlatBufferBuilder builder, Core.ObjectKeyframe obj) {
            var transformIdOffset = builder.CreateString(obj.transformId);
            
            ObjectData.StartObjectData(builder);
            var posOffset = Vec3.CreateVec3(builder, obj.position.x, obj.position.y, obj.position.z);
            ObjectData.AddPosition(builder, posOffset);
            var rotOffset = Quat.CreateQuat(builder, obj.rotation.x, obj.rotation.y, obj.rotation.z, obj.rotation.w);
            ObjectData.AddRotation(builder, rotOffset);
            ObjectData.AddTransformId(builder, transformIdOffset);
            return ObjectData.EndObjectData(builder);
        }


        private static Offset<EventData> CreateEventData(FlatBufferBuilder builder, Core.Event evt) {
            var eventIdOffset = builder.CreateString(evt.eventID);

            VectorOffset parametersVector = default;
            if (evt.parameters != null && evt.parameters.Count > 0) {
                var paramStrings = new StringOffset[evt.parameters.Count];
                for (int i = 0; i < evt.parameters.Count; i++) {
                    paramStrings[i] = builder.CreateString(evt.parameters[i]?.ToString() ?? "");
                }
                parametersVector = EventData.CreateParametersVector(builder, paramStrings);
            }

            EventData.StartEventData(builder);
            EventData.AddEventId(builder, eventIdOffset);
            if (parametersVector.Value != 0) EventData.AddParameters(builder, parametersVector);
            return EventData.EndEventData(builder);
        }

        private static Offset<AudioChunk> CreateAudioChunk(FlatBufferBuilder builder, Core.AudioRecording audio) {
            var fileNameOffset = builder.CreateString(audio.fileName);
            
            VectorOffset dataOffset = default;
            if(audio.data != null && audio.data.Length > 0) {
                dataOffset = AudioChunk.CreateDataVector(builder, audio.data);
            }

            return AudioChunk.CreateAudioChunk(builder, dataOffset, audio.timestamp, audio.durationInSeconds, fileNameOffset);
        }

        private static Offset<Metadata> CreateMetadata(FlatBufferBuilder builder, MotionData data) {
            var savegameIdOffset = builder.CreateString(data.savegameId ?? "");

            // Bookmarks
            VectorOffset bookmarksVector = default;
            if (data.bookmarks != null && data.bookmarks.Count > 0) {
                var bookmarkOffsets = new Offset<Bookmark>[data.bookmarks.Count];
                for (int i = 0; i < data.bookmarks.Count; i++) {
                    bookmarkOffsets[i] = Bookmark.CreateBookmark(builder, data.bookmarks[i].timestamp);
                }
                bookmarksVector = Metadata.CreateBookmarksVector(builder, bookmarkOffsets);
            }

            // Commentaries
            VectorOffset commentariesVector = default;
            if (data.commentaries != null && data.commentaries.Count > 0) {
                var annotationOffsets = new Offset<Annotation>[data.commentaries.Count];
                for (int i = 0; i < data.commentaries.Count; i++) {
                    var c = data.commentaries[i];
                    var fnOffset = builder.CreateString(c.fileName ?? "");
                    annotationOffsets[i] = Annotation.CreateAnnotation(builder, c.timestamp, c.durationInSeconds, fnOffset);
                }
                commentariesVector = Metadata.CreateCommentariesVector(builder, annotationOffsets);
            }

            // Insertions
            VectorOffset insertionsVector = default;
            if (data.insertions != null && data.insertions.Count > 0) {
                var annotationOffsets = new Offset<Annotation>[data.insertions.Count];
                for (int i = 0; i < data.insertions.Count; i++) {
                    var ins = data.insertions[i];
                    var fnOffset = builder.CreateString(ins.fileName ?? "");
                    annotationOffsets[i] = Annotation.CreateAnnotation(builder, ins.timestamp, ins.durationInSeconds, fnOffset);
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
            if (bookmarksVector.Value != 0) Metadata.AddBookmarks(builder, bookmarksVector);
            if (commentariesVector.Value != 0) Metadata.AddCommentaries(builder, commentariesVector);
            if (insertionsVector.Value != 0) Metadata.AddInsertions(builder, insertionsVector);
            return Metadata.EndMetadata(builder);
        }

        #endregion

        #region Deserialization (Binary -> MotionData)

        public static MotionData Deserialize(byte[] data) {
            var buffer = new ByteBuffer(data);
            var recording = Recording.GetRootAsRecording(buffer);

            var motionData = new MotionData();

            // Read metadata
            if (recording.Metadata.HasValue) {
                var meta = recording.Metadata.Value;
                motionData.savegameId = meta.SavegameId;
                motionData.framesPerSecond = meta.FramesPerSecond;
                motionData.totalFrameCount = meta.TotalFrameCount;
                motionData.clipLengthInSeconds = meta.ClipLengthSeconds;
                motionData.firstFrameTimestamp = meta.FirstFrameTimestamp;
                motionData.lastFrameTimestamp = meta.LastFrameTimestamp;

                // Bookmarks
                for (int i = 0; i < meta.BookmarksLength; i++) {
                    var b = meta.Bookmarks(i);
                    if (b.HasValue) {
                        motionData.bookmarks.Add(new Core.Bookmark { timestamp = b.Value.Timestamp });
                    }
                }

                // Commentaries
                for (int i = 0; i < meta.CommentariesLength; i++) {
                    var c = meta.Commentaries(i);
                    if (c.HasValue) {
                        motionData.commentaries.Add(new Core.Annotation {
                            timestamp = c.Value.Timestamp,
                            durationInSeconds = c.Value.DurationSeconds,
                            fileName = c.Value.FileName
                        });
                    }
                }

                // Insertions
                for (int i = 0; i < meta.InsertionsLength; i++) {
                    var ins = meta.Insertions(i);
                    if (ins.HasValue) {
                        motionData.insertions.Add(new Core.Annotation {
                            timestamp = ins.Value.Timestamp,
                            durationInSeconds = ins.Value.DurationSeconds,
                            fileName = ins.Value.FileName
                        });
                    }
                }
            }

            // Read frames
            motionData.frames = new List<Core.Frame>(recording.FramesLength);
            for (int i = 0; i < recording.FramesLength; i++) {
                var frame = recording.Frames(i);
                if (frame.HasValue) {
                    motionData.frames.Add(ReadFrame(frame.Value));
                }
            }

            // Read audio recordings
            for (int i = 0; i < recording.AudioRecordingsLength; i++) {
                var audio = recording.AudioRecordings(i);
                if (audio.HasValue) {
                    var audioData = new byte[audio.Value.DataLength];
                    // Copy data from FlatBuffer (GetArray or similar)
                    // Note: FlatBuffers returns ArraySegment/etc. depending on version.
                    // safe way: copying manually or using generic GetArray
                    // But generated class usually has `GetDataBytes()` or similar if it's [ubyte].
                    // Let's use loop for safety if specific accessor isn't known, or use `offset` access.
                    // Actually, generated code usually has `Data(int j)` accessor.
                    // Better: `audio.Value.GetDataBytes()` might exist if we generated it that way.
                    // If not, manual copy:
                    for(int j = 0; j < audio.Value.DataLength; j++) {
                        audioData[j] = audio.Value.Data(j);
                    }

                    motionData.audioRecordings.Add(new Core.AudioRecording {
                        timestamp = audio.Value.Timestamp,
                        durationInSeconds = audio.Value.DurationSeconds,
                        fileName = audio.Value.FileName,
                        data = audioData
                    });
                }
            }

            return motionData;
        }

        private static Core.Frame ReadFrame(Frame frame) {
            var result = new Core.Frame {
                timestamp = frame.Timestamp
            };

            // Left hand
            if (frame.LeftHand.HasValue) {
                result.leftHand = ReadHandData(frame.LeftHand.Value);
            }

            // Right hand
            if (frame.RightHand.HasValue) {
                result.rightHand = ReadHandData(frame.RightHand.Value);
            }

            // Objects
            if (frame.ObjectsLength > 0) {
                result.objects = new List<Core.ObjectKeyframe>(frame.ObjectsLength);
                for (int i = 0; i < frame.ObjectsLength; i++) {
                    var obj = frame.Objects(i);
                    if (obj.HasValue) {
                        result.objects.Add(ReadObjectData(obj.Value));
                    }
                }
            }

            // Events
            if (frame.EventsLength > 0) {
                result.events = new List<Core.Event>(frame.EventsLength);
                for (int i = 0; i < frame.EventsLength; i++) {
                    var evt = frame.Events(i);
                    if (evt.HasValue) {
                        result.events.Add(ReadEventData(evt.Value));
                    }
                }
            }

            return result;
        }

        private static Core.HandData ReadHandData(HandData hand) {
            var pos = hand.Position ?? default(Vec3);
            var rot = hand.Rotation ?? default(Quat);
            return new Core.HandData {
                position = new Vector3(pos.X, pos.Y, pos.Z),
                rotation = new Quaternion(rot.X, rot.Y, rot.Z, rot.W),
                animationName = AnimationTypeToString(hand.Animation)
            };
        }

        private static Core.ObjectKeyframe ReadObjectData(ObjectData obj) {
            var pos = obj.Position ?? default(Vec3);
            var rot = obj.Rotation ?? default(Quat);
            return new Core.ObjectKeyframe {
                transformId = obj.TransformId,
                position = new Vector3(pos.X, pos.Y, pos.Z),
                rotation = new Quaternion(rot.X, rot.Y, rot.Z, rot.W)
            };
        }

        private static Core.Event ReadEventData(EventData evt) {
            var result = new Core.Event {
                eventID = evt.EventId,
                parameters = new List<object>()
            };

            for (int i = 0; i < evt.ParametersLength; i++) {
                result.parameters.Add(evt.Parameters(i));
            }

            return result;
        }

        #endregion

        #region Helpers

        private static AnimationType StringToAnimationType(string animationName) {
            return animationName switch {
                "fist" => AnimationType.Fist,
                "pinch" => AnimationType.Pinch,
                _ => AnimationType.Open
            };
        }

        private static string AnimationTypeToString(AnimationType type) {
            return type switch {
                AnimationType.Fist => "fist",
                AnimationType.Pinch => "pinch",
                _ => "open"
            };
        }

        #endregion
    }
}
