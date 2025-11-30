using System.IO;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.AudioRecording {
    public class CommentaryAudioReplay : AudioReplay {
        // TODO: commentary audio player should not change original audio. Perhaps add dedicated commentary player that only takes care of switching the configuration?
        [SerializeField] private AudioReplay originalAudioReplay;
        private MotionData annotationMotionData;
        private Core.Commentary loadedCommentary;

        
        public override void PlayNextKeyframeAtTimestamp(MotionData motionData, float currentTimestamp) {
            var hasCommentary = MotionDataUtils.TimestampWithinAnyCommentary(motionData, currentTimestamp);
            if(!hasCommentary) {
                ClearAudioSource();
                originalAudioReplay.Unmute();
                loadedCommentary = null;
                return;
            }
            
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryThatStartsAtTimestamp(motionData, currentTimestamp);
            if(commentaryToPlay != null && loadedCommentary != commentaryToPlay) {
                loadedCommentary = commentaryToPlay;
                var filePath = Path.Combine(FileUtils.GetRecordingsPath(), commentaryToPlay.fileName);
                annotationMotionData = FileUtils.LoadMotionDataFromFile(filePath);
                var audioRecording = annotationMotionData.audioRecordings[0];
                var audioFilePath = Path.Combine(FileUtils.GetRecordingsPath(), audioRecording.fileName);
                originalAudioReplay.Mute();
                StartCoroutine(LoadAudioClip(audioFilePath, true));
            }
        }
        
        public override void JumpToTime(float timestamp, MotionData motionData, bool isPlaying) {
            ClearAudioSource();
            loadedCommentary = null;
            
            var hasCommentary = MotionDataUtils.TimestampWithinAnyCommentary(motionData, timestamp);
            if(!hasCommentary) {
                originalAudioReplay.Unmute();
                return;
            }
            
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryForTimestamp(motionData, timestamp);
            var commentaryFileName = commentaryToPlay.fileName;
            var commentaryData = FileUtils.LoadMotionDataFromFile(Path.Combine(FileUtils.GetRecordingsPath(), commentaryFileName));
            
            var audioRecording = commentaryData.audioRecordings[0];
            var audioClipStartTime = timestamp - commentaryToPlay.timestamp;
            var audioFilePath = Path.Combine(FileUtils.GetRecordingsPath(), audioRecording.fileName);
            StartCoroutine(LoadAudioClip(audioFilePath, isPlaying, audioClipStartTime));
        }
    }
}