using System.IO;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    internal struct LastLoadedData {
        public MotionData motionData;
        public string filePath;
        public float normalizedReplayTime;
    }
    
    
    public class AnnotationHelper {
        private ReplayManager replayManager;
        private ReplayUI replayUI;
        private LastLoadedData lastLoadedData;
        private static AnnotationHelper instance;


        public static AnnotationHelper Instance {
            get {
                if(instance == null) 
                    instance = new AnnotationHelper();
            
                return instance; 
            }
        }
        
        public void Init(ReplayManager manager, ReplayUI ui) {
            replayManager = manager;
            replayUI = ui;
        }

        public void PlayInsertion(Commentary insertion, bool shouldStartPlaying) {
            SaveLastLoadedData(replayManager.GetMotionData());
            var insertionFilePath = Path.Combine(FileUtils.GetRecordingsPath(), insertion.fileName);
            var insertionData = FileUtils.LoadMotionDataFromFile(insertionFilePath);
            replayManager.SetReplayConfiguration(ReplayConfiguration.InsertionConfiguration());
            replayManager.SetMotionData(insertionData, insertionFilePath);
            if(shouldStartPlaying) replayManager.Play();
        }
        
        public void JumpToNextAnnotation() {
            var stateMachine = GlobalStateMachine.Instance;
            
            if(stateMachine.IsInsertionLoaded) {
                stateMachine.UserWantsToStopPlayingInsertion();
                return;
            }
            
            var currentTimestamp = replayManager.GetCurrentTimestamp();
            var motionData = replayManager.GetMotionData();
            
            if(MotionDataUtils.TryFindAnnotationTimestamp(motionData, currentTimestamp, true, out var targetTime)) {
                JumpToAnnotation(targetTime);
            }
        }

        public void JumpToPreviousAnnotation() {
            var stateMachine = GlobalStateMachine.Instance;

            if(stateMachine.IsInsertionLoaded) {
                stateMachine.UserWantsToStopPlayingInsertion();
                return;
            }
            
            var currentTimestamp = replayManager.GetCurrentTimestamp();
            var motionData = replayManager.GetMotionData();
            
            if(MotionDataUtils.TryFindAnnotationTimestamp(motionData, currentTimestamp, false, out var targetTime)) {
                JumpToAnnotation(targetTime);
            }
        }
        
        public void ReloadAfterAnnotationChange() {
            var loadedFilePath = replayManager.GetLoadedFilePath();
            var data = FileUtils.LoadMotionDataFromFile(loadedFilePath);
            replayManager.SetMotionData(data, loadedFilePath);
            replayUI.PopulateTimeline(data);
        }
        
        public void SaveLastLoadedData(MotionData motionData) {
            var loadedFilePath = replayManager.GetLoadedFilePath();
            lastLoadedData = new LastLoadedData {
                motionData = motionData,
                filePath = loadedFilePath,
                normalizedReplayTime = replayManager.NormalizedReplayTime
            };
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
            var insertion = MotionDataUtils.TryGetInsertionThatStartsAtTimestamp(motionData, timestamp);
            if(insertion == null) return;

            GlobalStateMachine.Instance.UserWantsToPlayInsertion(insertion);
        }
    }
}