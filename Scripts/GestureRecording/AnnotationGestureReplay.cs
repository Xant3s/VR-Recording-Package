using System;
using System.IO;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.GestureRecording {
    public class AnnotationGestureReplay : GestureReplay {
        private MotionData annotationMotionData;
        private Core.Commentary loadedCommentary;

        
        public override void PlayNextKeyframeAtTimestamp(MotionData motionData, float currentTimestamp) {
            var hasCommentary = MotionDataUtils.TimestampWithinAnyCommentary(motionData, currentTimestamp);
            if(!hasCommentary) {
                loadedCommentary = null;
                SetPlayState(false);
                return;
            }
            
            var commentaryToPlay = MotionDataUtils.TryGetCommentaryThatStartsAtTimestamp(motionData, currentTimestamp);
            if(commentaryToPlay != null && loadedCommentary != commentaryToPlay) {
                loadedCommentary = commentaryToPlay;
                var filePath = Path.Combine(FileUtils.GetRecordingsPath(), commentaryToPlay.fileName);
                annotationMotionData = FileUtils.LoadMotionDataFromFile(filePath);
                SetPlayState(true);
            }
            
            base.PlayNextKeyframeAtTimestamp(annotationMotionData, currentTimestamp);
        }
    }
}