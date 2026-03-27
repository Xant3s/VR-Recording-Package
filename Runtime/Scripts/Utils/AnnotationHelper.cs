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
            // Jump the parent timeline to the branching recording's start time so the UI reflects
            // where we'll return to after the branching recording finishes.
            var normalizedBranchStart = replayManager.ClipLengthInSeconds > 0
                ? branchingRecording.timestamp / replayManager.ClipLengthInSeconds
                : 0f;
            replayManager.JumpToTime(normalizedBranchStart);
            replayUI.UpdateTimeSlider();
            replayUI.updateTimeSlider = false;
            SelectBranchingRecordingInUI(branchingRecording);
            SaveLastLoadedData(replayManager.GetMetadata());
            var branchingRecordingData = replayManager.Reader.LoadAnnotation(branchingRecording);
            var parentFilePath = replayManager.GetLoadedFilePath();
            replayManager.SetReplayConfiguration(ReplayConfiguration.BranchingRecordingConfiguration());
            replayManager.LoadRecording(branchingRecordingData, parentFilePath, replayManager.Reader);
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

            // Search slightly ahead to skip past the current position, but at time 0
            // search slightly before so we can find annotations that start at 0.
            const float epsilon = 0.001f;
            var searchStartTime = currentTimestamp + epsilon;
            if(currentTimestamp < 0.00001f) searchStartTime = -epsilon;

            if(MetadataUtils.TryFindAnnotationTimestamp(metadata, searchStartTime, true, out var targetTime)) {
                JumpToAnnotation(targetTime, true);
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

            // Use frameDuration-based epsilon to skip past the offset that JumpToAnnotation applies
            var frameDuration = metadata.framesPerSecond > 0 ? 1.5f / metadata.framesPerSecond : 0.06f;
            var searchStartTime = currentTimestamp - frameDuration;

            if(MetadataUtils.TryFindAnnotationTimestamp(metadata, searchStartTime, false, out var targetTime)) {
                JumpToAnnotation(targetTime, false);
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
        }

        public async Task ReloadAfterAnnotationChange() {
            var loadedFilePath = replayManager.GetLoadedFilePath();
            var savedTime = replayManager.NormalizedReplayTime;
            var (data, path, reader) = await FileUtils.LoadRecording(loadedFilePath);
            replayManager.LoadRecording(data, loadedFilePath, reader);
            replayManager.JumpToTime(savedTime);
        }

        public void SaveLastLoadedData(Metadata metadata) {
            var loadedFilePath = replayManager.GetLoadedFilePath();
            lastLoadedData = new LastLoadedData {
                metadata = metadata,
                filePath = loadedFilePath,
                normalizedReplayTime = replayManager.NormalizedReplayTime
            };
        }

        internal float RestoreOriginalMetadata() {
            replayManager.StopPlayers();
            // Undo branching recording events by seeking to its start while its EventIndex is still active.
            replayManager.JumpToTime(0);
            replayManager.Reader?.LoadPrimary();
            replayManager.LoadRecording(lastLoadedData.metadata, lastLoadedData.filePath, replayManager.Reader);

            var metadata = lastLoadedData.metadata;
            var frameDuration = metadata.framesPerSecond > 0 ? 1.1f / metadata.framesPerSecond : 0.05f;
            var normalizedFrameOffset = frameDuration / replayManager.ClipLengthInSeconds;
            return lastLoadedData.normalizedReplayTime + normalizedFrameOffset;
        }

        internal float StopPlayingBranchingRecording() {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            var targetTime = RestoreOriginalMetadata();
            replayUI.updateTimeSlider = true;
            replayUI.Selection = null;
            return targetTime;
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
            var correspondingAnnotation = branchingRecordingUI.branchingRecordings.FirstOrDefault(annotation =>
                Math.Abs(annotation.Timestamp - branchingRecording.timestamp) < epsilon);

            if(correspondingAnnotation != null) {
                correspondingAnnotation.Select();
                correspondingAnnotation.transform.SetAsLastSibling();
            }
        }

        private void JumpToAnnotation(float targetTimestamp, bool searchForward) {
            var metadata = replayManager.GetMetadata();
            var normalizedTargetTime = targetTimestamp / replayManager.ClipLengthInSeconds;
            
            var frameDuration = metadata.framesPerSecond > 0 ? 1.1f / metadata.framesPerSecond : 0.05f;
            if(!searchForward) frameDuration = -frameDuration;
            
            normalizedTargetTime += frameDuration / replayManager.ClipLengthInSeconds;

            replayManager.JumpToTime(normalizedTargetTime);
            if(!TryToPlayBranchingRecording(targetTimestamp))
                TrySelectVoiceover(targetTimestamp);
        }

        private void TrySelectVoiceover(float timestamp) {
            const float epsilon = 0.001f;
            var voiceover = replayUI.voiceoverUI.voiceovers.FirstOrDefault(v =>
                Math.Abs(v.Timestamp - timestamp) < epsilon);

            if(voiceover != null) {
                voiceover.Select();
                voiceover.transform.SetAsLastSibling();
            }
            else {
                replayUI.Selection = null;
            }
        }

        private bool TryToPlayBranchingRecording(float timestamp) {
            var metadata = replayManager.GetMetadata();
            var branchingRecording = MetadataUtils.TryGetBranchingRecordingThatStartsAtTimestamp(metadata, timestamp);
            if(branchingRecording == null) return false;

            GlobalStateMachine.Instance.UserWantsToPlayBranchingRecording(branchingRecording);
            return true;
        }
    }
}