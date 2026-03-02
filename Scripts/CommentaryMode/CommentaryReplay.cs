using System;
using System.Collections.Generic;
using Core;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Binary;
using VRRecorder.Core;
using VRRecorder.GestureRecording;
using VRRecorder.Utils;

namespace CommentaryMode {
    public class CommentaryReplay : Player {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private GestureReplay gestureReplay;
        private MotionData annotationMotionData;
        private List<ReplayFrameBatch> _annotationBatches;
        private VRRecorder.Core.Annotation loadedCommentary;

        public override void StopReplay() {
            audioReplay.StopReplay();
            gestureReplay.StopReplay();
        }

        public override void Pause() {
            audioReplay.Pause();
            gestureReplay.Pause();
        }

        public override void EvaluateNextKeyframe(MotionData motionData, int currentFrameIndex) {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(motionData, currentTimestamp);
            
            if(loadedCommentary != null && commentaryToPlay != loadedCommentary) {
                ResetPlayState(motionData, currentTimestamp);
                commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(motionData, currentTimestamp);
            }

            if(commentaryToPlay != null && commentaryToPlay != loadedCommentary) {
                LoadCommentary(commentaryToPlay);
                if(annotationMotionData != null) {
                    gestureReplay.StartReplay(annotationMotionData);
                    StartToPlayAudio(annotationMotionData, 0, true);
                }
            }
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            if(loadedCommentary != null && annotationMotionData != null) {
                PlayGestureFrame();
            }
        }

        public override void EvaluateKeyframeAtIndex(MotionData motionData, int frameIndex) {
            var targetTimestamp = MotionDataUtils.GetTimestampForIndex(motionData, frameIndex);
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(motionData, targetTimestamp);
            var isTargetFrameOutsideOfCommentary = !MotionDataUtils.TimestampWithinAnyCommentary(motionData, targetTimestamp) && loadedCommentary != null;
            var isTargetFrameInAnotherCommentary = commentaryToPlay != loadedCommentary && loadedCommentary != null;

            if(isTargetFrameOutsideOfCommentary || isTargetFrameInAnotherCommentary) {
                ResetPlayState(motionData, targetTimestamp);
            }
            
            if(commentaryToPlay != null && commentaryToPlay != loadedCommentary) {
                LoadCommentary(commentaryToPlay);
            }
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping, Func<int, VRRecorder.Core.Frame> getFrame) {
            if(loadedCommentary != null && annotationMotionData != null) {
                var motionData = replayManager.GetMotionData();
                var targetTimestamp = MotionDataUtils.GetTimestampForIndex(motionData, targetFrameIndex);
                var audioClipStartTime = targetTimestamp - loadedCommentary.timestamp;
                gestureReplay.StartReplay(annotationMotionData);
                PlayGestureFrame();
                StartToPlayAudio(annotationMotionData, audioClipStartTime, GlobalStateMachine.Instance.IsPlaying);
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
                annotationMotionData = result.Value.metadata;
                _annotationBatches = result.Value.frameBatches;
            } else {
                annotationMotionData = null;
                _annotationBatches = null;
            }
        }

        private void StartToPlayAudio(MotionData commentaryData, float audioClipStartTime, bool isPlaying) {
            if (commentaryData?.audioRecordings == null || commentaryData.audioRecordings.Count == 0) {
                Debug.LogWarning($"[CommentaryReplay] No audio found for commentary starting at {commentaryData?.firstFrameTimestamp:F2}");
                return;
            }

            var audioRecording = commentaryData.audioRecordings[0];
            audioReplay.PlayAudioRecording(audioRecording, audioClipStartTime, isPlaying);
        }

        private void PlayGestureFrame() {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var timeIntoCommentary = currentTimestamp - loadedCommentary.timestamp;
            var frameIndexInCommentary = Mathf.FloorToInt(timeIntoCommentary * annotationMotionData.framesPerSecond);
            if (frameIndexInCommentary >= annotationMotionData.totalFrameCount || frameIndexInCommentary < 0) return;

            // Look up the frame from annotation batches
            var frame = GetAnnotationFrame(frameIndexInCommentary);
            if (frame == null) return;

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

        private VRRecorder.Core.Frame GetAnnotationFrame(int frameIndex) {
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
        
        private void ResetPlayState(MotionData data, float timestamp) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            StopReplay();
            loadedCommentary = null;
            ReleaseAnnotationBatches();
            annotationMotionData = null;
            // Restore original audio playback
            audioReplay.JumpToTime(timestamp, data, GlobalStateMachine.Instance.IsPlaying);
        }
    }
}
