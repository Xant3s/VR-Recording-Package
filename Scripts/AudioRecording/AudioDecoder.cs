using System;
using System.Threading;
using Concentus;
using UnityEngine;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// Handles decoding of Opus/Ogg audio streams into PCM data.
    /// Manages its own ring buffer to feed Unity's AudioClip.Create callback.
    /// Accepts streamed chunks via PushChunk instead of expecting a full byte array.
    /// </summary>
    public class AudioDecoder : IDisposable {
        public const int SAMPLE_RATE = 48000;
        public const int CHANNELS = 1;
        private const int PCM_BUFFER_SIZE = SAMPLE_RATE * 10; // 10 seconds buffer
        
        private IOpusDecoder _decoder;
        private Concentus.Oggfile.OpusOggReadStream _oggStream;
        private PushableStream _dataStream;
        
        private float[] _pcmBuffer;
        private int _pcmWritePos;
        private int _pcmReadPos;
        private int _pcmCount;
        private readonly object _decodeLock = new();
        public int PCMCount { get { lock (_decodeLock) return _pcmCount; } }
        public bool HasStartedPlayback { get; set; }
        public bool IsEOF { get; private set; }
        
        private Thread _decodeThread;
        private volatile bool _isRunning;
        private float _seekTime;

        public AudioDecoder(float seekTime) {
            _pcmBuffer = new float[PCM_BUFFER_SIZE];
            _seekTime = seekTime;
            _dataStream = new PushableStream();
            
            _isRunning = true;
            
            _decodeThread = new Thread(DecodeLoop) {
                IsBackground = true,
                Name = "AudioDecodeThread",
                Priority = System.Threading.ThreadPriority.AboveNormal
            };
            _decodeThread.Start();
        }

        public void PushChunk(byte[] chunkBuffer, int length) {
            _dataStream?.PushChunk(chunkBuffer, length);
        }

        public void MarkComplete() {
            _dataStream?.Complete();
        }

        private void DecodeLoop() {
            try {
                _decoder = OpusCodecFactory.CreateDecoder(SAMPLE_RATE, CHANNELS);
                
                // Use PushableStream by default, but let's check what Concentus expects
                _oggStream = new Concentus.Oggfile.OpusOggReadStream(_decoder, _dataStream);

                if (_seekTime > 0f) {
                    int samplesToSkip = (int)(_seekTime * SAMPLE_RATE);
                    int skipped = 0;
                    while (skipped < samplesToSkip && _isRunning) {
                        // Will block if no data available yet
                        var samples = _oggStream.DecodeNextPacket();
                        if (samples == null) {
                            break;
                        }
                        skipped += samples.Length;
                    }
                }
            } catch (Exception) {
                return;
            }

            int loopCounter = 0;
            while (_isRunning) {
                bool needsData = false;
                lock (_decodeLock) {
                    needsData = _pcmCount < PCM_BUFFER_SIZE / 2;
                }
                
                if (needsData && _oggStream != null && !IsEOF) {
                    DecodeAhead(SAMPLE_RATE); // Decode roughly 1 second
                } else {
                    Thread.Sleep(20);
                }

                if (++loopCounter % 50 == 0) { // Log every ~1s if it's mostly sleeping or looping
                    lock (_decodeLock) {
                        if (_pcmCount < SAMPLE_RATE / 10 && _isRunning) {
                           // Debug.Log($"[AudioDecoder] Low buffer: {_pcmCount} samples available.");
                        }
                    }
                }
            }
        }

        public void OnAudioRead(float[] data) {
            lock (_decodeLock) {
                for (int i = 0; i < data.Length; i++) {
                    if (_pcmCount > 0) {
                        data[i] = _pcmBuffer[_pcmReadPos];
                        _pcmReadPos = (_pcmReadPos + 1) % PCM_BUFFER_SIZE;
                        _pcmCount--;
                    } else {
                        data[i] = 0; // Ensure explicit silence
                    }
                }
            }
        }

        public void SkipSamples(int count) {
            if (count <= 0) return;
            lock (_decodeLock) {
                int toSkip = Math.Min(count, _pcmCount);
                if (toSkip > 0) {
                    _pcmReadPos = (_pcmReadPos + toSkip) % PCM_BUFFER_SIZE;
                    _pcmCount -= toSkip;
                }
            }
        }

        private int _totalDecodedSamples = 0;
        private void DecodeAhead(int samplesToDecode) {
            if (_oggStream == null) return;
            int decodedInThisPass = 0;
            while (_isRunning && decodedInThisPass < samplesToDecode) {
                bool hasSpace = false;
                lock (_decodeLock) {
                    hasSpace = _pcmCount < PCM_BUFFER_SIZE - 2880;
                }
                if (!hasSpace) break;

                short[] samples;
                try {
                    samples = _oggStream.DecodeNextPacket();
                } catch (Exception e) {
                    Debug.LogError($"[AudioDecoder] Exception on DecodeNextPacket! {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                    break;
                }

                if (samples == null) {
                    if (!IsEOF) {
                        IsEOF = true;
                    }
                    break;
                }

                lock (_decodeLock) {
                    for (int i = 0; i < samples.Length && _pcmCount < PCM_BUFFER_SIZE; i++) {
                        _pcmBuffer[_pcmWritePos] = samples[i] / 32768f;
                        _pcmWritePos = (_pcmWritePos + 1) % PCM_BUFFER_SIZE;
                        _pcmCount++;
                    }
                }
                decodedInThisPass += samples.Length;
                _totalDecodedSamples += samples.Length;
            }
        }

        public void Dispose() {
            _isRunning = false;
            
            // Unblock any pending Read() calls
            _dataStream?.Complete();

            if (_decodeThread != null && _decodeThread.IsAlive) {
                _decodeThread.Join(500);
            }

            lock (_decodeLock) {
                _oggStream = null;
                _dataStream?.Dispose();
                _dataStream = null;
                _decoder = null;
                _pcmWritePos = 0;
                _pcmReadPos = 0;
                _pcmCount = 0;
            }
        }
    }
}
