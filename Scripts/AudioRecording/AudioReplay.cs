using Core;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Binary;
using Concentus.Structs;
using Concentus.Enums;
using System;
using System.Collections.Generic;
using Concentus;
using VRRecorder.Utils;
using Metadata = VRRecorder.Core.Metadata;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// Audio playback for streaming replay.
    /// Decodes Opus/Ogg audio from streaming data and feeds it to a Unity AudioSource.
    /// Uses AudioClip.Create with PCMReaderCallback for streaming decode.
    /// </summary>
    public class AudioReplay : Player {
        [SerializeField] private AudioSource audioSource;

        private const int SAMPLE_RATE = 48000;
        private const int CHANNELS = 1;

        private IOpusDecoder _decoder;
        private Core.AudioRecording _currentAudioRecording;
        private AudioClip _clip;
        private float _seekTime;
        private bool _isPlaying;

        // Decode state
        private Concentus.Oggfile.OpusOggReadStream _oggStream;
        private System.IO.MemoryStream _dataStream;
        private int _totalSamplesWritten;
        private float _clipDuration;
        private readonly object _decodeLock = new();

        // Ring buffer for decoded PCM samples
        private float[] _pcmBuffer;
        private int _pcmWritePos;
        private int _pcmReadPos;
        private int _pcmCount;
        private const int PCM_BUFFER_SIZE = SAMPLE_RATE * 10; // 10 seconds buffer

        private ReplayManager _replayManager;

        private void Awake() {
            if (audioSource == null) {
                audioSource = GetComponent<AudioSource>();
            }
            _pcmBuffer = new float[PCM_BUFFER_SIZE];
            _replayManager = FindObjectOfType<ReplayManager>();
        }

        public override void StartReplay(Metadata metadata) {
            if (metadata?.audioRecordings == null || metadata.audioRecordings.Count == 0) return;
            var seekTime = _replayManager != null ? _replayManager.ReplayTimeInSeconds : 0f;
            PlayAudioRecording(metadata.audioRecordings[0], seekTime, true);
        }

        public override void Pause() {
            if (audioSource != null && audioSource.isPlaying) {
                audioSource.Pause();
            }
            _isPlaying = false;
        }

        /// <summary>
        /// Mute/unmute the audio source without destroying the decoder.
        /// Used to keep the primary decoder advancing during commentary playback.
        /// </summary>
        public void SetMuted(bool muted) {
            if (audioSource != null) {
                audioSource.mute = muted;
            }
        }

        public override void StopReplay() {
            _isPlaying = false;
            if (audioSource != null) {
                audioSource.Stop();
                audioSource.clip = null;
            }
            CleanupDecoder();
            _currentAudioRecording = null;
        }

        /// <summary>
        /// Start playing audio from the given AudioRecording, optionally seeking.
        /// </summary>
        public void PlayAudioRecording(Core.AudioRecording recording, float seekTime, bool play) {
            if (recording == null || recording.data == null || recording.data.Length == 0) return;

            StopReplay();
            _currentAudioRecording = recording;
            _seekTime = seekTime;
            _clipDuration = recording.durationInSeconds;

            InitDecoder(recording.data, seekTime);

            // Pre-decode some samples
            DecodeAhead(SAMPLE_RATE * 2); // 2 seconds

            // Create streaming AudioClip
            _clip = AudioClip.Create(
                "StreamingAudio",
                (int)(_clipDuration * SAMPLE_RATE),
                CHANNELS,
                SAMPLE_RATE,
                true, // stream
                OnAudioRead
            );

            audioSource.clip = _clip;
            audioSource.loop = false;

            if (play) {
                audioSource.Play();
                _isPlaying = true;
            }
        }

        /// <summary>
        /// Seek audio to a specific time.
        /// </summary>
        public void JumpToTime(float timeInSeconds, Metadata metadata, bool play) {
            if (metadata?.audioRecordings == null || metadata.audioRecordings.Count == 0) {
                StopReplay();
                return;
            }

            // Find which audio recording covers this time
            Core.AudioRecording targetRecording = null;
            foreach (var audio in metadata.audioRecordings) {
                float audioEnd = audio.timestamp + audio.durationInSeconds;
                if (timeInSeconds >= audio.timestamp && timeInSeconds < audioEnd) {
                    targetRecording = audio;
                    break;
                }
            }

            if (targetRecording == null || targetRecording.data == null || targetRecording.data.Length == 0) {
                StopReplay();
                return;
            }

            float seekIntoRecording = timeInSeconds - targetRecording.timestamp;
            PlayAudioRecording(targetRecording, seekIntoRecording, play);
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping, Func<int, VRRecorder.Core.Frame?> getFrame) {
            var motionData = _replayManager?.GetMotionData();
            if (motionData == null) return;
            var targetTime = MotionDataUtils.GetTimestampForIndex(motionData, targetFrameIndex);
            JumpToTime(targetTime, motionData, GlobalStateMachine.Instance.IsPlaying);
        }

        private void Update() {
            if (!_isPlaying || _currentAudioRecording == null) return;

            // Keep decoding ahead
            lock (_decodeLock) {
                if (_pcmCount < PCM_BUFFER_SIZE / 2) {
                    DecodeAhead(SAMPLE_RATE); // Decode 1 second ahead
                }
            }
        }

        /// <summary>
        /// Called by Unity on the audio thread to fill the buffer.
        /// </summary>
        private void OnAudioRead(float[] data) {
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
            CleanupDecoder();

            _decoder = OpusCodecFactory.CreateDecoder(SAMPLE_RATE, CHANNELS);
            _dataStream = new System.IO.MemoryStream(oggData);
            
            try {
                _oggStream = new Concentus.Oggfile.OpusOggReadStream(_decoder, _dataStream);
            } catch (Exception e) {
                Debug.LogError($"[AudioReplay] Failed to create Ogg stream: {e.Message}");
                CleanupDecoder();
                return;
            }

            // Reset ring buffer
            _pcmWritePos = 0;
            _pcmReadPos = 0;
            _pcmCount = 0;
            _totalSamplesWritten = 0;

            // Seek by decoding and discarding samples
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

        private void DecodeAhead(int samplesToTryDecode) {
            if (_oggStream == null) return;

            int decoded = 0;
            while (decoded < samplesToTryDecode && _oggsStream_HasNextPacket() && _pcmCount < PCM_BUFFER_SIZE - 960) {
                short[] samples;
                try {
                    samples = _oggStream.DecodeNextPacket();
                } catch {
                    break;
                }
                if (samples == null) break;

                for (int i = 0; i < samples.Length && _pcmCount < PCM_BUFFER_SIZE; i++) {
                    _pcmBuffer[_pcmWritePos] = samples[i] / 32768f;
                    _pcmWritePos = (_pcmWritePos + 1) % PCM_BUFFER_SIZE;
                    _pcmCount++;
                }
                decoded += samples.Length;
                _totalSamplesWritten += samples.Length;
            }
        }

        private bool _oggsStream_HasNextPacket() {
            try {
                return _oggStream != null && _oggStream.HasNextPacket;
            } catch {
                return false;
            }
        }

        private void CleanupDecoder() {
            _oggStream = null;
            _dataStream?.Dispose();
            _dataStream = null;
            _decoder = null;
            _pcmWritePos = 0;
            _pcmReadPos = 0;
            _pcmCount = 0;
        }

        private void OnDestroy() {
            StopReplay();
        }
    }
}
