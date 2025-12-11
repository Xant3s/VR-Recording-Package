using VRRecorder.Utils;

namespace VRRecorder.Core {
    internal struct LastLoadedData {
        public MotionData motionData;
        public string filePath;
        public float normalizedReplayTime;
    }
    
    
    public class AnnotationHelper {
        private readonly ReplayManager replayManager;
        private LastLoadedData lastLoadedData;


        public AnnotationHelper(ReplayManager replayManager) {
            this.replayManager = replayManager;
        }
        
        public void JumpToNextAnnotation() {
            var currentTimestamp = replayManager.GetCurrentTimestamp();
            var motionData = replayManager.GetMotionData();
            
            if(MotionDataUtils.TryFindAnnotationTimestamp(motionData, currentTimestamp, true, out var targetTime)) {
                JumpToAnnotation(targetTime);
            }
        }

        public void JumpToPreviousAnnotation() {
            var currentTimestamp = replayManager.GetCurrentTimestamp();
            var motionData = replayManager.GetMotionData();
            
            if(MotionDataUtils.TryFindAnnotationTimestamp(motionData, currentTimestamp, false, out var targetTime)) {
                JumpToAnnotation(targetTime);
            }
        }
        
        internal void RestoreOriginalMotionData() {
            replayManager.SetMotionData(lastLoadedData.motionData, lastLoadedData.filePath);
            replayManager.JumpToTime(lastLoadedData.normalizedReplayTime);
        }

        private void JumpToAnnotation(float targetTimestamp) {
            var normalizedTargetTime = targetTimestamp / replayManager.ClipLengthInSeconds;
            replayManager.JumpToTime(normalizedTargetTime);
            TryToPlayInsertion(targetTimestamp);
        }

        private void TryToPlayInsertion(float timestamp) {
            var motionData = replayManager.GetMotionData();
            var loadedFilePath = replayManager.GetLoadedFilePath();
            var insertion = MotionDataUtils.TryGetInsertionThatStartsAtTimestamp(motionData, timestamp);
            if(insertion == null) return;

            lastLoadedData = new LastLoadedData {
                motionData = motionData,
                filePath = loadedFilePath,
                normalizedReplayTime = replayManager.NormalizedReplayTime
            };
            GlobalStateMachine.Instance.UserWantsToPlayInsertion(insertion);
        }
    }
}