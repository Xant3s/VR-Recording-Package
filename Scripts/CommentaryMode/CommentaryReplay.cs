using System;
using System.Collections.Generic;
using Core;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Binary;
using VRRecorder.Core;
using VRRecorder.GestureRecording;
using VRRecorder.Utils;
using Metadata = VRRecorder.Core.Metadata;

namespace CommentaryMode {
    public class CommentaryReplay : Player {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private GestureReplay gestureReplay;
        private VRRecorder.Core.Annotation loadedCommentary;

        // --- Dedicated commentary audio ---
        private AudioSource _commentaryAudioSource;
        private AudioClip _commentaryClip;
        private AudioDecoder _commentaryDecoder;
        private string _targetAudioFileName;

        private void Awake() {
            _commentaryAudioSource = gameObject.AddComponent<AudioSource>();
            _commentaryAudioSource.playOnAwake = false;
            _commentaryAudioSource.loop = false;
        }

        public override void StopReplay() {
            StopCommentaryAudio();
            audioReplay.SetMuted(false);
            gestureReplay.StopReplay();
        }

        public override void Pause() {
            PauseCommentaryAudio();
            gestureReplay.Pause();
        }

        public override void EvaluateNextKeyframe(Metadata metadata, int currentFrameIndex) {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(metadata, currentTimestamp);
            
            if(loadedCommentary != null && commentaryToPlay != loadedCommentary) {
                ResetPlayState(metadata, currentTimestamp);
                commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(metadata, currentTimestamp);
            }

            if(commentaryToPlay != null && commentaryToPlay != loadedCommentary) {
                LoadCommentary(commentaryToPlay);
                
                // Construct a mock Metadata object for GestureReplay which still requires one
                var mockMetadata = new Metadata {
                    firstFrameTimestamp = commentaryToPlay.timestamp,
                    clipLengthInSeconds = commentaryToPlay.durationInSeconds,
                    framesPerSecond = replayManager.GetMotionData()?.framesPerSecond ?? 30,
                    totalFrameCount = Mathf.FloorToInt(commentaryToPlay.durationInSeconds * (replayManager.GetMotionData()?.framesPerSecond ?? 30))
                };
                
                gestureReplay.StartReplay(mockMetadata);
                StartToPlayAudio(commentaryToPlay, 0, true);
            }
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            if(loadedCommentary != null) {
                PlayGestureFrame();
            }
        }

        public override void EvaluateKeyframeAtIndex(Metadata metadata, int frameIndex) {
            var targetTimestamp = MotionDataUtils.GetTimestampForIndex(metadata, frameIndex);
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(metadata, targetTimestamp);
            var isTargetFrameOutsideOfCommentary = !MotionDataUtils.TimestampWithinAnyCommentary(metadata, targetTimestamp) && loadedCommentary != null;
            var isTargetFrameInAnotherCommentary = commentaryToPlay != loadedCommentary && loadedCommentary != null;

            if(isTargetFrameOutsideOfCommentary || isTargetFrameInAnotherCommentary) {
                ResetPlayState(metadata, targetTimestamp);
            }
            
            if(commentaryToPlay != null && commentaryToPlay != loadedCommentary) {
                LoadCommentary(commentaryToPlay);
            }
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping, Func<int, VRRecorder.Core.Frame?> getFrame) {
            if(loadedCommentary != null) {
                var motionData = replayManager.GetMotionData();
                
                var mockMetadata = new Metadata {
                    firstFrameTimestamp = loadedCommentary.timestamp,
                    clipLengthInSeconds = loadedCommentary.durationInSeconds,
                    framesPerSecond = motionData?.framesPerSecond ?? 30,
                    totalFrameCount = Mathf.FloorToInt(loadedCommentary.durationInSeconds * (motionData?.framesPerSecond ?? 30))
                };
                
                var targetTimestamp = MotionDataUtils.GetTimestampForIndex(motionData, targetFrameIndex);
                var audioClipStartTime = targetTimestamp - loadedCommentary.timestamp;
                gestureReplay.StartReplay(mockMetadata);
                PlayGestureFrame();
                PlayCommentaryAudio(loadedCommentary, audioClipStartTime, GlobalStateMachine.Instance.IsPlaying);
            }
        }
        
        private void LoadCommentary(VRRecorder.Core.Annotation commentary) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.CommentaryConfiguration());
            loadedCommentary = commentary;
        }

        private void StartToPlayAudio(VRRecorder.Core.Annotation commentary, float audioClipStartTime, bool isPlaying) {
            // Mute primary audio and play commentary on the dedicated source
            audioReplay.SetMuted(true);
            PlayCommentaryAudio(commentary, audioClipStartTime, isPlaying);
        }

        private void PlayGestureFrame() {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var timeIntoCommentary = currentTimestamp - loadedCommentary.timestamp;
            var fps = replayManager.GetMotionData()?.framesPerSecond ?? 30;
            var frameIndexInCommentary = Mathf.FloorToInt(timeIntoCommentary * fps);
            
            // Look up the batch globally using the new timeline filter
            int localIdx = -1;
            var batch = replayManager.Reader?.GetBatchForFrame(frameIndexInCommentary, loadedCommentary.fileName, out localIdx);
            
            if (batch != null) {
                gestureReplay.PlayNextKeyframe(batch, localIdx);
            }
        }

        private void ResetPlayState(Metadata data, float timestamp) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            StopReplay(); // Stops commentary audio and unmutes primary
            loadedCommentary = null;
        }

        #region Commentary Audio Playback

        private void PlayCommentaryAudio(VRRecorder.Core.Annotation commentary, float seekTime, bool play) {
            if (string.IsNullOrEmpty(commentary?.fileName)) return;

            StopCommentaryAudio();
            _targetAudioFileName = commentary.fileName;

            _commentaryDecoder = new AudioDecoder(seekTime);
            
            if (replayManager?.Reader != null) {
                if (replayManager.Reader.AudioHeaders.TryGetValue(commentary.fileName, out var headerData)) {
                    _commentaryDecoder.PushChunk(headerData.Buffer, headerData.Length);
                }
                replayManager.Reader.OnAudioChunkLoaded += OnChunkLoaded;
            }

            _commentaryClip = AudioClip.Create(
                "CommentaryAudio",
                (int)(commentary.durationInSeconds * AudioDecoder.SAMPLE_RATE),
                AudioDecoder.CHANNELS,
                AudioDecoder.SAMPLE_RATE,
                true,
                _commentaryDecoder.OnAudioRead
            );

            _commentaryAudioSource.clip = _commentaryClip;
            if (play) {
                _commentaryAudioSource.Play();
            }
        }

        private void OnChunkLoaded(PlaybackChunkInfo info, StreamingRecordingReader.AudioChunkData data) {
            if (info.AudioFileName == _targetAudioFileName) {
                _commentaryDecoder?.PushChunk(data.Buffer, data.Length);
            }
        }

        private void StopCommentaryAudio() {
            if (_commentaryAudioSource != null) {
                _commentaryAudioSource.Stop();
                _commentaryAudioSource.clip = null;
            }
            if (replayManager?.Reader != null) {
                replayManager.Reader.OnAudioChunkLoaded -= OnChunkLoaded;
            }
            _commentaryDecoder?.Dispose();
            _commentaryDecoder = null;
            _targetAudioFileName = null;
        }

        private void PauseCommentaryAudio() {
            if (_commentaryAudioSource != null && _commentaryAudioSource.isPlaying) {
                _commentaryAudioSource.Pause();
            }
        }

        #endregion
    }
}
