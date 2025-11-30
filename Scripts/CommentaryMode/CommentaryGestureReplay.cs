using System.IO;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.GestureRecording {
    public class CommentaryGestureReplay : GestureReplay {
        private MotionData annotationMotionData;
        private Core.Commentary loadedCommentary;


        public override void PlayNextKeyframe(MotionData motionData, int targetFrameIndex) {
            // Empty, using PlayNextKeyframeAtTimestamp instead.
        }
        
        public override void PlayNextKeyframeAtTimestamp(MotionData motionData, float currentTimestamp) {
            var hasCommentary = MotionDataUtils.TimestampWithinAnyCommentary(motionData, currentTimestamp);
            if(!hasCommentary) {
                loadedCommentary = null;
                SetReplayHandsVisible(false);
                return;
            }
            
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryThatStartsAtTimestamp(motionData, currentTimestamp);
            if(commentaryToPlay != null && loadedCommentary != commentaryToPlay) {
                loadedCommentary = commentaryToPlay;
                var filePath = Path.Combine(FileUtils.GetRecordingsPath(), commentaryToPlay.fileName);
                annotationMotionData = FileUtils.LoadMotionDataFromFile(filePath);
                SetReplayHandsVisible(true);
            }
            
            base.PlayNextKeyframeAtTimestamp(annotationMotionData, currentTimestamp);
        }
        
        public override void JumpToKeyframeAtIndex(MotionData motionData, int targetFrameIndex, int frameIndexBeforeJumping) {
            var allTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);
            var targetTimestamp = allTimestamps[targetFrameIndex];
            PlayNextKeyframeAtTimestamp(motionData, targetTimestamp);
        }
    }
}