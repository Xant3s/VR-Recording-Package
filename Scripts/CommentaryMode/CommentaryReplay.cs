using Core;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Core;
using VRRecorder.GestureRecording;
using VRRecorder.Utils;

namespace CommentaryMode {
    public class CommentaryReplay : Player {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private GestureReplay gestureReplay;
        private MotionData annotationMotionData;
        private Annotation loadedCommentary;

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
            var isNextFrameEndOfCommentary = !MotionDataUtils.TimestampWithinAnyCommentary(motionData, currentTimestamp) && loadedCommentary != null;
            
            if(isNextFrameEndOfCommentary) {
                ResetPlayState(motionData, currentTimestamp);
                return;
            }
            
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryThatStartsAtTimestamp(motionData, currentTimestamp);
            var newCommentaryFound = commentaryToPlay != null && loadedCommentary != commentaryToPlay;
            
            if(newCommentaryFound) {
                LoadCommentary(commentaryToPlay);
                if (annotationMotionData != null) {
                    gestureReplay.StartReplay(annotationMotionData);
                    StartToPlayAudio(annotationMotionData, 0, true);
                }
            }
        }

        public override void PlayNextKeyframe(MotionData motionData, int currentFrameIndex) {
            if(loadedCommentary != null && annotationMotionData != null) {
                PlayGestureFrame(motionData, currentFrameIndex);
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
            
            if(commentaryToPlay != null) {
                LoadCommentary(commentaryToPlay);
            }
        }

        public override void JumpToKeyframeAtIndex(MotionData motionData, int targetFrameIndex, int frameIndexBeforeJumping) {
            if(loadedCommentary != null && annotationMotionData != null) {
                var targetTimestamp = MotionDataUtils.GetTimestampForIndex(motionData, targetFrameIndex);
                var audioClipStartTime = targetTimestamp - loadedCommentary.timestamp;
                gestureReplay.StartReplay(annotationMotionData);
                PlayGestureFrame(annotationMotionData, targetFrameIndex);
                StartToPlayAudio(annotationMotionData, audioClipStartTime, GlobalStateMachine.Instance.IsPlaying);
            }
        }
        
        private void LoadCommentary(Annotation commentary) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.CommentaryConfiguration());
            loadedCommentary = commentary;
            
            // Load annotation data via the streaming reader
            annotationMotionData = replayManager.Reader?.ReadAnnotationData(commentary);
        }

        private void StartToPlayAudio(MotionData commentaryData, float audioClipStartTime, bool isPlaying) {
            if (commentaryData?.audioRecordings == null || commentaryData.audioRecordings.Count == 0) {
                Debug.LogWarning($"[CommentaryReplay] No audio found for commentary starting at {commentaryData?.firstFrameTimestamp:F2}");
                return;
            }

            var audioRecording = commentaryData.audioRecordings[0];
            audioReplay.PlayAudioRecording(audioRecording, audioClipStartTime, isPlaying);
        }

        private void PlayGestureFrame(MotionData motionData, int currentFrameIndex) {
            var currentTimestamp = replayManager.ReplayTimeInSeconds;
            var timeIntoCommentary = currentTimestamp - loadedCommentary.timestamp;
            var frameIndexInCommentary = Mathf.FloorToInt(timeIntoCommentary * annotationMotionData.framesPerSecond);
            if (frameIndexInCommentary >= annotationMotionData.totalFrameCount || frameIndexInCommentary < 0) return;
            if (!annotationMotionData.frames.IsLoaded(frameIndexInCommentary)) return;
            gestureReplay.PlayNextKeyframe(annotationMotionData, frameIndexInCommentary);
        }
        
        private void ResetPlayState(MotionData data, float timestamp) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            StopReplay();
            loadedCommentary = null;
            annotationMotionData = null;
            // Restore original audio playback
            audioReplay.JumpToTime(timestamp, data, GlobalStateMachine.Instance.IsPlaying);
        }
    }
}
