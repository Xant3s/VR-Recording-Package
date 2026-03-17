using System;
using System.Linq;
using System.Threading.Tasks;
using VRRecorder.Insertion;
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

            SaveLastLoadedData(replayManager.GetMetadata());
            var insertionData = replayManager.Reader.LoadAnnotation(insertion);
            var parentFilePath = replayManager.GetLoadedFilePath();
            replayManager.SetReplayConfiguration(ReplayConfiguration.InsertionConfiguration());
            replayManager.LoadRecording(insertionData, parentFilePath);
            if(shouldStartPlaying) replayManager.Play();
        }

        public void JumpToNextAnnotation() {
            var stateMachine = GlobalStateMachine.Instance;

            if(stateMachine.IsInsertionLoaded) {
                stateMachine.UserWantsToStopPlayingInsertion();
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

            if(stateMachine.IsInsertionLoaded) {
                stateMachine.UserWantsToStopPlayingInsertion();
                return;
            }

            var currentTimestamp = replayManager.GetCurrentTimestamp();
            var metadata = replayManager.GetMetadata();
            var searchStartTime = currentTimestamp - 0.1f;

            if(MetadataUtils.TryFindAnnotationTimestamp(metadata, searchStartTime, false, out var targetTime)) {
                JumpToAnnotation(targetTime);
            }
        }

        public async Task AddAnnotationToRuntimeState(Annotation annotation, bool isCommentary) {
            var metadata = replayManager.GetMetadata();
            if(isCommentary) {
                metadata.commentaries.Add(annotation);
            }
            else {
                metadata.insertions.Add(annotation);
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

        internal void StopPlayingInsertion() {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            RestoreOriginalMetadata();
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
            var correspondingAnnotation = insertionUI.insertions.First(annotation =>
                Math.Abs(annotation.Timestamp - insertion.timestamp) < epsilon);
            correspondingAnnotation.Select();
            correspondingAnnotation.transform.SetAsLastSibling();
        }

        private void JumpToAnnotation(float targetTimestamp) {
            var normalizedTargetTime = targetTimestamp / replayManager.ClipLengthInSeconds;
            replayManager.JumpToTime(normalizedTargetTime);
            TryToPlayInsertion(targetTimestamp);
        }

        private void TryToPlayInsertion(float timestamp) {
            var metadata = replayManager.GetMetadata();
            var insertion = MetadataUtils.TryGetInsertionThatStartsAtTimestamp(metadata, timestamp);
            if(insertion == null) return;

            GlobalStateMachine.Instance.UserWantsToPlayInsertion(insertion);
        }
    }
}