using System.IO;
using Core;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.Core;
using VRRecorder.GestureRecording;
using VRRecorder.Utils;

namespace CommentaryMode {
    public class CommentaryReplay : Player {
        // TODO: use replay config instead of directly manipulating the original audio
        [SerializeField] private AudioReplay originalAudioReplay;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private GestureReplay gestureReplay;
        private MotionData annotationMotionData;
        private Commentary loadedCommentary;


        public override void StopReplay() {
            audioReplay.StopReplay();
            gestureReplay.StopReplay();
        }

        public override void PlayNextKeyframe(MotionData motionData, int currentFrameIndex) {
            var allTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);
            var currentTimestamp = allTimestamps[currentFrameIndex];
            
            var hasCommentary = MotionDataUtils.TimestampWithinAnyCommentary(motionData, currentTimestamp);
            if(!hasCommentary && loadedCommentary != null) {
                Debug.Log("no commentary 1");
                audioReplay.StopReplay();
                gestureReplay.StopReplay();
                loadedCommentary = null;
                originalAudioReplay.Unmute();
                return;
            }
            
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryThatStartsAtTimestamp(motionData, currentTimestamp);
            if(commentaryToPlay != null && loadedCommentary != commentaryToPlay) {
                Debug.Log("load commentary");
                loadedCommentary = commentaryToPlay;
                var filePath = Path.Combine(FileUtils.GetRecordingsPath(), commentaryToPlay.fileName);
                annotationMotionData = FileUtils.LoadMotionDataFromFile(filePath);
                gestureReplay.StartReplay(annotationMotionData);
                
                originalAudioReplay.Mute();
                var audioRecording = annotationMotionData.audioRecordings[0];
                var audioFilePath = Path.Combine(FileUtils.GetRecordingsPath(), audioRecording.fileName);
                originalAudioReplay.Mute();
                StartCoroutine(audioReplay.LoadAudioClip(audioFilePath, true));
            }
            
            if(loadedCommentary != null) {
                Debug.Log("play commentary");
                var commentaryStartIndex = MotionDataUtils.GetIndexForTimestamp(motionData, loadedCommentary.timestamp);
                var frameIndexInCommentary = currentFrameIndex - commentaryStartIndex;
                var indexOutOfBounds = frameIndexInCommentary >= annotationMotionData.totalFrameCount || frameIndexInCommentary < 0;
                if(indexOutOfBounds) return;
                gestureReplay.PlayNextKeyframe(annotationMotionData, frameIndexInCommentary);
            }
        }
        
        public override void JumpToKeyframeAtIndex(MotionData motionData, int targetFrameIndex, int frameIndexBeforeJumping) {
            var allTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);
            var targetTimestamp = allTimestamps[targetFrameIndex];
            JumpToTime(targetTimestamp, motionData, true, targetFrameIndex);
        }
        
        private void JumpToTime(float timestamp, MotionData motionData, bool isPlaying, int targetIndex) {
            StopReplay();
            loadedCommentary = null;
            Debug.Log("jump to tim");
            
            // TODO: remove redundant code
            var hasCommentary = MotionDataUtils.TimestampWithinAnyCommentary(motionData, timestamp);
            if(!hasCommentary) {
                Debug.Log("no commentary");
                originalAudioReplay.Unmute();
                return;
            }
            
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(motionData, timestamp);
            var commentaryFileName = commentaryToPlay.fileName;
            var commentaryData = FileUtils.LoadMotionDataFromFile(Path.Combine(FileUtils.GetRecordingsPath(), commentaryFileName));
            
            loadedCommentary = commentaryToPlay;
            gestureReplay.StartReplay(commentaryData);
            var commentaryStartIndex = MotionDataUtils.GetIndexForTimestamp(motionData, loadedCommentary.timestamp);
            var frameIndexInCommentary = targetIndex - commentaryStartIndex;
            var indexOutOfBounds = frameIndexInCommentary >= annotationMotionData.totalFrameCount || frameIndexInCommentary < 0;
            if(indexOutOfBounds) return;
            gestureReplay.PlayNextKeyframe(annotationMotionData, frameIndexInCommentary);
            
            var audioRecording = commentaryData.audioRecordings[0];
            var audioClipStartTime = timestamp - commentaryToPlay.timestamp;
            var audioFilePath = Path.Combine(FileUtils.GetRecordingsPath(), audioRecording.fileName);
            StartCoroutine(audioReplay.LoadAudioClip(audioFilePath, isPlaying, audioClipStartTime));
        }
    }
}