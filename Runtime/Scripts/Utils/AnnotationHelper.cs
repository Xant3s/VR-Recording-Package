using System;
using System.Linq;
using System.Threading.Tasks;
using VRRecorder.BranchingRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    internal struct LastLoadedData {
        public Metadata metadata;
        public string filePath;
        public float normalizedReplayTime;
    }


    public class AnnotationHelper {
        private ReplayManager replayManager;
        private ReplayUI replayUI;
        private BranchingRecordingUI branchingRecordingUI;
        private LastLoadedData lastLoadedData;
        private static AnnotationHelper instance;


        public static AnnotationHelper Instance {
            get {
                if(instance == null)
                    instance = new AnnotationHelper();

                return instance;
            }
        }

        public void Init(ReplayManager manager, ReplayUI ui, BranchingRecordingUI branchingRecordingUI) {
            replayManager = manager;
            replayUI = ui;
            this.branchingRecordingUI = branchingRecordingUI;
        }

        public void PlayBranchingRecording(Annotation branchingRecording, bool shouldStartPlaying) {
            replayManager.Pause();
            replayUI.UpdateTimeSlider();
            replayUI.updateTimeSlider = false;
            SelectBranchingRecordingInUI(branchingRecording);
            SaveLastLoadedData(replayManager.GetMetadata());
            var branchingRecordingData = replayManager.Reader.LoadAnnotation(branchingRecording);
            var parentFilePath = replayManager.GetLoadedFilePath();
            replayManager.SetReplayConfiguration(ReplayConfiguration.BranchingRecordingConfiguration());
            replayManager.LoadRecording(branchingRecordingData, parentFilePath);
            if(shouldStartPlaying) replayManager.Play();
        }

        public void JumpToNextAnnotation() {
            var stateMachine = GlobalStateMachine.Instance;

            if(stateMachine.IsBranchingRecordingLoaded) {
                stateMachine.UserWantsToStopPlayingBranchingRecording();
                return;
            }

            var currentTimestamp = replayManager.GetCurrentTimestamp();
            var metadata = replayManager.GetMetadata();
            var searchStartTime = currentTimestamp + 0.1f;

            if(MetadataUtils.TryFindAnnotationTimestamp(metadata, searchStartTime, true, out var targetTime)) {
                JumpToAnnotation(targetTime);
            }
        }

        public void JumpToPreviousAnnotation() {
            var stateMachine = GlobalStateMachine.Instance;

            if(stateMachine.IsBranchingRecordingLoaded) {
                stateMachine.UserWantsToStopPlayingBranchingRecording();
                return;
            }

            var currentTimestamp = replayManager.GetCurrentTimestamp();
            var metadata = replayManager.GetMetadata();
            var searchStartTime = currentTimestamp - 0.1f;

            if(MetadataUtils.TryFindAnnotationTimestamp(metadata, searchStartTime, false, out var targetTime)) {
                JumpToAnnotation(targetTime);
            }
        }

        public async Task AddAnnotationToRuntimeState(Annotation annotation, bool isVoiceover) {
            var metadata = replayManager.GetMetadata();
            if(isVoiceover) {
                metadata.Voiceovers.Add(annotation);
            }
            else {
                metadata.BranchingRecordings.Add(annotation);
            }

            await replayManager.RefreshMetadata();
            replayUI.PopulateTimeline(metadata);
        }

        public async Task ReloadAfterAnnotationChange() {
            var loadedFilePath = replayManager.GetLoadedFilePath();
            var (data, path, reader) = await FileUtils.LoadRecording(loadedFilePath);
            replayManager.LoadRecording(data, loadedFilePath, reader);
            replayUI.PopulateTimeline(data);
        }

        public void SaveLastLoadedData(Metadata metadata) {
            var loadedFilePath = replayManager.GetLoadedFilePath();
            lastLoadedData = new LastLoadedData {
                metadata = metadata,
                filePath = loadedFilePath,
                normalizedReplayTime = replayManager.NormalizedReplayTime
            };
        }

        internal void RestoreOriginalMetadata() {
            replayManager.Reader?.LoadPrimary();
            replayManager.LoadRecording(lastLoadedData.metadata, lastLoadedData.filePath);
            replayManager.JumpToTime(lastLoadedData.normalizedReplayTime);
        }

        internal void StopPlayingBranchingRecording() {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            RestoreOriginalMetadata();
            replayUI.updateTimeSlider = true;
            replayUI.UpdateTimeSlider();
            replayUI.Selection = null;
        }

        // Like StopPlayingBranchingRecording but does NOT restore the original motion data.
        // Used when the caller is about to replace the motion data anyway (e.g. loading a new clip).
        internal void CancelBranchingRecording() {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            replayUI.updateTimeSlider = true;
            replayUI.Selection = null;
        }

        private void SelectBranchingRecordingInUI(Annotation branchingRecording) {
            const float epsilon = 0.001f;
            var correspondingAnnotation = branchingRecordingUI.branchingRecordings.First(annotation =>
                Math.Abs(annotation.Timestamp - branchingRecording.timestamp) < epsilon);
            correspondingAnnotation.Select();
            correspondingAnnotation.transform.SetAsLastSibling();
        }

        private void JumpToAnnotation(float targetTimestamp) {
            var normalizedTargetTime = targetTimestamp / replayManager.ClipLengthInSeconds;
            replayManager.JumpToTime(normalizedTargetTime);
            TryToPlayBranchingRecording(targetTimestamp);
        }

        private void TryToPlayBranchingRecording(float timestamp) {
            var metadata = replayManager.GetMetadata();
            var branchingRecording = MetadataUtils.TryGetBranchingRecordingThatStartsAtTimestamp(metadata, timestamp);
            if(branchingRecording == null) return;

            GlobalStateMachine.Instance.UserWantsToPlayBranchingRecording(branchingRecording);
        }
    }
}