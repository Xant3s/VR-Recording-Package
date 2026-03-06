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
            Debug.Log($"[SYNC] DecodeLoop: thread started, seekTime={_seekTime:F3}");
            try {
                _decoder = OpusCodecFactory.CreateDecoder(SAMPLE_RATE, CHANNELS);

                _oggStream = new Concentus.Oggfile.OpusOggReadStream(_decoder, _dataStream);
                Debug.Log($"[SYNC] DecodeLoop: OggReadStream created (header parsed), streamBytes={_dataStream.Position}");

                if (_seekTime > 0f) {
                    int samplesToSkip = (int)(_seekTime * SAMPLE_RATE);
                    int skipped = 0;
                    while (skipped < samplesToSkip && _isRunning) {
                        var samples = _oggStream.DecodeNextPacket();
                        if (samples == null) {
                            break;
                        }
                        skipped += samples.Length;
                    }
                    Debug.Log($"[SYNC] DecodeLoop: seek done, skipped {skipped} samples");
                }
            } catch (Exception e) {
                Debug.LogError($"[SYNC] DecodeLoop: EXCEPTION during init: {e}");
                return;
            }

            bool loggedFirstDecode = false;
            while (_isRunning) {
                bool needsData = false;
                lock (_decodeLock) {
                    needsData = _pcmCount < PCM_BUFFER_SIZE / 2;
                }

                if (needsData && _oggStream != null && !IsEOF) {
                    int before = _totalDecodedSamples;
                    DecodeAhead(SAMPLE_RATE);
                    if (!loggedFirstDecode && _totalDecodedSamples > 0) {
                        loggedFirstDecode = true;
                        Debug.Log($"[SYNC] DecodeLoop: first PCM decoded, total={_totalDecodedSamples}, pcmCount={PCMCount}");
                    }
                } else {
                    Thread.Sleep(20);
                }
            }
        }

        private bool _loggedFirstRealRead;
        private int _silentReadCount;
        private int _preStartReadCount;

        public void OnAudioRead(float[] data) {
            if (!HasStartedPlayback) {
                _preStartReadCount++;
                Array.Clear(data, 0, data.Length);
                return;
            }
            lock (_decodeLock) {
                int availableBefore = _pcmCount;
                for (int i = 0; i < data.Length; i++) {
                    if (_pcmCount > 0) {
                        data[i] = _pcmBuffer[_pcmReadPos];
                        _pcmReadPos = (_pcmReadPos + 1) % PCM_BUFFER_SIZE;
                        _pcmCount--;
                    } else {
                        data[i] = 0;
                    }
                }
                if (availableBefore > 0 && !_loggedFirstRealRead) {
                    _loggedFirstRealRead = true;
                    Debug.Log($"[SYNC] OnAudioRead: FIRST real data, requested={data.Length}, had={availableBefore}, preStartReads={_preStartReadCount}, silentReads={_silentReadCount}");
                } else if (availableBefore == 0) {
                    _silentReadCount++;
                    if (_silentReadCount <= 5 || _silentReadCount % 50 == 0) {
                        Debug.Log($"[SYNC] OnAudioRead: UNDERRUN #{_silentReadCount}, requested={data.Length}, pcm=0, isEOF={IsEOF}");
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
