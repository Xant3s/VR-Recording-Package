using System.IO;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.AudioRecording {
    public class AnnotationAudioReplay : AudioReplay {
        private MotionData annotationMotionData;
        private Core.Commentary loadedCommentary;

        
        public override void PlayNextKeyframeAtTimestamp(MotionData motionData, float currentTimestamp) {
            var hasCommentary = MotionDataUtils.TimestampWithinAnyCommentary(motionData, currentTimestamp);
            if(!hasCommentary) {
                ClearAudioSource();
                return;
            }
            
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryThatStartsAtTimestamp(motionData, currentTimestamp);
            if(commentaryToPlay != null && loadedCommentary != commentaryToPlay) {
                loadedCommentary = commentaryToPlay;
                var filePath = Path.Combine(FileUtils.GetRecordingsPath(), commentaryToPlay.fileName);
                annotationMotionData = FileUtils.LoadMotionDataFromFile(filePath);
            }
            
            base.PlayNextKeyframeAtTimestamp(annotationMotionData, currentTimestamp);
        }
    }
}