using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Google.FlatBuffers;
using UnityEngine;
using VRRecorder.Core;
using System.Text;

namespace VRRecorder.Binary {
    
    /// <summary>
    /// Serializes and deserializes MotionData to/from FlatBuffers binary format.
    /// Container format: Header (16 bytes) + Chunks + IndexTable.
    /// </summary>
    public static class BinaryRecordingSerializer {
        private const string FILE_IDENTIFIER = "VRRC";
        private const int VERSION = 1;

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
            
            if (data.Length < 16) throw new Exception("Invalid file size");
            var magic = Encoding.ASCII.GetString(data, 0, 4);
            if (magic != FILE_IDENTIFIER) throw new Exception("Invalid file identifier");
            long indexOffset = BitConverter.ToInt64(data, 8);
            
            var indexBuf = new ByteBuffer(data, (int)indexOffset);
            var indexTable = IndexTable.GetRootAsIndexTable(indexBuf);

            // Pass 1: Read metadata to collect annotation chunk IDs
            var annotationChunkIds = new HashSet<ulong>();
            for (int i = 0; i < indexTable.EntriesLength; i++) {
                var entryOpt = indexTable.Entries(i);
                if (!entryOpt.HasValue || entryOpt.Value.Type != ChunkType.Metadata) continue;
                
                var buf = new ByteBuffer(data, (int)entryOpt.Value.Offset);
                var meta = Metadata.GetRootAsMetadata(buf);
                ReadMetadata(meta, motionData);
                
                CollectAnnotationChunkIds(motionData.commentaries, annotationChunkIds);
                CollectAnnotationChunkIds(motionData.insertions, annotationChunkIds);
            }

            // Pass 2: Read data chunks, skipping those that belong to annotations
            for (int i = 0; i < indexTable.EntriesLength; i++) {
                var entryOpt = indexTable.Entries(i);
                if (!entryOpt.HasValue) continue;
                var entry = entryOpt.Value;
                
                if (entry.Type == ChunkType.Metadata) continue;
                if (annotationChunkIds.Contains(entry.Id)) continue;
                
                var buf = new ByteBuffer(data, (int)entry.Offset);
                switch (entry.Type) {
                    case ChunkType.Audio:
                        ReadAudioChunk(AudioChunk.GetRootAsAudioChunk(buf), motionData);
                        break;
                    case ChunkType.FrameBatch:
                        ReadFrameBatch(FrameBatch.GetRootAsFrameBatch(buf), motionData);
                        break;
                }
            }
            
            return motionData;
        }

        /// <summary>
        /// Extracts only the annotation's data (audio + frames) from the parent binary file
        /// using the chunk IDs stored in the annotation.
        /// </summary>
        public static MotionData DeserializeAnnotation(byte[] parentData, Core.Annotation annotation) {
            var motionData = new MotionData();
            if (annotation.chunkIds == null || annotation.chunkIds.Count == 0) return motionData;
            
            var targetIds = new HashSet<ulong>(annotation.chunkIds);
            
            if (parentData.Length < 16) throw new Exception("Invalid file size");
            long indexOffset = BitConverter.ToInt64(parentData, 8);
            
            var indexBuf = new ByteBuffer(parentData, (int)indexOffset);
            var indexTable = IndexTable.GetRootAsIndexTable(indexBuf);

            for (int i = 0; i < indexTable.EntriesLength; i++) {
                var entryOpt = indexTable.Entries(i);
                if (!entryOpt.HasValue) continue;
                var entry = entryOpt.Value;
                
                if (!targetIds.Contains(entry.Id)) continue;
                
                var buf = new ByteBuffer(parentData, (int)entry.Offset);
                switch (entry.Type) {
                    case ChunkType.Audio:
                        ReadAudioChunk(AudioChunk.GetRootAsAudioChunk(buf), motionData);
                        break;
                    case ChunkType.FrameBatch:
                        ReadFrameBatch(FrameBatch.GetRootAsFrameBatch(buf), motionData);
                        break;
                }
            }
            
            motionData.firstFrameTimestamp = annotation.timestamp;
            motionData.clipLengthInSeconds = annotation.durationInSeconds;
            motionData.framesPerSecond = 30;
            if (motionData.frames.Count > 0) {
                motionData.totalFrameCount = motionData.frames.Count;
                motionData.lastFrameTimestamp = motionData.frames.LastFrame().timestamp;
            }
            
            return motionData;
        }

