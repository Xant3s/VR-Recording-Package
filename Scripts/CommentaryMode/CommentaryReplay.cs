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
        private Metadata annotationMetadata;
        private List<ReplayFrameBatch> _annotationBatches;
        private VRRecorder.Core.Annotation loadedCommentary;

        // --- Dedicated commentary audio ---
        private AudioSource _commentaryAudioSource;
        private AudioClip _commentaryClip;
        private bool _commentaryIsPlaying;
        private AudioDecoder _commentaryDecoder;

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
                if(annotationMetadata != null) {
                    gestureReplay.StartReplay(annotationMetadata);
                    StartToPlayAudio(annotationMetadata, 0, true);
                }
            }
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            if(loadedCommentary != null && annotationMetadata != null) {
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
            if(loadedCommentary != null && annotationMetadata != null) {
                var motionData = replayManager.GetMotionData();
                var targetTimestamp = MotionDataUtils.GetTimestampForIndex(motionData, targetFrameIndex);
                var audioClipStartTime = targetTimestamp - loadedCommentary.timestamp;
                gestureReplay.StartReplay(annotationMetadata);
                PlayGestureFrame();
                PlayCommentaryAudio(annotationMetadata, audioClipStartTime, GlobalStateMachine.Instance.IsPlaying);
            }
        }
        
        private void LoadCommentary(VRRecorder.Core.Annotation commentary) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.CommentaryConfiguration());
            loadedCommentary = commentary;
            
            // Release previously loaded annotation batches
            ReleaseAnnotationBatches();
            
            // Load annotation data via the streaming reader (pooled batches)
            var result = replayManager.Reader?.ReadAnnotationData(commentary);
            if (result.HasValue) {
                annotationMetadata = result.Value.metadata;
                _annotationBatches = result.Value.frameBatches;
            } else {
                annotationMetadata = null;
                _annotationBatches = null;
            }
        }

        private void StartToPlayAudio(Metadata commentaryData, float audioClipStartTime, bool isPlaying) {
            if (commentaryData?.audioRecordings == null || commentaryData.audioRecordings.Count == 0) {
                Debug.LogWarning($"[CommentaryReplay] No audio found for commentary starting at {commentaryData?.firstFrameTimestamp:F2}");
                return;
            }

            // Mute primary audio and play commentary on the dedicated source
            audioReplay.SetMuted(true);
            PlayCommentaryAudio(commentaryData, audioClipStartTime, isPlaying);
        }

        private void PlayGestureFrame() {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var timeIntoCommentary = currentTimestamp - loadedCommentary.timestamp;
            var frameIndexInCommentary = Mathf.FloorToInt(timeIntoCommentary * annotationMetadata.framesPerSecond);
            if (frameIndexInCommentary >= annotationMetadata.totalFrameCount || frameIndexInCommentary < 0) return;

            // Look up the frame from annotation batches
            var frame = GetAnnotationFrame(frameIndexInCommentary);
            if (!frame.HasValue) return;

            // Find the batch and local index for gestureReplay
            if (_annotationBatches != null) {
                foreach (var batch in _annotationBatches) {
                    int localIdx = frameIndexInCommentary - batch.GlobalStartFrameIndex;
                    if (localIdx >= 0 && localIdx < batch.FrameCount) {
                        gestureReplay.PlayNextKeyframe(batch, localIdx);
                        return;
                    }
                }
            }
        }

        private VRRecorder.Core.Frame? GetAnnotationFrame(int frameIndex) {
            if (_annotationBatches == null) return null;
            foreach (var batch in _annotationBatches) {
                int localIdx = frameIndex - batch.GlobalStartFrameIndex;
                if (localIdx >= 0 && localIdx < batch.FrameCount)
                    return batch.Frames[localIdx];
            }
            return null;
        }

        private void ReleaseAnnotationBatches() {
            if (_annotationBatches != null && replayManager.Reader != null) {
                replayManager.Reader.ReleaseAnnotationBatches(_annotationBatches);
                _annotationBatches = null;
            }
        }
        
        private void ResetPlayState(Metadata data, float timestamp) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            StopReplay(); // Stops commentary audio and unmutes primary
            loadedCommentary = null;
            ReleaseAnnotationBatches();
            annotationMetadata = null;
        }

        #region Commentary Audio Playback

        private void PlayCommentaryAudio(Metadata commentaryData, float seekTime, bool play) {
            if (commentaryData?.audioRecordings == null || commentaryData.audioRecordings.Count == 0) return;
            var recording = commentaryData.audioRecordings[0];
            if (recording?.data == null || recording.data.Length == 0) return;

            StopCommentaryAudio();
            
            _commentaryDecoder = new AudioDecoder(recording.data, seekTime);
            _commentaryDecoder.DecodeAhead(AudioDecoder.SAMPLE_RATE * 2);

            _commentaryClip = AudioClip.Create(
                "CommentaryAudio",
                (int)(recording.durationInSeconds * AudioDecoder.SAMPLE_RATE),
                AudioDecoder.CHANNELS,
                AudioDecoder.SAMPLE_RATE,
                true,
                _commentaryDecoder.OnAudioRead
            );

            _commentaryAudioSource.clip = _commentaryClip;
            if (play) {
                _commentaryAudioSource.Play();
                _commentaryIsPlaying = true;
            }
        }

        private void StopCommentaryAudio() {
            _commentaryIsPlaying = false;
            if (_commentaryAudioSource != null) {
                _commentaryAudioSource.Stop();
                _commentaryAudioSource.clip = null;
            }
            _commentaryDecoder?.Dispose();
            _commentaryDecoder = null;
        }

        private void PauseCommentaryAudio() {
            if (_commentaryAudioSource != null && _commentaryAudioSource.isPlaying) {
                _commentaryAudioSource.Pause();
            }
            _commentaryIsPlaying = false;
        }

        private void Update() {
            if (!_commentaryIsPlaying || _commentaryDecoder == null) return;
            _commentaryDecoder.Update();
        }

        #endregion
    }
}
