// Hand-written FlatBuffers serialization for VR Recording
// Based on generated code patterns from FlatBuffers compiler

using System;
using System.Collections.Generic;
using System.IO;
using Google.FlatBuffers;
using UnityEngine;
using VRRecorder.Core;

// Hand-written FlatBuffers serialization for VR Recording
// Based on generated code patterns from FlatBuffers compiler

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Google.FlatBuffers;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    
    /// <summary>
    /// Serializes and deserializes MotionData to/from FlatBuffers binary format.
    /// Implements container format: Header + Chunks + IndexTable.
    /// </summary>
    public static class BinaryRecordingSerializer {
        private const string FILE_IDENTIFIER = "VRRC";
        private const int VERSION = 1;
        private const int INITIAL_BUFFER_SIZE = 1024 * 1024; // 1MB initial
        private const int FRAMES_PER_BATCH = 100;

        #region Serialization (MotionData -> Binary)

        public static byte[] Serialize(MotionData motionData) {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            var indexEntries = new List<(ulong id, ulong offset, uint size, ChunkType type)>();
            ulong nextId = 1;

            // 1. Write Header (16 bytes)
            // Magic (4) + Version (4) + IndexOffset (8)
            var magicBytes = Encoding.ASCII.GetBytes(FILE_IDENTIFIER);
            writer.Write(magicBytes);
            writer.Write(VERSION);
            long indexOffsetPos = stream.Position;
            writer.Write((long)0); // Placeholder for Index Offset

            // 2. Write Metadata Chunk
            {
                var builder = new FlatBufferBuilder(1024);
                var metaOffset = CreateMetadata(builder, motionData);
                builder.Finish(metaOffset.Value); // Use Metadata as root for this chunk
                var chunkBytes = builder.SizedByteArray();
                
                long offset = (long)stream.Position;
                writer.Write(chunkBytes);
                
                indexEntries.Add((nextId++, (ulong)offset, (uint)chunkBytes.Length, ChunkType.Metadata));
            }

            // 3. Write Audio Chunks
            foreach (var audio in motionData.audioRecordings) {
                var builder = new FlatBufferBuilder(INITIAL_BUFFER_SIZE);
                var audioOffset = CreateAudioChunk(builder, audio);
                builder.Finish(audioOffset.Value); // Use AudioChunk as root
                var chunkBytes = builder.SizedByteArray();
                
                long offset = (long)stream.Position;
                writer.Write(chunkBytes);
                
                indexEntries.Add((nextId++, (ulong)offset, (uint)chunkBytes.Length, ChunkType.Audio));
            }

            // 4. Write Frame Batches
            for (int i = 0; i < motionData.frames.Count; i += FRAMES_PER_BATCH) {
                var count = Math.Min(FRAMES_PER_BATCH, motionData.frames.Count - i);
                var batchFrames = motionData.frames.GetRange(i, count);
                
                var builder = new FlatBufferBuilder(INITIAL_BUFFER_SIZE);
                var batchOffset = CreateFrameBatch(builder, batchFrames);
                builder.Finish(batchOffset.Value); // Use FrameBatch as root
                var chunkBytes = builder.SizedByteArray();

                long offset = (long)stream.Position;
                writer.Write(chunkBytes);

                indexEntries.Add((nextId++, (ulong)offset, (uint)chunkBytes.Length, ChunkType.FrameBatch));
            }

            // 5. Write Index Table
            long finalIndexOffset = stream.Position;
            {
                var builder = new FlatBufferBuilder(1024 + indexEntries.Count * 32);
                var entryOffsets = new Offset<IndexEntry>[indexEntries.Count];
                for(int i=0; i<indexEntries.Count; i++) {
                    var e = indexEntries[i];
                    entryOffsets[i] = IndexEntry.CreateIndexEntry(builder, e.id, e.offset, e.size, e.type);
                }
                var entriesVector = IndexTable.CreateEntriesVector(builder, entryOffsets);
                var indexOffset = IndexTable.CreateIndexTable(builder, entriesVector);
                builder.Finish(indexOffset.Value);
                
                var chunkBytes = builder.SizedByteArray();
                writer.Write(chunkBytes);
            }

            // 6. Patch Header
            stream.Position = indexOffsetPos;
            writer.Write((long)finalIndexOffset);

            return stream.ToArray();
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

        private static Offset<AudioChunk> CreateAudioChunk(FlatBufferBuilder builder, Core.AudioRecording audio) {
            var fileNameOffset = builder.CreateString(audio.fileName);
            
            VectorOffset dataOffset = default;
            if(audio.data != null && audio.data.Length > 0) {
                dataOffset = AudioChunk.CreateDataVector(builder, audio.data);
            }

            return AudioChunk.CreateAudioChunk(builder, dataOffset, audio.timestamp, audio.durationInSeconds, fileNameOffset);
        }

        private static Offset<FrameBatch> CreateFrameBatch(FlatBufferBuilder builder, List<Core.Frame> frames) {
            var frameOffsets = new Offset<Frame>[frames.Count];
            for (int i = 0; i < frames.Count; i++) {
                frameOffsets[i] = CreateFrame(builder, frames[i]);
            }
            var framesVector = FrameBatch.CreateFramesVector(builder, frameOffsets);
            
            FrameBatch.StartFrameBatch(builder);
            FrameBatch.AddFrames(builder, framesVector);
            return FrameBatch.EndFrameBatch(builder);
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

        #endregion

        #region Deserialization (Binary -> MotionData)

        public static MotionData Deserialize(byte[] data) {
            var motionData = new MotionData();
            
            // 1. Read Header
            if (data.Length < 16) throw new Exception("Invalid file size");
            var magic = Encoding.ASCII.GetString(data, 0, 4);
            if (magic != FILE_IDENTIFIER) throw new Exception("Invalid file identifier");
            // var version = BitConverter.ToInt32(data, 4); 
            long indexOffset = BitConverter.ToInt64(data, 8);
            
            // 2. Read Index Table
            var indexBuf = new ByteBuffer(data, (int)indexOffset);
            var indexTable = IndexTable.GetRootAsIndexTable(indexBuf);

            // 3. Iterate Entries
            for(int i = 0; i < indexTable.EntriesLength; i++) {
                var entryOpt = indexTable.Entries(i);
                if (!entryOpt.HasValue) continue;
                var entry = entryOpt.Value;
                
                var buf = new ByteBuffer(data, (int)entry.Offset);

                switch (entry.Type) {
                    case ChunkType.Metadata:
                        var meta = Metadata.GetRootAsMetadata(buf);
                        ReadMetadata(meta, motionData);
                        break;
                    case ChunkType.Audio:
                        var audio = AudioChunk.GetRootAsAudioChunk(buf);
                        ReadAudioChunk(audio, motionData);
                        break;
                    case ChunkType.FrameBatch:
                        var batch = FrameBatch.GetRootAsFrameBatch(buf);
                        ReadFrameBatch(batch, motionData);
                        break;
                }
            }
            
            return motionData;
        }

        private static void ReadMetadata(Metadata meta, MotionData motionData) {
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

        private static void ReadAudioChunk(AudioChunk audio, MotionData motionData) {
            var audioData = new byte[audio.DataLength];
            for(int j = 0; j < audio.DataLength; j++) {
                audioData[j] = audio.Data(j);
            }

            motionData.audioRecordings.Add(new Core.AudioRecording {
                timestamp = audio.Timestamp,
                durationInSeconds = audio.DurationSeconds,
                fileName = audio.FileName,
                data = audioData
            });
        }
        
        private static void ReadFrameBatch(FrameBatch batch, MotionData motionData) {
            for (int i = 0; i < batch.FramesLength; i++) {
                var frame = batch.Frames(i);
                if (frame.HasValue) {
                    motionData.frames.Add(ReadFrame(frame.Value));
                }
            }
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
