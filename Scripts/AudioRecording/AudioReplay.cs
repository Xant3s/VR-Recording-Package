using Core;
using UnityEngine;
using VRRecorder.Core;
using System;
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

        private Core.AudioRecording _currentAudioRecording;
        private AudioClip _clip;
        private bool _isPlaying;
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
            _audioDecoder?.Dispose();
            _audioDecoder = null;
            _currentAudioRecording = null;
        }

        /// <summary>
        /// Start playing audio from the given AudioRecording, optionally seeking.
        /// </summary>
        public void PlayAudioRecording(Core.AudioRecording recording, float seekTime, bool play) {
            if (recording == null || recording.data == null || recording.data.Length == 0) return;

            StopReplay();
            _currentAudioRecording = recording;

            _audioDecoder = new AudioDecoder(recording.data, seekTime);
            _audioDecoder.DecodeAhead(AudioDecoder.SAMPLE_RATE * 2);

            _clip = AudioClip.Create(
                "StreamingAudio",
                (int)(recording.durationInSeconds * AudioDecoder.SAMPLE_RATE),
                AudioDecoder.CHANNELS,
                AudioDecoder.SAMPLE_RATE,
                true,
                _audioDecoder.OnAudioRead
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
            if (!_isPlaying || _currentAudioRecording == null || _audioDecoder == null) return;
            _audioDecoder.Update();
        }

        private void OnDestroy() {
            StopReplay();
        }
    }
}
