using System.IO;
using Core;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Core;
using VRRecorder.GestureRecording;
using VRRecorder.Utils;

namespace CommentaryMode {
    public class CommentaryReplay : Player {
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private GestureReplay gestureReplay;
        private MotionData annotationMotionData;
        private Commentary loadedCommentary;


        public override void StopReplay() {
            audioReplay.StopReplay();
            gestureReplay.StopReplay();
        }

        public override void PlayNextKeyframe(MotionData motionData, int currentFrameIndex) {
            var currentTimestamp = MotionDataUtils.GetAllGestureTimestamps(motionData)[currentFrameIndex];

            if(!MotionDataUtils.TimestampWithinAnyCommentary(motionData, currentTimestamp) && loadedCommentary != null) {
                ResetPlayState(motionData, currentTimestamp);
                return;
            }
            
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryThatStartsAtTimestamp(motionData, currentTimestamp);
            if(commentaryToPlay != null && loadedCommentary != commentaryToPlay) {
                LoadAndStartCommentary(commentaryToPlay, 0, true, currentFrameIndex);
            }
            
            if(loadedCommentary != null) {
                PlayGestureFrame(motionData, currentFrameIndex);
            }
        }

        public override void JumpToKeyframeAtIndex(MotionData motionData, int targetFrameIndex, int frameIndexBeforeJumping) {
            var allTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);
            var targetTimestamp = allTimestamps[targetFrameIndex];
            var isPlaying = GlobalStateMachine.Instance.IsPlaying;
            JumpToTime(targetTimestamp, motionData, isPlaying, targetFrameIndex);
        }
        
        private void JumpToTime(float timestamp, MotionData motionData, bool isPlaying, int targetIndex) {
            if(!MotionDataUtils.TimestampWithinAnyCommentary(motionData, timestamp) && loadedCommentary != null) {
                ResetPlayState(motionData, timestamp);
                return;
            }
            
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(motionData, timestamp);
            if(commentaryToPlay != null) {
                var audioClipStartTime = timestamp - commentaryToPlay.timestamp;
                LoadAndStartCommentary(commentaryToPlay, audioClipStartTime, isPlaying, targetIndex);
            }
        }
        
        private void LoadAndStartCommentary(Commentary commentary, float audioStartTime, bool isPlaying, int frameIndex) {
            loadedCommentary = commentary;
            annotationMotionData = FileUtils.LoadMotionDataFromFile(Path.Combine(FileUtils.GetRecordingsPath(), commentary.fileName));
            gestureReplay.StartReplay(annotationMotionData);
            PlayGestureFrame(annotationMotionData, frameIndex);
            StartToPlayAudio(annotationMotionData, audioStartTime, isPlaying);
        }

        private void StartToPlayAudio(MotionData commentaryData, float audioClipStartTime, bool isPlaying) {
            var audioRecording = commentaryData.audioRecordings[0];
            var audioFilePath = Path.Combine(FileUtils.GetRecordingsPath(), audioRecording.fileName);
            StartCoroutine(audioReplay.LoadAudioClip(audioFilePath, isPlaying, audioClipStartTime));
        }

        private void PlayGestureFrame(MotionData motionData, int currentFrameIndex) {
            var commentaryStartIndex = MotionDataUtils.GetIndexForTimestamp(motionData, loadedCommentary.timestamp);
            var frameIndexInCommentary = currentFrameIndex - commentaryStartIndex;
            var indexOutOfBounds = frameIndexInCommentary >= annotationMotionData.totalFrameCount || frameIndexInCommentary < 0;
            if(indexOutOfBounds) return;
            gestureReplay.PlayNextKeyframe(annotationMotionData, frameIndexInCommentary);
        }
        
        private void ResetPlayState(MotionData data, float timestamp) {
            StopReplay();
            loadedCommentary = null;
            audioReplay.JumpToTime(timestamp, data, true);  // Restore original audio data.
        }
    }
}