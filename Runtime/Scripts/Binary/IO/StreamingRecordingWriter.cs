using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Google.FlatBuffers;
using Unity.Profiling;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Streaming binary recording writer using a producer-consumer pattern.
    /// The producer (main thread) serializes frames into pooled FlatBufferBuilders
    /// and queues them. The consumer (background thread) writes them to a FileStream.
    /// Supports both new recordings and append mode for annotations.
    /// </summary>
    public class StreamingRecordingWriter {
        internal static readonly ProfilerMarker FlushBatchMarker = new("VRRec.FlushBatch");
        internal static readonly ProfilerMarker WriteChunkMarker = new("VRRec.WriteChunk");

        private readonly FileStream fileStream;
        private readonly BinaryWriter binaryWriter;
        private readonly FrameBufferBuilderPool pool;
        private readonly BlockingCollection<WriteJob> jobQueue;
        private readonly List<ChunkEntry> allEntries;
        private readonly Task consumerTask;
        private readonly StreamingSettings settings;
        private readonly List<Offset<Frame>> currentBatchFrames = new();
        private FlatBufferBuilder currentBuilder;
        private ulong idCounter = 1;
        private bool disposed;
        private float currentBatchFirstTimestamp;
        private bool currentBatchHasEvents;

        public StreamingRecordingWriter(string filePath)
            : this(new FileStream(filePath, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite), null) {
        }

        public StreamingRecordingWriter(FileStream existingStream, List<ChunkEntry> existingEntries) {
            fileStream = existingStream;
            binaryWriter = new BinaryWriter(fileStream);

            if(existingEntries != null) {
                allEntries = new List<ChunkEntry>(existingEntries);
                foreach(var entry in existingEntries) {
                    if(entry.id >= idCounter) idCounter = entry.id + 1;
                }
            }
            else {
                allEntries = new List<ChunkEntry>();
                WriteHeader();
            }

            settings = StreamingSettingsProvider.Settings;
            pool = new FrameBufferBuilderPool(settings.writerPoolSize, settings.targetChunkSize);
            jobQueue = new BlockingCollection<WriteJob>(settings.writerPoolSize);
            currentBuilder = pool.Acquire();
            consumerTask = Task.Factory.StartNew(ConsumerLoop, TaskCreationOptions.LongRunning);
        }

        #region Producer API

        public string FilePath => fileStream.Name;
        public bool IsNewBatch => currentBatchFrames.Count == 0;

        public void AddFrame(Core.Frame frame) {
            currentBuilder ??= pool.Acquire();

            if(currentBatchFrames.Count == 0) {
                frame.isKeyframe = true;
                currentBatchFirstTimestamp = frame.timestamp;
                currentBatchHasEvents = false;
            }

            if(frame.events != null && frame.events.Count > 0)
                currentBatchHasEvents = true;

            var frameOffset = FlatBufferSerializer.CreateFrame(currentBuilder, frame);
            currentBatchFrames.Add(frameOffset);

            if(currentBatchFrames.Count >= settings.framesPerBatchLimit || currentBuilder.Offset >= settings.targetChunkSize) {
                FlushCurrentBatch();
            }
        }

        public void AddAudioChunk(ArraySegment<byte> oggData, float timestamp, float durationSeconds, string streamId) {
            if(jobQueue.IsAddingCompleted) return;
            var fbb = pool.Acquire();
            fbb.Finish(FlatBufferSerializer.CreateAudioChunk(fbb, oggData, timestamp, durationSeconds, streamId).Value);
            if(!jobQueue.TryAdd(new WriteJob(fbb, ChunkType.Audio,
                timestamp: timestamp, streamId: streamId, durationSeconds: durationSeconds), 1000)) {
                Debug.LogWarning("[StreamingRecordingWriter] Failed to add audio chunk to queue within 1s. Dropping chunk.");
                pool.Release(fbb);
            }
        }

        public void AddSavegameChunk(byte[] data, string savegameId) {
            if(jobQueue.IsAddingCompleted) return;
            var fbb = pool.Acquire();
            fbb.Finish(FlatBufferSerializer.CreateSavegameChunk(fbb, data, savegameId).Value);
            if(!jobQueue.TryAdd(new WriteJob(fbb, ChunkType.Savegame, streamId: savegameId), 1000)) {
                Debug.LogWarning("[StreamingRecordingWriter] Failed to add savegame chunk to queue within 1s.");
                pool.Release(fbb);
            }
        }

        public void AddMetadata(Core.Metadata data) {
            if(jobQueue.IsAddingCompleted) return;
            var fbb = pool.Acquire();
            fbb.Finish(FlatBufferSerializer.CreateMetadata(fbb, data).Value);
            if(!jobQueue.TryAdd(new WriteJob(fbb, ChunkType.Metadata), 1000)) {
                Debug.LogWarning("[StreamingRecordingWriter] Failed to add metadata to queue within 1s.");
                pool.Release(fbb);
            }
        }

        public async Task FlushAsync() {
            if(jobQueue.IsAddingCompleted) return;
            FlushCurrentBatch();
            var tcs = new TaskCompletionSource<bool>();
            if(!jobQueue.TryAdd(new WriteJob(tcs), 1000)) {
                Debug.LogWarning("[StreamingRecordingWriter] Failed to add sync job to queue within 1s. FlushAsync may not be complete.");
                tcs.SetResult(false);
            }
            await tcs.Task;
        }

        public int GetCurrentEntryCount() => allEntries.Count;
        public int WriteQueueDepth => jobQueue.Count;
        public int BuilderPoolMisses => pool.PoolMisses;

        public IReadOnlyList<ChunkEntry> GetAllIndexEntries() {
            return allEntries;
        }

        #endregion

        #region Consumer & IO

        private void ConsumerLoop() {
            try {
                foreach(var job in jobQueue.GetConsumingEnumerable()) {
                    if(job.IsSync) {
                        job.tcs.SetResult(true);
                    }
                    else {
                        WriteChunkFromBuilder(job);
                    }
                }
            }
            catch(System.Threading.ThreadAbortException) {
                // Expected during Unity shutdown/stop play mode
            }
            catch(Exception e) {
                Debug.LogError($"[StreamingRecordingWriter] Consumer loop error: {e}");
            }
            finally {
                FinalizeFile();
            }
        }

        private void FlushCurrentBatch() {
            if(currentBatchFrames.Count == 0) return;
            using var _ = FlushBatchMarker.Auto();

            FrameBatch.StartFramesVector(currentBuilder, currentBatchFrames.Count);
            for(var i = currentBatchFrames.Count - 1; i >= 0; i--) {
                currentBuilder.AddOffset(currentBatchFrames[i].Value);
            }

            var framesVector = currentBuilder.EndVector();

            FrameBatch.StartFrameBatch(currentBuilder);
            FrameBatch.AddFrames(currentBuilder, framesVector);
            currentBuilder.Finish(FrameBatch.EndFrameBatch(currentBuilder).Value);

            if(!jobQueue.TryAdd(new WriteJob(currentBuilder, ChunkType.FrameBatch,
                                    timestamp: currentBatchFirstTimestamp,
                                    frameCount: currentBatchFrames.Count,
                                    hasEvents: currentBatchHasEvents), 1000)) {
                Debug.LogWarning("[StreamingRecordingWriter] Failed to add a frame batch to the queue within 1s. Dropping frames.");
                pool.Release(currentBuilder);
            }
            currentBatchFrames.Clear();
            currentBuilder = null;
        }

        private void WriteChunkFromBuilder(WriteJob job) {
            using var _ = WriteChunkMarker.Auto();
            var buf = job.builder.DataBuffer;
            var start = buf.Position;
            var length = buf.Length - start;
            var seg = buf.ToArraySegment(start, length);
            var offset = fileStream.Position;
            binaryWriter.Write(seg.Array, seg.Offset, seg.Count);

            allEntries.Add(new ChunkEntry(idCounter++, (ulong)offset, (uint)length, job.type,
                timestamp: job.timestamp, frameCount: job.frameCount, streamId: job.streamId,
                hasEvents: job.hasEvents, durationSeconds: job.durationSeconds));
            pool.Release(job.builder);
        }

        private void WriteHeader() {
            binaryWriter.Write(Encoding.ASCII.GetBytes(BinaryFormatConstants.fileIdentifier));
            binaryWriter.Write(BinaryFormatConstants.version);
            binaryWriter.Write((long)0); // Placeholder for Index Offset
        }

        private void FinalizeFile() {
            try {
                const int estimatedBytesPerEntry = 64;
                var builder = new FlatBufferBuilder(1024 + allEntries.Count * estimatedBytesPerEntry);
                builder.Finish(FlatBufferSerializer.CreateIndexTable(builder, allEntries).Value);

                var indexBytes = builder.SizedByteArray();
                var indexLocation = fileStream.Position;
                binaryWriter.Write(indexBytes);
                fileStream.Position = BinaryFormatConstants.indexPointerOffsetSize;
                binaryWriter.Write(indexLocation);
                binaryWriter.Flush();
            }
            catch(Exception e) {
                Debug.LogError($"[StreamingRecordingWriter] Finalize error: {e}");
            }
        }

        #endregion

        #region Disposal

        private void InitiateShutdown() {
            if(disposed) return;
            disposed = true;
            if(currentBatchFrames.Count > 0) FlushCurrentBatch();
            else if(currentBuilder != null) pool.Release(currentBuilder);
            jobQueue.CompleteAdding();
        }

        public async Task DisposeAsync() {
            InitiateShutdown();
            await consumerTask.ConfigureAwait(false);
            await binaryWriter.DisposeAsync().ConfigureAwait(false);
            await fileStream.DisposeAsync().ConfigureAwait(false);
        }

        #endregion
    }
}
