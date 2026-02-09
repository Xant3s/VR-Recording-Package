using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Google.FlatBuffers;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    public class VRRecordingWriter : IDisposable {
        private const string FILE_IDENTIFIER = "VRRC";
        private const int VERSION = 1;
        private const int TARGET_CHUNK_SIZE = 128 * 1024; // 128KB target for frame batches
        private const int FRAMES_PER_BATCH_LIMIT = 100;   // Hard limit for frames per batch

        private readonly BinaryWriter _writer;
        private readonly Stream _stream;
        private readonly long _headerPosition;
        
        // State
        private FlatBufferBuilder _currentBuilder;
        private List<Offset<Frame>> _currentBatchFrames;
        private ulong _idCounter = 1;
        private readonly List<(ulong id, ulong offset, uint size, ChunkType type)> _indexEntries;
        public IReadOnlyList<(ulong id, ulong offset, uint size, ChunkType type)> IndexEntries => _indexEntries;
        
        public VRRecordingWriter(Stream stream, bool append = false) {
            _stream = stream;
            _writer = new BinaryWriter(_stream);
            _indexEntries = new List<(ulong id, ulong offset, uint size, ChunkType type)>();
            
            // Initialize Builder
            _currentBuilder = new FlatBufferBuilder(TARGET_CHUNK_SIZE);
            _currentBatchFrames = new List<Offset<Frame>>();

            _headerPosition = 0; // standard header start
            
            if (!append) {
                // Write Header
                var magicBytes = Encoding.ASCII.GetBytes(FILE_IDENTIFIER);
                _writer.Write(magicBytes);
                _writer.Write(VERSION);
                _writer.Write((long)0); // Placeholder for Index Offset
            } else {
                 // In append mode, we assume the file pointer is at the end (or where we want to write)
                 // We don't write a header.
            }
        }

        public void LoadExistingIndex(List<(ulong id, ulong offset, uint size, ChunkType type)> entries) {
            _indexEntries.AddRange(entries);
            // Update offset counter to avoid ID collisions
            foreach(var e in entries) {
                if (e.id >= _idCounter) _idCounter = e.id + 1;
            }
        }

        public void AddMetadata(MotionData data) {
            // Use a separate builder for metadata to keep it clean
            var builder = new FlatBufferBuilder(1024);
            var metaOffset = CreateMetadata(builder, data);
            builder.Finish(metaOffset.Value); 
            
            WriteChunk(builder, ChunkType.Metadata);
        }

        public void AddAudio(Core.AudioRecording audio) {
            var builder = new FlatBufferBuilder(1024 * 1024); // 1MB initial for audio
            var audioOffset = CreateAudioChunk(builder, audio);
            builder.Finish(audioOffset.Value);
            
            WriteChunk(builder, ChunkType.Audio);
        }

        public void AddFrame(Core.Frame frame) {
             // 1. Serialize Frame to the current builder
             var frameOffset = CreateFrame(_currentBuilder, frame);
             _currentBatchFrames.Add(frameOffset);

             // 2. Check if batch is full
             // We use a simplified check: Frame count limit or Builder size heuristic
             // Note: Builder.Offset is the size of written data *so far*
             if (_currentBatchFrames.Count >= FRAMES_PER_BATCH_LIMIT || _currentBuilder.Offset >= TARGET_CHUNK_SIZE) {
                 FlushCurrentBatch();
             }
        }

        private void FlushCurrentBatch() {
            if (_currentBatchFrames.Count == 0) return;

            // Create Vector for frames
            var framesVector = FrameBatch.CreateFramesVector(_currentBuilder, _currentBatchFrames.ToArray());
            
            // Create Batch Table
            FrameBatch.StartFrameBatch(_currentBuilder);
            FrameBatch.AddFrames(_currentBuilder, framesVector);
            var batchRoot = FrameBatch.EndFrameBatch(_currentBuilder);
            
            // Finish Buffer
            _currentBuilder.Finish(batchRoot.Value);

            // Write to stream
            WriteChunk(_currentBuilder, ChunkType.FrameBatch);

            // Reset State for next batch
            // We clear the builder to reuse the buffer memory
            _currentBuilder.Clear(); 
            _currentBatchFrames.Clear();
        }

        private void WriteChunk(FlatBufferBuilder builder, ChunkType type) {
            byte[] chunkBytes = builder.SizedByteArray();
            long offset = _stream.Position;
            
            _writer.Write(chunkBytes);

            _indexEntries.Add((_idCounter++, (ulong)offset, (uint)chunkBytes.Length, type));
        }

        private void WriteIndexTable() {
             var builder = new FlatBufferBuilder(1024 + _indexEntries.Count * 32);
             var entryOffsets = new Offset<IndexEntry>[_indexEntries.Count];
             
             for(int i=0; i<_indexEntries.Count; i++) {
                 var e = _indexEntries[i];
                 entryOffsets[i] = IndexEntry.CreateIndexEntry(builder, e.id, e.offset, e.size, e.type);
             }
             
             var entriesVector = IndexTable.CreateEntriesVector(builder, entryOffsets);
             var indexOffset = IndexTable.CreateIndexTable(builder, entriesVector);
             builder.Finish(indexOffset.Value);
             
             var chunkBytes = builder.SizedByteArray();
             long finalIndexOffset = _stream.Position;
             _writer.Write(chunkBytes);

             // Patch Header
             long currentPos = _stream.Position;
             _stream.Position = _headerPosition + 8;
             _writer.Write((long)finalIndexOffset);
             _stream.Position = currentPos;
        }

        public void Flush() {
             FlushCurrentBatch();
        }

        public void Dispose() {
            // Ensure any pending frames are written
            if (_currentBatchFrames.Count > 0) {
                FlushCurrentBatch();
            }

            WriteIndexTable();
            
            // Note: We do NOT dispose the _stream here if it was passed in, 
            // but usually a Writer owns the stream if it created it.
            // In this specific design, we'll let the caller manage the stream lifecycle
            // OR we can close the writer which closes the stream.
            // Given usage (MemoryStream in Serialize), it's safe to flush/close writer.
            _writer.Flush();
            // _writer.Dispose(); // Optional: depending on ownership.
        }

        #region Serialization Helpers (Moved from BinaryRecordingSerializer)

        // These methods are identical to the ones in BinaryRecordingSerializer
        // but adapted to instance methods or kept static if passed builder.
        // For simplicity, I'm making them static helpers here copying logic.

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
                    var chunkIdsVector = Annotation.CreateChunkIdsVector(builder, c.chunkIds.ToArray());
                    annotationOffsets[i] = Annotation.CreateAnnotation(builder, c.timestamp, c.durationInSeconds, fnOffset, chunkIdsVector);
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
                    var chunkIdsVector = Annotation.CreateChunkIdsVector(builder, ins.chunkIds.ToArray());
                    annotationOffsets[i] = Annotation.CreateAnnotation(builder, ins.timestamp, ins.durationInSeconds, fnOffset, chunkIdsVector);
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

        private static AnimationType StringToAnimationType(string animationName) {
            return animationName switch {
                "fist" => AnimationType.Fist,
                "pinch" => AnimationType.Pinch,
                _ => AnimationType.Open
            };
        }
        #endregion
    }
}
