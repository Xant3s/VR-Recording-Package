using System;
using System.Threading;
using Concentus;
using UnityEngine;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// Handles decoding of Opus/Ogg audio streams into PCM data.
    /// Manages its own ring buffer to feed Unity's AudioClip.Create callback.
    /// </summary>
    public class AudioDecoder : IDisposable {
        public const int SAMPLE_RATE = 48000;
        public const int CHANNELS = 1;
        private const int PCM_BUFFER_SIZE = SAMPLE_RATE * 10; // 10 seconds buffer
        
        private IOpusDecoder _decoder;
        private Concentus.Oggfile.OpusOggReadStream _oggStream;
        private System.IO.MemoryStream _dataStream;
        
        private float[] _pcmBuffer;
        private int _pcmWritePos;
        private int _pcmReadPos;
        private int _pcmCount;
        private readonly object _decodeLock = new();
        
        private Thread _decodeThread;
        private volatile bool _isRunning;

        public AudioDecoder(byte[] oggData, float seekTime) {
            _pcmBuffer = new float[PCM_BUFFER_SIZE];
            InitDecoder(oggData, seekTime);
            
            _isRunning = true;
            
            // Pre-fill buffer synchronously so AudioClip has immediate data to play
            DecodeAhead(SAMPLE_RATE * 2);
            
            _decodeThread = new Thread(DecodeLoop);
            _decodeThread.IsBackground = true;
            _decodeThread.Start();
        }

        /// <summary>
        /// Background thread loop that keeps the PCM buffer filled.
        /// </summary>
        private void DecodeLoop() {
            while (_isRunning) {
                bool needsData = false;
                lock (_decodeLock) {
                    needsData = _pcmCount < PCM_BUFFER_SIZE / 2;
                }
                
                if (needsData && _oggStream != null) {
                    DecodeAhead(SAMPLE_RATE); // Decode roughly 1 second in packets
                } else {
                    Thread.Sleep(20);
                }
            }
        }

        /// <summary>
        /// Callback for Unity's AudioClip.Create. Supplies decoded PCM float data.
        /// </summary>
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

        private void InitDecoder(byte[] oggData, float seekTime) {
            _decoder = OpusCodecFactory.CreateDecoder(SAMPLE_RATE, CHANNELS);
            _dataStream = new System.IO.MemoryStream(oggData);
            
            try {
                _oggStream = new Concentus.Oggfile.OpusOggReadStream(_decoder, _dataStream);
            } catch (Exception e) {
                Debug.LogError($"[AudioDecoder] Failed to create Ogg stream: {e.Message}");
                return;
            }

            if (seekTime > 0f) {
                int samplesToSkip = (int)(seekTime * SAMPLE_RATE);
                int skipped = 0;
                while (skipped < samplesToSkip && _oggStream.HasNextPacket) {
                    var samples = _oggStream.DecodeNextPacket();
                    if (samples == null) break;
                    skipped += samples.Length;
                }
            }
        }

        private void DecodeAhead(int samplesToDecode) {
            if (_oggStream == null) return;
            int decoded = 0;
            while (_isRunning && decoded < samplesToDecode && OggHasNextPacket()) {
                bool hasSpace = false;
                lock (_decodeLock) {
                    // Max Opus packet is typically 2880 samples
                    hasSpace = _pcmCount < PCM_BUFFER_SIZE - 2880;
                }
                if (!hasSpace) break;

                short[] samples;
                try {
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

        private bool OggHasNextPacket() {
            try {
                return _oggStream != null && _oggStream.HasNextPacket;
            } catch {
                return false;
            }
        }

        public void Dispose() {
            _isRunning = false;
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
