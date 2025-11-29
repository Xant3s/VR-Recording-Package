using System.IO;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.AudioRecording {
    public class AnnotationAudioReplay : AudioReplay {
        [SerializeField] private AudioReplay originalAudioReplay;
        private MotionData annotationMotionData;
        private Core.Commentary loadedCommentary;

        
        public override void PlayNextKeyframeAtTimestamp(MotionData motionData, float currentTimestamp) {
            var hasCommentary = MotionDataUtils.TimestampWithinAnyCommentary(motionData, currentTimestamp);
            if(!hasCommentary) {
                ClearAudioSource();
                originalAudioReplay.Unmute();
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
        
        // TODO: jump to time
        public override void JumpToTime(float timestamp, MotionData motionData, bool isPlaying) {
            Debug.Log("jumping to time");
            var hasCommentary = MotionDataUtils.TimestampWithinAnyCommentary(motionData, timestamp);
            if(hasCommentary) {
                originalAudioReplay.Mute();
            }
            else {
                originalAudioReplay.Unmute();
            }

            base.JumpToTime(timestamp, motionData, isPlaying);
        }
    }
}