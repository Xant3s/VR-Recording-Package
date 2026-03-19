using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using Concentus;
using Concentus.Enums;
using Concentus.Oggfile;
using Unity.Profiling;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Binary {
    /// <summary>
    /// Live Ogg Opus encoder that streams encoded audio to disk via a StreamingRecordingWriter.
    /// Periodically flushes accumulated Ogg bytes as AudioChunk entries.
    /// On deserialization, chunks with the same streamId are concatenated to reconstruct
    /// the complete Ogg file.
    /// </summary>
    public class StreamingAudioEncoder : IDisposable {
        internal static readonly ProfilerMarker AudioEncodeMarker = new("VRRec.AudioEncode");
        private readonly StreamingRecordingWriter writer;
        private OpusOggWriteStream oggWriter;
        private readonly MemoryStream oggStream;
        private readonly BlockingCollection<AudioFrame> frameQueue;
        private readonly int sampleRate;
        private readonly int channels;
        private readonly string streamId;
        private readonly float timestamp;
        private int totalSamplesEncoded;
        private bool finished;
        private float lastFlushDuration;
        private float[] residualBuffer;
        private int residualCount;

        private readonly struct AudioFrame {
            public readonly float[] samples;
            public readonly int count;
            public AudioFrame(float[] samples, int count) {
                this.samples = samples;
                this.count = count;
            }
        }

        public float TotalDurationSeconds { get; private set; }
        public int SampleRate => sampleRate;
        
        /// <summary>
        /// Task that completes when the background encode loop (including Ogg finalization) is done.
        /// </summary>
        public Task CompletionTask { get; }

        public StreamingAudioEncoder(StreamingRecordingWriter writer, int sampleRate, int channels, float timestamp, string streamId) {
            this.writer = writer;
            this.sampleRate = sampleRate;
            this.channels = channels;
            this.timestamp = timestamp;
            this.streamId = streamId;

            oggStream = new MemoryStream();
            totalSamplesEncoded = 0;
            finished = false;
            residualBuffer = new float[sampleRate / StreamingSettingsProvider.Settings.audioOpusFramesPerSecond * channels];
            residualCount = 0;

            frameQueue = new BlockingCollection<AudioFrame>();
            CompletionTask = Task.Factory.StartNew(EncodeLoop, System.Threading.CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        /// <summary>
        /// Encode incoming audio samples. Call from the mic callback (main thread).
        /// Rents a buffer, copies samples, and enqueues to the background thread to avoid allocations and hitching.
        /// </summary>
        public void EncodeSamples(float[] samples, int count) {
            if(finished || samples == null || count <= 0) return;

            var rentedArray = ArrayPool<float>.Shared.Rent(count);
            Array.Copy(samples, rentedArray, count);
            frameQueue.Add(new AudioFrame(rentedArray, count));
        }

        private void EncodeLoop() {
            try {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var encoder = OpusCodecFactory.CreateEncoder(sampleRate, channels, OpusApplication.OPUS_APPLICATION_VOIP);
                encoder.Bitrate = StreamingSettingsProvider.Settings.audioBitrate;
                
                var protectedStream = new NonClosingStreamWrapper(oggStream);
                oggWriter = new OpusOggWriteStream(encoder, protectedStream);
                var initMs = sw.Elapsed.TotalMilliseconds;

                var encodeFrameCount = 0;
                foreach(var frame in frameQueue.GetConsumingEnumerable()) {
                    EncodeFrame(frame);
                }

                FlushResidual();
                oggWriter?.Finish();
                var length = (int)oggStream.Position;
                if(length > 0) {
                    var segment = new ArraySegment<byte>(oggStream.GetBuffer(), 0, length);
                    var chunkStart = timestamp + lastFlushDuration;
                    writer.AddAudioChunk(segment, chunkStart, TotalDurationSeconds, streamId);
                }

                sw.Stop();
                Debug.Log($"[Perf] StreamingAudioEncoder finished — Init: {initMs:F1}ms, " +
                          $"Frames encoded: {encodeFrameCount}, Duration: {TotalDurationSeconds:F1}s, " +
                          $"Output: {length / 1024}KB, Total time: {sw.Elapsed.TotalMilliseconds:F1}ms");
            }
            catch(Exception e) {
                Debug.LogError($"[StreamingAudioEncoder] Encoding error: {e}");
            }
            finally {
                oggStream?.Dispose();
                frameQueue?.Dispose();
            }
        }

        private void EncodeFrame(AudioFrame frame) {
            using var _ = AudioEncodeMarker.Auto();

            var frameSize = sampleRate / StreamingSettingsProvider.Settings.audioOpusFramesPerSecond;
            var samplesPerFrame = frameSize * channels;
            var shortBuffer = ArrayPool<short>.Shared.Rent(samplesPerFrame);

            try {
                var count = frame.count;
                var samples = frame.samples;
                var samplesProcessed = 0;

                while(samplesProcessed < count) {
                    var spaceInResidual = residualBuffer.Length - residualCount;
                    var toCopy = Math.Min(spaceInResidual, count - samplesProcessed);

                    Array.Copy(samples, samplesProcessed, residualBuffer, residualCount, toCopy);
                    residualCount += toCopy;
                    samplesProcessed += toCopy;

                    if(residualCount == residualBuffer.Length) {
                        for(var i = 0; i < residualCount; i++) {
                            shortBuffer[i] = (short)(Mathf.Clamp(residualBuffer[i], -1f, 1f) * short.MaxValue);
                        }
                        oggWriter.WriteSamples(shortBuffer, 0, frameSize);
                        totalSamplesEncoded += frameSize * channels;
                        residualCount = 0;
                    }
                }
            }
            finally {
                ArrayPool<short>.Shared.Return(shortBuffer);
                ArrayPool<float>.Shared.Return(frame.samples);
            }

            TotalDurationSeconds = (float)totalSamplesEncoded / sampleRate / channels;

            // Periodically flush to disk
            if(oggStream.Position >= StreamingSettingsProvider.Settings.audioFlushThresholdBytes) {
                FlushToWriter();
            }
        }

        /// <summary>
        /// Signal the encoder to stop accepting samples and finalize on its background thread.
        /// Non-blocking — use CompletionTask to await completion.
        /// </summary>
        public void BeginFinish() {
            if(finished) return;
            finished = true;
            frameQueue.CompleteAdding();
        }

        public void Dispose() {
            BeginFinish();
        }

        private void FlushToWriter() {
            var length = (int)oggStream.Position;
            if(length <= 0) return;

            var segment = new ArraySegment<byte>(oggStream.GetBuffer(), 0, length);
            var chunkStart = timestamp + lastFlushDuration;
            writer.AddAudioChunk(segment, chunkStart, TotalDurationSeconds, streamId);

            oggStream.SetLength(0);
            oggStream.Position = 0;
            lastFlushDuration = TotalDurationSeconds;
        }

        private void FlushResidual() {
            if(residualCount <= 0) return;

            var frameSize = sampleRate / StreamingSettingsProvider.Settings.audioOpusFramesPerSecond;
            var shortBuffer = ArrayPool<short>.Shared.Rent(residualBuffer.Length);
            try {
                for(var i = 0; i < residualCount; i++) {
                    shortBuffer[i] = (short)(Mathf.Clamp(residualBuffer[i], -1f, 1f) * short.MaxValue);
                }
                for(var i = residualCount; i < residualBuffer.Length; i++) {
                    shortBuffer[i] = 0;
                }
                oggWriter.WriteSamples(shortBuffer, 0, frameSize);
                totalSamplesEncoded += residualCount;
            }
            finally {
                ArrayPool<short>.Shared.Return(shortBuffer);
            }
        }

        /// <summary>
        /// Simple wrapper that prevents the underlying stream from being closed or disposed.
        /// Useful when a third-party library (like Concentus) insists on closing our MemoryStream.
        /// </summary>
        private class NonClosingStreamWrapper : Stream {
            private readonly Stream baseStream;
            public NonClosingStreamWrapper(Stream baseStream) => this.baseStream = baseStream;

            public override bool CanRead => baseStream.CanRead;
            public override bool CanSeek => baseStream.CanSeek;
            public override bool CanWrite => baseStream.CanWrite;
            public override long Length => baseStream.Length;
            public override long Position { get => baseStream.Position; set => baseStream.Position = value; }

            public override void Flush() => baseStream.Flush();
            public override int Read(byte[] buffer, int offset, int count) => baseStream.Read(buffer, offset, count);
            public override long Seek(long offset, SeekOrigin origin) => baseStream.Seek(offset, origin);
            public override void SetLength(long value) => baseStream.SetLength(value);
            public override void Write(byte[] buffer, int offset, int count) => baseStream.Write(buffer, offset, count);

            // The core fix: ignore Close and Dispose
            public override void Close() { }
            protected override void Dispose(bool disposing) { }
        }
    }
}