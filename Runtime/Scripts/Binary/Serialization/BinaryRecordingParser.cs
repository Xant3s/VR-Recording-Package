using System;
using System.Collections.Generic;
using Google.FlatBuffers;
using System.Text;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// File-level parser for the binary recording format.
    /// Container format: Header (16 bytes) + Chunks + IndexTable.
    /// </summary>
    public static class BinaryRecordingParser {
        public static Core.Metadata Deserialize(byte[] data) {
            var metadata = new Core.Metadata();
            var indexTable = ReadIndexTable(data);

            // Pass 1: Read metadata to collect annotation chunk IDs
            var annotationChunkIds = new HashSet<ulong>();
            ForEachEntry(data, indexTable, ChunkType.Metadata, (_, buf) => {
                ReadMetadata(Metadata.GetRootAsMetadata(buf), metadata);
                CollectAnnotationChunkIds(metadata.Voiceovers, annotationChunkIds);
                CollectAnnotationChunkIds(metadata.BranchingRecordings, annotationChunkIds);
            });

            // Pass 2: Read primary audio chunks (skip annotation-owned chunks)
            ForEachEntry(data, indexTable, ChunkType.Audio, (entry, buf) => {
                if(!annotationChunkIds.Contains(entry.Id))
                    ReadAudioChunk(AudioChunk.GetRootAsAudioChunk(buf), metadata);
            });

            return metadata;
        }

        /// <summary>
        /// Extracts only the annotation's audio data from the parent binary file
        /// using the chunk IDs stored in the annotation.
        /// </summary>
        public static Core.Metadata DeserializeAnnotation(byte[] parentData, Core.Annotation annotation) {
            var metadata = new Core.Metadata();
            if(annotation.chunkIds == null || annotation.chunkIds.Count == 0) return metadata;

            var targetIds = new HashSet<ulong>(annotation.chunkIds);
            var indexTable = ReadIndexTable(parentData);

            ForEachEntry(parentData, indexTable, ChunkType.Audio, (entry, buf) => {
                if(targetIds.Contains(entry.Id))
                    ReadAudioChunk(AudioChunk.GetRootAsAudioChunk(buf), metadata);
            });

            metadata.firstFrameTimestamp = annotation.timestamp;
            metadata.clipLengthInSeconds = annotation.durationInSeconds;
            metadata.framesPerSecond = RecordingConfiguration.framesPerSecond;

            return metadata;
        }

        internal static void ReadMetadata(Metadata meta, Core.Metadata metadata) {
            metadata.Reset();

            metadata.savegameId = meta.SavegameId;
            metadata.framesPerSecond = meta.FramesPerSecond;
            metadata.totalFrameCount = meta.TotalFrameCount;
            metadata.clipLengthInSeconds = meta.ClipLengthSeconds;
            metadata.firstFrameTimestamp = meta.FirstFrameTimestamp;
            metadata.lastFrameTimestamp = meta.LastFrameTimestamp;

            for(var i = 0; i < meta.BookmarksLength; i++) {
                var b = meta.Bookmarks(i);
                if(b.HasValue) {
                    metadata.bookmarks.Add(new Core.Bookmark { timestamp = b.Value.Timestamp });
                }
            }

            ReadAnnotations(meta.VoiceoversLength, meta.Voiceovers, metadata.Voiceovers);
            ReadAnnotations(meta.BranchingRecordingsLength, meta.BranchingRecordings, metadata.BranchingRecordings);
        }

        internal static void CollectAnnotationChunkIds(List<Core.Annotation> annotations, HashSet<ulong> target) {
            foreach(var a in annotations) {
                foreach(var id in a.chunkIds) {
                    target.Add(id);
                }
            }
        }

        private static void ReadAudioChunk(AudioChunk audio, Core.Metadata metadata) {
            var audioData = audio.GetDataArray();

            // Streaming writes produce multiple chunks per audio file.
            // Concatenate chunks with the same ID to reconstruct the complete Ogg data.
            var existing = metadata.audioRecordings.Find(a => a.streamId == audio.StreamId);
            if(existing != null) {
                var combined = new byte[existing.data.Length + audioData.Length];
                Buffer.BlockCopy(existing.data, 0, combined, 0, existing.data.Length);
                Buffer.BlockCopy(audioData, 0, combined, existing.data.Length, audioData.Length);
                existing.data = combined;
                existing.durationInSeconds = audio.DurationSeconds;
            }
            else {
                metadata.audioRecordings.Add(new Core.AudioRecording {
                    timestamp = audio.Timestamp,
                    durationInSeconds = audio.DurationSeconds,
                    streamId = audio.StreamId,
                    data = audioData
                });
            }
        }

        private static IndexTable ReadIndexTable(byte[] data) {
            if(data.Length < BinaryFormatConstants.headerSize) throw new Exception("Invalid file size");
            var magic = Encoding.ASCII.GetString(data, 0, BinaryFormatConstants.fileIdentifier.Length);
            if(magic != BinaryFormatConstants.fileIdentifier) throw new Exception("Invalid file identifier");
            var indexOffset = BitConverter.ToInt64(data, BinaryFormatConstants.indexPointerOffsetSize);
            return IndexTable.GetRootAsIndexTable(new ByteBuffer(data, (int)indexOffset));
        }

        private static void ForEachEntry(byte[] data, IndexTable indexTable, ChunkType type,
            Action<IndexEntry, ByteBuffer> action) {
            for(var i = 0; i < indexTable.EntriesLength; i++) {
                var entryOpt = indexTable.Entries(i);
                if(!entryOpt.HasValue || entryOpt.Value.Type != type) continue;
                var entry = entryOpt.Value;
                action(entry, new ByteBuffer(data, (int)entry.Offset));
            }
        }

        private static void ReadAnnotations(int length, Func<int, Annotation?> getter,
            List<Core.Annotation> target) {
            for(var i = 0; i < length; i++) {
                var entry = getter(i);
                if(!entry.HasValue) continue;

                var annotation = new Core.Annotation {
                    timestamp = entry.Value.Timestamp,
                    durationInSeconds = entry.Value.DurationSeconds,
                    streamId = entry.Value.StreamId
                };
                for(var j = 0; j < entry.Value.ChunkIdsLength; j++) {
                    annotation.chunkIds.Add(entry.Value.ChunkIds(j));
                }

                target.Add(annotation);
            }
        }
    }
}
