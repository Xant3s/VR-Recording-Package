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
            using var writer = new VRRecordingWriter(stream);

            // 1. Write Metadata
            writer.AddMetadata(motionData);

            // 2. Write Audio
            foreach (var audio in motionData.audioRecordings) {
                writer.AddAudio(audio);
            }

            // 3. Write Frames
            foreach (var frame in motionData.frames) {
                writer.AddFrame(frame);
            }

            // 4. Finish
            writer.Dispose();

            return stream.ToArray();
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
