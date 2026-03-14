using System;
using System.Threading;
using Concentus;
using UnityEngine;
using VRRecorder.Binary;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// Handles decoding of Opus/Ogg audio streams into PCM data.
    /// Manages its own ring buffer to feed Unity's AudioClip.Create callback.
    /// Accepts streamed chunks via PushChunk instead of expecting a full byte array.
    /// </summary>
    public class AudioDecoder : IDisposable {
        public const int sampleRate = 48000;
        public const int channels = 1;
        private static int pcmBufferSize => sampleRate * StreamingSettings.Instance.audioPcmBufferSeconds; 
        private const int maxOpusFrameSize = 2880; // 60ms at 48kHz
        private const int decodeThreadYieldMs = 20;
        private const int threadJoinTimeoutMs = 500;

        private IOpusDecoder decoder;
        private Concentus.Oggfile.OpusOggReadStream oggStream;
        private PushableStream dataStream;

        private float[] pcmBuffer;
        private int pcmWritePos;
        private int pcmReadPos;
        private int pcmCount;
        private readonly object decodeLock = new();

        public int PCMCount {
            get {
                lock(decodeLock) return pcmCount;
            }
        }

        public bool HasStartedPlayback { get; set; }
        public bool IsEof { get; private set; }

        private Thread decodeThread;
        private volatile bool isRunning;
        private float seekTime;

        public AudioDecoder(float seekTime) {
            pcmBuffer = new float[pcmBufferSize];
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
                decoder = OpusCodecFactory.CreateDecoder(sampleRate, channels);

                oggStream = new Concentus.Oggfile.OpusOggReadStream(decoder, dataStream);

                if(seekTime > 0f) {
                    var samplesToSkip = (int)(seekTime * sampleRate);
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
            catch(Exception e) {
                Debug.LogError($"[AudioDecoder] Failed to initialize Opus decoder: {e}");
                return;
            }

            while(isRunning) {
                var needsData = false;
                lock(decodeLock) {
                    needsData = pcmCount < pcmBufferSize / 2;
                }

                if(needsData && oggStream != null && !IsEof) {
                    DecodeAhead(sampleRate);
                }
                else {
                    Thread.Sleep(decodeThreadYieldMs);
                }
            }
        }

        public void OnAudioRead(float[] data) {
            if(!HasStartedPlayback) {
                Array.Clear(data, 0, data.Length);
                return;
            }

            lock(decodeLock) {
                for(var i = 0; i < data.Length; i++) {
                    if(pcmCount > 0) {
                        data[i] = pcmBuffer[pcmReadPos];
                        pcmReadPos = (pcmReadPos + 1) % pcmBufferSize;
                        pcmCount--;
                    }
                    else {
                        data[i] = 0;
                    }
                }
            }
        }

        private void DecodeAhead(int samplesToDecode) {
            if(oggStream == null) return;
            var decodedInThisPass = 0;
            while(isRunning && decodedInThisPass < samplesToDecode) {
                var hasSpace = false;
                lock(decodeLock) {
                    hasSpace = pcmCount < pcmBufferSize - maxOpusFrameSize;
                }

                if(!hasSpace) break;

                short[] samples;
                try {
                    samples = oggStream.DecodeNextPacket();
                }
                catch(Exception e) {
                    Debug.LogError(
                        $"[AudioDecoder] Exception on DecodeNextPacket! {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                    break;
                }

                if(samples == null) {
                    IsEof = true;
                    break;
                }

                lock(decodeLock) {
                    for(var i = 0; i < samples.Length && pcmCount < pcmBufferSize; i++) {
                        pcmBuffer[pcmWritePos] = samples[i] / (float)short.MaxValue;
                        pcmWritePos = (pcmWritePos + 1) % pcmBufferSize;
                        pcmCount++;
                    }
                }

                decodedInThisPass += samples.Length;
            }
        }

        public void Dispose() {
            isRunning = false;

            // Unblock any pending Read() calls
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