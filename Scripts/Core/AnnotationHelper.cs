using System;
using System.IO;
using System.Linq;
using VRRecorder.Insertion;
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
        private InsertionUI insertionUI;
        private LastLoadedData lastLoadedData;
        private static AnnotationHelper instance;


        public static AnnotationHelper Instance {
            get {
                if(instance == null) 
                    instance = new AnnotationHelper();
            
                return instance; 
            }
        }
        
        public void Init(ReplayManager manager, ReplayUI ui, InsertionUI insertionUI) {
            replayManager = manager;
            replayUI = ui;
            this.insertionUI = insertionUI;
        }

        public void PlayInsertion(Annotation insertion, bool shouldStartPlaying) {
            replayManager.Pause();
            replayUI.UpdateTimeSlider();
            replayUI.updateTimeSlider = false;
            SelectInsertionInUI(insertion);
            
            SaveLastLoadedData(replayManager.GetMotionData());
            var parentFilePath = replayManager.GetLoadedFilePath();
            var parentData = System.IO.File.ReadAllBytes(parentFilePath);
            var insertionData = VRRecorder.Binary.BinaryRecordingSerializer.DeserializeAnnotation(parentData, insertion);
            insertionData.BuildArraysFromFrames();
            replayManager.SetReplayConfiguration(ReplayConfiguration.InsertionConfiguration());
            replayManager.SetMotionData(insertionData, parentFilePath);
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
        
        public void AddAnnotationToRuntimeState(Annotation annotation, bool isCommentary) {
            var motionData = replayManager.GetMotionData();
            if (isCommentary) {
                motionData.commentaries.Add(annotation);
            } else {
                motionData.insertions.Add(annotation);
            }
            replayUI.PopulateTimeline(motionData);
        }

        public void ReloadAfterAnnotationChange() {
            var loadedFilePath = replayManager.GetLoadedFilePath();
            var (data, path) = FileUtils.LoadRecording(loadedFilePath);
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
        
        internal void StopPlayingInsertion() {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            RestoreOriginalMotionData();
            replayUI.updateTimeSlider = true;
            replayUI.UpdateTimeSlider();
            replayUI.Selection = null;
        }

        // Like StopPlayingInsertion but does NOT restore the original motion data.
        // Used when the caller is about to replace the motion data anyway (e.g. loading a new clip).
        internal void CancelInsertion() {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            replayUI.updateTimeSlider = true;
            replayUI.Selection = null;
        }

        private void SelectInsertionInUI(Annotation insertion) {
            const float epsilon = 0.001f;
            var correspondingAnnotation = insertionUI.insertions.First(annotation => Math.Abs(annotation.Timestamp - insertion.timestamp) < epsilon);
            correspondingAnnotation.Select();
            correspondingAnnotation.transform.SetAsLastSibling();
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