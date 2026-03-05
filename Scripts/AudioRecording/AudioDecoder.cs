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
                Name = "AudioDecodeThread"
            };
            _decodeThread.Start();
        }

        public void PushChunk(byte[] chunkBuffer, int length) {
            _dataStream?.PushChunk(chunkBuffer, length);
        }

        private void DecodeLoop() {
            try {
                _decoder = OpusCodecFactory.CreateDecoder(SAMPLE_RATE, CHANNELS);
                
                // This will block until enough chunks are pushed to satisfy the Ogg headers.
                _oggStream = new Concentus.Oggfile.OpusOggReadStream(_decoder, _dataStream);

                if (_seekTime > 0f) {
                    int samplesToSkip = (int)(_seekTime * SAMPLE_RATE);
                    int skipped = 0;
                    while (skipped < samplesToSkip && _isRunning) {
                        // Will block if no data available yet
                        var samples = _oggStream.DecodeNextPacket();
                        if (samples == null) break;
                        skipped += samples.Length;
                    }
                }
            } catch (Exception e) {
                if (_isRunning) {
                    Debug.LogError($"[AudioDecoder] Decoder initialization failed: {e.Message}");
                }
                return;
            }

            while (_isRunning) {
                bool needsData = false;
                lock (_decodeLock) {
                    needsData = _pcmCount < PCM_BUFFER_SIZE / 2;
                }
                
                if (needsData && _oggStream != null) {
                    DecodeAhead(SAMPLE_RATE); // Decode roughly 1 second
                } else {
                    Thread.Sleep(20);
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
                        data[i] = 0f; // Silence if no data available
                    }
                }
            }
        }

        private void DecodeAhead(int samplesToDecode) {
            if (_oggStream == null) return;
            int decoded = 0;
            while (_isRunning && decoded < samplesToDecode) {
                bool hasSpace = false;
                lock (_decodeLock) {
                    // Max Opus packet is typically 2880 samples
                    hasSpace = _pcmCount < PCM_BUFFER_SIZE - 2880;
                }
                if (!hasSpace) break;

                short[] samples;
                try {
                    // This will block if we run out of streamed data until new chunks arrive
                    samples = _oggStream.DecodeNextPacket();
                } catch {
                    break;
                }
                if (samples == null) break;

                lock (_decodeLock) {
                    for (int i = 0; i < samples.Length && _pcmCount < PCM_BUFFER_SIZE; i++) {
                        _pcmBuffer[_pcmWritePos] = samples[i] / 32768f;
                        _pcmWritePos = (_pcmWritePos + 1) % PCM_BUFFER_SIZE;
                        _pcmCount++;
                    }
                }
                decoded += samples.Length;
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
