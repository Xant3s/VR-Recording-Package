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
            Debug.Log($"[AudioDecoder] Spawned background thread (AboveNormal) for seekTime={seekTime}. PCM buffer size: {PCM_BUFFER_SIZE}");
        }

        public void PushChunk(byte[] chunkBuffer, int length) {
            _dataStream?.PushChunk(chunkBuffer, length);
        }

        public void MarkComplete() {
            Debug.Log($"[AudioDecoder] MarkComplete called.");
            _dataStream?.Complete();
        }

        private void DecodeLoop() {
            Debug.Log($"[AudioDecoder] Thread started. Expected to block until headers arrive...");
            try {
                _decoder = OpusCodecFactory.CreateDecoder(SAMPLE_RATE, CHANNELS);
                
                // Use PushableStream by default, but let's check what Concentus expects
                _oggStream = new Concentus.Oggfile.OpusOggReadStream(_decoder, _dataStream);
                Debug.Log($"[AudioDecoder] OpusOggReadStream initialized successfully!");

                if (_seekTime > 0f) {
                    Debug.Log($"[AudioDecoder] Seeking stream, skipping {_seekTime}s of samples...");
                    int samplesToSkip = (int)(_seekTime * SAMPLE_RATE);
                    int skipped = 0;
                    while (skipped < samplesToSkip && _isRunning) {
                        // Will block if no data available yet
                        var samples = _oggStream.DecodeNextPacket();
                        if (samples == null) {
                            Debug.Log($"[AudioDecoder] Hit null packet during skipping.");
                            break;
                        }
                        skipped += samples.Length;
                    }
                    Debug.Log($"[AudioDecoder] Skipped {skipped} samples ({skipped/(float)SAMPLE_RATE}s). Resuming main decode loop.");
                }
            } catch (Exception e) {
                if (_isRunning) {
                    Debug.LogError($"[AudioDecoder] Decoder initialization failed! {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
                }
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

        private int _loggedSilenceFrames = 0;
        private int _onAudioReadCallCount = 0;
        public void OnAudioRead(float[] data) {
            if (_onAudioReadCallCount++ % 100 == 0) {
                Debug.Log($"[AudioDecoder] OnAudioRead called ({_onAudioReadCallCount}). Requested: {data.Length} samples. PCM Count: {_pcmCount}");
            }
            lock (_decodeLock) {
                for (int i = 0; i < data.Length; i++) {
                    if (_pcmCount > 0) {
                        data[i] = _pcmBuffer[_pcmReadPos];
                        _pcmReadPos = (_pcmReadPos + 1) % PCM_BUFFER_SIZE;
                        _pcmCount--;
                    } else {
                        // Only log underrun if we've actually started playback and should have data
                        if (HasStartedPlayback && _loggedSilenceFrames < 20) {
                            Debug.LogWarning($"[AudioDecoder] Buffer underrun at sample {i} - returning silence. (PCM Count: {_pcmCount}, IsRunning: {_isRunning}, Total: {_totalDecodedSamples})");
                            _loggedSilenceFrames++;
                        }
                        data[i] = 0; // Ensure explicit silence
                    }
                }
                if (_pcmCount > 0) _loggedSilenceFrames = 0;
            }
        }

        public void SkipSamples(int count) {
            if (count <= 0) return;
            lock (_decodeLock) {
                int toSkip = Math.Min(count, _pcmCount);
                if (toSkip > 0) {
                    _pcmReadPos = (_pcmReadPos + toSkip) % PCM_BUFFER_SIZE;
                    _pcmCount -= toSkip;
                    Debug.Log($"[AudioDecoder] Skipped {toSkip} samples to catch up with visual frame.");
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
                    if (!hasSpace && _onAudioReadCallCount % 100 == 0) Debug.Log($"[AudioDecoder] PCM buffer full ({_pcmCount}), waiting...");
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
                        Debug.Log("[AudioDecoder] DecodeNextPacket returned null - setting IsEOF and stopping decode.");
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
            if (decodedInThisPass > 0) {
                Debug.Log($"[AudioDecoder] Decoded {decodedInThisPass} samples. Total buffer: {_pcmCount}. Total overall: {_totalDecodedSamples}");
            }
        }

        public void Dispose() {
            _isRunning = false;
            Debug.Log("[AudioDecoder] Disposing decoder thread.");
            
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
