using System;
using System.Threading;
using Concentus;
using Unity.Profiling;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// Handles decoding of Opus/Ogg audio streams into PCM data.
    /// Manages its own ring buffer to feed Unity's AudioClip.Create callback.
    /// Accepts streamed chunks via PushChunk instead of expecting a full byte array.
    /// </summary>
    public class AudioDecoder : IDisposable {
        public const int channels = 1;
        internal static readonly ProfilerMarker DecodeAheadMarker = new("VRRec.AudioDecodeAhead");
        internal static readonly ProfilerMarker OnAudioReadMarker = new("VRRec.AudioOnRead");
        private readonly int pcmBufferSize;
        private readonly int maxOpusFrameSize;
        private const float fadeInDurationSeconds = 0.1f;
        private readonly int fadeInTotalSamples;
        private const int decodeThreadYieldMs = 20;
        private const int threadJoinTimeoutMs = 500;
        private IOpusDecoder decoder;
        private Concentus.Oggfile.OpusOggReadStream oggStream;
        private PushableStream dataStream;
        private readonly Thread decodeThread;
        private readonly float[] pcmBuffer;
        private readonly float seekTime;
        private volatile bool isRunning;
        private readonly object decodeLock = new();
        private int pcmWritePos;
        private int pcmReadPos;
        private int pcmCount;
        private int fadeInSamplesRemaining;
        private volatile bool hasDecodedData;

        private int underrunCount;
        /// <summary>
        /// Returns the number of samples that were empty (silence) since the last check.
        /// Resets the counter to 0.
        /// </summary>
        public int UnderrunCount => Interlocked.Exchange(ref underrunCount, 0);

        public int PCMCount {
            get {
                lock(decodeLock) return pcmCount;
            }
        }

        public bool HasStartedPlayback { get; set; }
        public bool IsEof { get; private set; }
        public int SampleRate { get; }


        public AudioDecoder(float seekTime, int sampleRate, int pcmBufferSeconds) {
            SampleRate = sampleRate;
            pcmBufferSize = sampleRate * pcmBufferSeconds;
            maxOpusFrameSize = (int)(0.060f * sampleRate);

            if(pcmBufferSize == 0) {
                Debug.LogError($"[AudioDecoder] PCM buffer size is 0! sampleRate={sampleRate} * pcmBufferSeconds={pcmBufferSeconds}. Audio will not work.");
            }

            pcmBuffer = new float[pcmBufferSize];
            fadeInTotalSamples = (int)(fadeInDurationSeconds * sampleRate);
            this.seekTime = seekTime;
            dataStream = new PushableStream();

            isRunning = true;

            decodeThread = new Thread(DecodeLoop) {
                IsBackground = true,
                Name = "AudioDecodeThread",
                Priority = System.Threading.ThreadPriority.AboveNormal
            };
            decodeThread.Start();
        }

        public void PushChunk(byte[] chunkBuffer, int length) {
            dataStream?.PushChunk(chunkBuffer, length);
        }

        public void MarkComplete() {
            dataStream?.Complete();
        }

        private void DecodeLoop() {
            try {
                decoder = OpusCodecFactory.CreateDecoder(SampleRate, channels);

                oggStream = new Concentus.Oggfile.OpusOggReadStream(decoder, dataStream);

                if(seekTime > 0f) {
                    var samplesToSkip = (int)(seekTime * SampleRate);
                    var skipped = 0;
                    while(skipped < samplesToSkip && isRunning) {
                        var samples = oggStream.DecodeNextPacket();
                        if(samples == null) {
                            break;
                        }

                        skipped += samples.Length;
                    }
                }
            }
            catch(ThreadAbortException) {
                // Expected during Unity shutdown/stop play mode
                return;
            }
            catch(Exception e) {
                Debug.LogError($"[AudioDecoder] Failed to initialize Opus decoder: {e}");
                return;
            }

            while(isRunning) {
                bool needsData;
                lock(decodeLock) {
                    needsData = pcmCount < pcmBufferSize / 2;
                }

                if(needsData && oggStream != null && !IsEof) {
                    DecodeAhead(SampleRate);
                }
                else {
                    Thread.Sleep(decodeThreadYieldMs);
                }
            }
        }

        public void OnAudioRead(float[] data) {
            using var _ = OnAudioReadMarker.Auto();
            if(!HasStartedPlayback) {
                Array.Clear(data, 0, data.Length);
                fadeInSamplesRemaining = fadeInTotalSamples;
                return;
            }

            lock(decodeLock) {
                for(var i = 0; i < data.Length; i++) {
                    if(pcmCount > 0) {
                        var sample = pcmBuffer[pcmReadPos];
                        
                        // Apply fade-in to eliminate seek blips
                        if(fadeInSamplesRemaining > 0) {
                            sample *= 1.0f - fadeInSamplesRemaining / (float)fadeInTotalSamples;
                            fadeInSamplesRemaining--;
                        }

                        data[i] = sample;
                        pcmReadPos = (pcmReadPos + 1) % pcmBufferSize;
                        pcmCount--;
                    }
                    else {
                        data[i] = 0;
                        if(hasDecodedData && !IsEof) underrunCount++;
                    }
                }
            }
        }

        private void DecodeAhead(int samplesToDecode) {
            if(oggStream == null) return;
            using var _ = DecodeAheadMarker.Auto();
            var decodedInThisPass = 0;
            var packetsInThisPass = 0;
            const int maxPacketsPerPass = 10; // ~200ms at 20ms/packet

            while(isRunning && decodedInThisPass < samplesToDecode && packetsInThisPass < maxPacketsPerPass) {
                bool hasSpace;
                lock(decodeLock) {
                    hasSpace = pcmCount < pcmBufferSize - maxOpusFrameSize;
                }

                if(!hasSpace) break;

                short[] samples;
                try {
                    samples = oggStream.DecodeNextPacket();
                }
                catch(ThreadAbortException) {
                    // Expected during Unity shutdown/stop play mode
                    break;
                }
                catch(Exception e) {
                    Debug.LogError($"[AudioDecoder] Exception on DecodeNextPacket! {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                    break;
                }

                if(samples == null) {
                    IsEof = true;
                    break;
                }

                packetsInThisPass++;

                lock(decodeLock) {
                    var gain = StreamingSettingsProvider.Settings.playbackGain;
                    for(var i = 0; i < samples.Length && pcmCount < pcmBufferSize; i++) {
                        pcmBuffer[pcmWritePos] = (samples[i] / (float)short.MaxValue) * gain;
                        pcmWritePos = (pcmWritePos + 1) % pcmBufferSize;
                        pcmCount++;
                    }
                }

                hasDecodedData = true;
                decodedInThisPass += samples.Length;
            }
        }

        public void Dispose() {
            isRunning = false;

            dataStream?.Complete();

            if(decodeThread != null && decodeThread.IsAlive) {
                decodeThread.Join(threadJoinTimeoutMs);
            }

            lock(decodeLock) {
                oggStream = null;
                dataStream?.Dispose();
                dataStream = null;
                decoder = null;
                pcmWritePos = 0;
                pcmReadPos = 0;
                pcmCount = 0;
            }
        }
    }
}