        internal static void CollectAnnotationChunkIds(List<Core.Annotation> annotations, HashSet<ulong> target) {
            foreach (var a in annotations) {
                foreach (var id in a.chunkIds) {
                    target.Add(id);
                }
            }
        }

        internal static void ReadMetadata(Metadata meta, MotionData motionData) {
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
                    var annotation = new Core.Annotation {
                        timestamp = c.Value.Timestamp,
                        durationInSeconds = c.Value.DurationSeconds,
                        fileName = c.Value.FileName
                    };
                    for(int j=0; j<c.Value.ChunkIdsLength; j++) {
                        annotation.chunkIds.Add(c.Value.ChunkIds(j));
                    }
                    motionData.commentaries.Add(annotation);
                }
            }

            // Insertions
            for (int i = 0; i < meta.InsertionsLength; i++) {
                var ins = meta.Insertions(i);
                if (ins.HasValue) {
                    var annotation = new Core.Annotation {
                        timestamp = ins.Value.Timestamp,
                        durationInSeconds = ins.Value.DurationSeconds,
                        fileName = ins.Value.FileName
                    };
                    for(int j=0; j<ins.Value.ChunkIdsLength; j++) {
                        annotation.chunkIds.Add(ins.Value.ChunkIds(j));
                    }
                    motionData.insertions.Add(annotation);
                }
            }
        }

        internal static void ReadAudioChunk(AudioChunk audio, MotionData motionData) {
            var audioData = audio.GetDataArray();

            // Streaming writes produce multiple chunks per audio file.
            // Concatenate chunks with the same fileName to reconstruct the complete Ogg data.
            var existing = motionData.audioRecordings.Find(a => a.fileName == audio.FileName);
            if(existing != null) {
                // Append to existing entry
                var combined = new byte[existing.data.Length + audioData.Length];
                System.Buffer.BlockCopy(existing.data, 0, combined, 0, existing.data.Length);
                System.Buffer.BlockCopy(audioData, 0, combined, existing.data.Length, audioData.Length);
                existing.data = combined;
                // Update duration to the latest value (streaming encoder updates it as it goes)
                existing.durationInSeconds = audio.DurationSeconds;
            }
            else {
                motionData.audioRecordings.Add(new Core.AudioRecording {
                    timestamp = audio.Timestamp,
                    durationInSeconds = audio.DurationSeconds,
                    fileName = audio.FileName,
                    data = audioData
                });
            }
        }
        
        internal static void ReadFrameBatch(FrameBatch batch, MotionData motionData) {
            for (int i = 0; i < batch.FramesLength; i++) {
                var frame = batch.Frames(i);
                if (frame.HasValue) {
                    motionData.frames.Add(ReadFrame(frame.Value));
                }
            }
        }

        // Overload that takes an existing frame to populate (Pooling support)
        internal static void ReadFrameInto(Frame fbFrame, Core.Frame target) {
            target.timestamp = fbFrame.Timestamp;

            // Left hand
            if (fbFrame.LeftHand.HasValue) {
                if (target.leftHand == null) target.leftHand = new Core.HandData();
                ReadHandDataInto(fbFrame.LeftHand.Value, target.leftHand);
            } else {
                target.leftHand = null;
            }

            // Right hand
            if (fbFrame.RightHand.HasValue) {
                if (target.rightHand == null) target.rightHand = new Core.HandData();
                ReadHandDataInto(fbFrame.RightHand.Value, target.rightHand);
            } else {
                target.rightHand = null;
            }

            // Objects
            if (fbFrame.ObjectsLength > 0) {
                if (target.objects == null) target.objects = new List<Core.ObjectKeyframe>(fbFrame.ObjectsLength);
                else target.objects.Clear();
                
                // Note: Better pooling requires ObjectPool<ObjectKeyframe>
                // We will create new ones for simplicity or reuse existing if list is large enough?
                // For now, simpler list reuse.
                
                for (int i = 0; i < fbFrame.ObjectsLength; i++) {
                    var obj = fbFrame.Objects(i);
                    if (obj.HasValue) {
                        target.objects.Add(ReadObjectData(obj.Value));
                    }
                }
            } else {
                target.objects?.Clear();
            }

            // Events
            if (fbFrame.EventsLength > 0) {
                if (target.events == null) target.events = new List<Core.Event>(fbFrame.EventsLength);
                else target.events.Clear();
                
                for (int i = 0; i < fbFrame.EventsLength; i++) {
                    var evt = fbFrame.Events(i);
                    if (evt.HasValue) {
                        target.events.Add(ReadEventData(evt.Value));
                    }
                }
            } else {
                target.events?.Clear();
            }
        }

        internal static Core.Frame ReadFrame(Frame frame) {
            var result = new Core.Frame(); // Allocates
            ReadFrameInto(frame, result);
            return result;
        }

        internal static void ReadHandDataInto(HandData fbHand, Core.HandData target) {
            var pos = fbHand.Position ?? default(Vec3);
            var rot = fbHand.Rotation ?? default(Quat);
            
            target.position.Set(pos.X, pos.Y, pos.Z);
            target.rotation.Set(rot.X, rot.Y, rot.Z, rot.W);
            target.animationName = AnimationTypeToString(fbHand.Animation);
        }

        internal static Core.HandData ReadHandData(HandData hand) {
            var h = new Core.HandData();
            ReadHandDataInto(hand, h);
            return h;
        }

        internal static Core.ObjectKeyframe ReadObjectData(ObjectData obj) {
            var pos = obj.Position ?? default(Vec3);
            var rot = obj.Rotation ?? default(Quat);
            return new Core.ObjectKeyframe {
                transformId = obj.TransformId,
                position = new Vector3(pos.X, pos.Y, pos.Z),
                rotation = new Quaternion(rot.X, rot.Y, rot.Z, rot.W)
            };
        }

        internal static Core.Event ReadEventData(EventData evt) {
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

        #region Append Logic
        
        public static void AppendRecording(string targetFilePath, MotionData annotationData, AnnotationType type, string annotationName) {
            if (!File.Exists(targetFilePath)) throw new FileNotFoundException(targetFilePath);

            // 1. Read Existing State
            var indexEntries = ReadIndexTable(targetFilePath, out long originalIndexOffset);
            var existingMeta = ReadMetadataOnly(targetFilePath, indexEntries);
            if (existingMeta == null) existingMeta = new MotionData();

            // 2. Open File for Appending (old index table becomes an orphan)
            var stream = new FileStream(targetFilePath, FileMode.Open, FileAccess.ReadWrite);
            stream.Seek(0, SeekOrigin.End);

            // Remove Old Metadata from Index List
            indexEntries.RemoveAll(e => e.type == ChunkType.Metadata);

            using (var writer = new StreamingRecordingWriter(stream, indexEntries)) {
                int startIndexCount = writer.GetCurrentEntryCount();

                // 3. Write Annotation Content
                foreach(var audio in annotationData.audioRecordings) {
                    if(audio.data != null && audio.data.Length > 0) {
                        writer.AddAudioChunk(audio.data, audio.timestamp, audio.durationInSeconds, audio.fileName);
                    }
                }
                foreach(var frame in annotationData.frames) {
                    writer.AddFrame(frame);
                }
                
                writer.Flush();

                // 4. Collect New Chunk IDs
                var allEntries = writer.IndexEntries;
                var newChunkIds = new List<ulong>();
                for(int i = startIndexCount; i < allEntries.Count; i++) {
                    newChunkIds.Add(allEntries[i].id);
                }

                // 5. Create Annotation Entry
                var newAnnotation = new Core.Annotation {
                    timestamp = annotationData.firstFrameTimestamp,
                    durationInSeconds = annotationData.clipLengthInSeconds,
                    fileName = annotationName, 
                    chunkIds = newChunkIds
                };

                if (type == AnnotationType.Commentary) {
                    existingMeta.commentaries.Add(newAnnotation);
                } else {
                    existingMeta.insertions.Add(newAnnotation);
                }
                
                // 6. Write New Metadata
                writer.AddMetadata(existingMeta);
                
                // Writer Dispose will write NEW Index Table and patch Header
            }
        }

        public static void RemoveAnnotation(string filePath, string annotationName) {
            if (!File.Exists(filePath)) throw new FileNotFoundException(filePath);

            var indexEntries = ReadIndexTable(filePath, out long originalIndexOffset);
            var existingMeta = ReadMetadataOnly(filePath, indexEntries);
            if (existingMeta == null) return;

            // Collect chunk IDs owned by the annotation being removed
            var orphanedChunkIds = new HashSet<ulong>();
            foreach (var c in existingMeta.commentaries) {
                if (c.fileName == annotationName) {
                    foreach (var id in c.chunkIds) orphanedChunkIds.Add(id);
                }
            }
            foreach (var ins in existingMeta.insertions) {
                if (ins.fileName == annotationName) {
                    foreach (var id in ins.chunkIds) orphanedChunkIds.Add(id);
                }
            }

            bool removed = false;
            if (existingMeta.commentaries.RemoveAll(c => c.fileName == annotationName) > 0) removed = true;
            if (existingMeta.insertions.RemoveAll(i => i.fileName == annotationName) > 0) removed = true;

            if (!removed) return;

            // Remove old metadata AND orphaned annotation chunks from the index
            // (append-only: chunks remain in file but are no longer referenced)
            indexEntries.RemoveAll(e => e.type == ChunkType.Metadata);
            indexEntries.RemoveAll(e => orphanedChunkIds.Contains(e.id));

            var stream = new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite);
            stream.Seek(0, SeekOrigin.End);

            using (var writer = new StreamingRecordingWriter(stream, indexEntries)) {
                writer.AddMetadata(existingMeta);
                // Dispose writes new index table without orphaned entries
            }
        }
        
        public enum AnnotationType { Commentary, Insertion }

        public static List<(ulong id, ulong offset, uint size, ChunkType type)> ReadIndexTable(string filePath, out long indexOffset) {
            using var fs = File.OpenRead(filePath);
            var buffer = new byte[16];
            fs.Read(buffer, 0, 16);
            indexOffset = BitConverter.ToInt64(buffer, 8);
            
            var entries = new List<(ulong, ulong, uint, ChunkType)>();
            
            // Read Index
            var fileSize = new FileInfo(filePath).Length;
            int indexSize = (int)(fileSize - indexOffset); // Estimate
            if (indexSize <= 0) return entries;

            var indexBytes = new byte[indexSize];
            fs.Seek(indexOffset, SeekOrigin.Begin);
            fs.Read(indexBytes, 0, indexSize);
            
            var buf = new ByteBuffer(indexBytes);
            var table = IndexTable.GetRootAsIndexTable(buf);
            
            for(int i=0; i<table.EntriesLength; i++) {
                 var e = table.Entries(i);
                 if(e.HasValue) {
                     entries.Add((e.Value.Id, e.Value.Offset, e.Value.Size, e.Value.Type));
                 }
            }
            return entries;
        }

        public static MotionData ReadMetadataOnly(string filePath, List<(ulong id, ulong offset, uint size, ChunkType type)> entries) {
            // Find Metadata Entry
            var metaEntry = entries.FindLast(e => e.type == ChunkType.Metadata); // Last one wins
            if (metaEntry.offset == 0) return null;

            using var fs = File.OpenRead(filePath);
            var bytes = new byte[metaEntry.size];
            fs.Seek((long)metaEntry.offset, SeekOrigin.Begin);
            fs.Read(bytes, 0, (int)metaEntry.size);
            
            var buf = new ByteBuffer(bytes);
            var meta = Metadata.GetRootAsMetadata(buf);
            
            var md = new MotionData();
            ReadMetadata(meta, md);
            return md;
        }

        #endregion

        #region Helpers

        internal static string AnimationTypeToString(AnimationType type) {
            return type switch {
                AnimationType.Fist => "fist",
                AnimationType.Pinch => "pinch",
                _ => "open"
            };
        }

        #endregion
    }
}
