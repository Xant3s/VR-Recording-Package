using System.IO;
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
                gestureReplay.StartReplay(annotationMotionData);
                StartToPlayAudio(annotationMotionData, 0, true);
            }
        }

        public override void PlayNextKeyframe(MotionData motionData, int currentFrameIndex) {
            if(loadedCommentary != null) {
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
            var isPlaying = GlobalStateMachine.Instance.IsPlaying;
            JumpToTime(motionData, isPlaying, targetFrameIndex);
        }
        
        private void JumpToTime(MotionData motionData, bool isPlaying, int targetIndex) {
            if(loadedCommentary != null) {
                var targetTimestamp = MotionDataUtils.GetTimestampForIndex(motionData, targetIndex);
                var audioClipStartTime = targetTimestamp - loadedCommentary.timestamp;
                gestureReplay.StartReplay(annotationMotionData);
                PlayGestureFrame(annotationMotionData, targetIndex);
                StartToPlayAudio(annotationMotionData, audioClipStartTime, isPlaying);
            }
        }

        private void LoadCommentary(Annotation commentary) {
            replayManager.SetReplayConfiguration(ReplayConfiguration.CommentaryConfiguration());
            loadedCommentary = commentary;
            annotationMotionData = replayManager.Reader.ReadAnnotationData(commentary);
        }

        private void StartToPlayAudio(MotionData commentaryData, float audioClipStartTime, bool isPlaying) {
            if (commentaryData.audioRecordings == null || commentaryData.audioRecordings.Count == 0) {
                Debug.LogWarning($"[CommentaryReplay] No audio found for commentary starting at {commentaryData.firstFrameTimestamp:F2}");
                return;
            }

            var audioRecording = commentaryData.audioRecordings[0];
            // StartCoroutine(audioReplay.LoadAudioClip(audioFilePath, audioRecording.data, isPlaying, audioClipStartTime)); // OLD
            
            // NEW: Use the safe public method
            audioReplay.PlayAudioData(audioRecording.fileName, audioRecording.data, audioRecording.durationInSeconds, isPlaying, audioClipStartTime);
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
            replayManager.Reader?.UnloadAnnotation();
            audioReplay.JumpToTime(timestamp, data, true);  // Restore original audio data.
        }
    }
}