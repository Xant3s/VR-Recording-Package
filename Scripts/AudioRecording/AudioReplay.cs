using Core;
using UnityEngine;
using VRRecorder.Core;
using System;
using VRRecorder.Binary;
using VRRecorder.Utils;
using Metadata = VRRecorder.Core.Metadata;

namespace VRRecorder.AudioRecording {
    /// <summary>
    /// Audio playback for streaming replay.
    /// Decodes Opus/Ogg audio from streaming chunks and feeds it to a Unity AudioSource.
    /// Uses AudioClip.Create with PCMReaderCallback for streaming decode.
    /// </summary>
    public class AudioReplay : Player {
        [SerializeField] private AudioSource audioSource;

        private string _targetAudioFileName;
        private AudioClip _clip;
        private AudioDecoder _audioDecoder;
        private ReplayManager _replayManager;

        private void Awake() {
            if (audioSource == null) {
                audioSource = GetComponent<AudioSource>();
            }
            _replayManager = FindObjectOfType<ReplayManager>();
        }

        public override void StartReplay(Metadata metadata) {
            if (metadata?.audioRecordings == null || metadata.audioRecordings.Count == 0) return;
            var seekTime = _replayManager != null ? _replayManager.ReplayTimeInSeconds : 0f;
            PlayAudioRecording(metadata.audioRecordings[0].fileName, metadata.audioRecordings[0].durationInSeconds, seekTime, true);
        }

        public override void Pause() {
            if (audioSource != null && audioSource.isPlaying) {
                audioSource.Pause();
            }
        }

        public void SetMuted(bool muted) {
            if (audioSource != null) {
                audioSource.mute = muted;
            }
        }

        public override void StopReplay() {
            if (audioSource != null) {
                audioSource.Stop();
                audioSource.clip = null;
            }
            if (_replayManager?.Reader != null) {
                _replayManager.Reader.OnAudioChunkLoaded -= OnChunkLoaded;
            }
            _audioDecoder?.Dispose();
            _audioDecoder = null;
            _targetAudioFileName = null;
        }

        public void PlayAudioRecording(string fileName, float durationInSeconds, float seekTime, bool play) {
            if (string.IsNullOrEmpty(fileName)) return;

            StopReplay();
            _targetAudioFileName = fileName;

            _audioDecoder = new AudioDecoder(seekTime);
            
            // Push header chunk if available and subscribe to future chunks
            if (_replayManager?.Reader != null) {
                if (_replayManager.Reader.AudioHeaders.TryGetValue(fileName, out var headerData)) {
                    _audioDecoder.PushChunk(headerData.Buffer, headerData.Length);
                }
                _replayManager.Reader.OnAudioChunkLoaded += OnChunkLoaded;
            }

            _clip = AudioClip.Create(
                "StreamingAudio",
                (int)(durationInSeconds * AudioDecoder.SAMPLE_RATE),
                AudioDecoder.CHANNELS,
                AudioDecoder.SAMPLE_RATE,
                true,
                _audioDecoder.OnAudioRead
            );

            audioSource.clip = _clip;
            audioSource.loop = false;

            if (play) {
                audioSource.Play();
            }
        }

        private void OnChunkLoaded(PlaybackChunkInfo info, StreamingRecordingReader.AudioChunkData data) {
            if (info.AudioFileName == _targetAudioFileName) {
                _audioDecoder?.PushChunk(data.Buffer, data.Length);
            }
        }

        public void JumpToTime(float timeInSeconds, Metadata metadata, bool play) {
            if (metadata?.audioRecordings == null || metadata.audioRecordings.Count == 0) {
                StopReplay();
                return;
            }

            Core.AudioRecording targetRecording = null;
            foreach (var audio in metadata.audioRecordings) {
                float audioEnd = audio.timestamp + audio.durationInSeconds;
                if (timeInSeconds >= audio.timestamp && timeInSeconds < audioEnd) {
                    targetRecording = audio;
                    break;
                }
            }

            if (targetRecording == null) {
                StopReplay();
                return;
            }

            float seekIntoRecording = timeInSeconds - targetRecording.timestamp;
            PlayAudioRecording(targetRecording.fileName, targetRecording.durationInSeconds, seekIntoRecording, play);
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping, Func<int, VRRecorder.Core.Frame?> getFrame) {
            var motionData = _replayManager?.GetMotionData();
            if (motionData == null) return;
            var targetTime = MotionDataUtils.GetTimestampForIndex(motionData, targetFrameIndex);
            JumpToTime(targetTime, motionData, GlobalStateMachine.Instance.IsPlaying);
        }

        private void OnDestroy() {
            StopReplay();
        }
    }
}
