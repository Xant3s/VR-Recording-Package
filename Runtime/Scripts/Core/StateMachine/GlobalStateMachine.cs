using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Assertions;
using UnityEngine.Events;
using VRRecorder.Insertion;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    [DisallowMultipleComponent]
    public class GlobalStateMachine : MonoBehaviour {
        [SerializeField] private RecordManager recordManager;
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private ReplayUI replayUI;
        [SerializeField] private InsertionUI insertionUI;
        [SerializeField] private RecordingIndicatorUI recordingIndicatorUI;
        [SerializeField] private RecordingSoundsEffects recordingSoundsEffects;
        [SerializeField] private ReplayModeManager replayModeManager;


        public static GlobalStateMachine Instance {
            get {
                if(!instance) instance = FindObjectOfType<GlobalStateMachine>();
                Assert.IsNotNull(instance, "No GlobalStateMachine found in the scene.");
                return instance;
            }
        }

        public static bool HasInstance => instance != null;

        public GlobalState State {
            get => state;
            private set {
                // Debug.Log($"State changing from {state} to {value}");
                state = value;
            }
        }

        [HideInInspector] public UnityEvent onStartRecording = new();
        [HideInInspector] public UnityEvent onStopRecording = new();
        [HideInInspector] public UnityEvent onEnableReplayMode = new();
        [HideInInspector] public UnityEvent onDisableReplayMode = new();


        private static GlobalStateMachine instance;
        private AnnotationHelper annotationHelper;
        private GlobalState state = GlobalState.Idle;


        private void Awake() {
            if(instance && instance != this) {
                Destroy(this);
            }
            else {
                instance = this;
            }
        }

        private void OnDestroy() {
            if(instance == this) instance = null;
        }

        private void Start() {
            annotationHelper = AnnotationHelper.Instance;
            annotationHelper.Init(replayManager, replayUI, insertionUI);
        }

        public bool IsRecording => State is GlobalState.Recording
            or GlobalState.RecordingInsertion
            or GlobalState.RecordingCommentary;

        public bool IsPlaying => State is GlobalState.Playing
            or GlobalState.PlayingInsertion
            or GlobalState.PlayingGuidanceClip
            or GlobalState.RecordingCommentary;

        public bool IsInsertionLoaded => State is GlobalState.PlayingInsertion
            or GlobalState.PausedInsertion;

        public async Task UserWantsToToggleRecordingAsync() {
            switch(State) {
                case GlobalState.Idle: {
                    State = GlobalState.Recording;
                    BeginRecording(new NewRecordingStrategy());
                    break;
                }
                case GlobalState.Recording: {
                    onStopRecording?.Invoke();
                    await StopRecording();
                    State = GlobalState.Idle;
                    break;
                }
                case GlobalState.RecordingInsertion: {
                    await StopRecording();
                    replayModeManager.StopRecordInsertion();
                    State = GlobalState.PresentingReplayUI;
                    break;
                }
                case GlobalState.RecordingCommentary: {
                    await StopRecording();
                    replayModeManager.StopRecordCommentary();
                    State = GlobalState.PresentingReplayUI;
                    replayManager.Pause();
                    break;
                }
                case GlobalState.PresentingReplayUI: {
                    var metadata = replayManager.GetMetadata();
                    if(metadata != null && replayManager.ReplayTimeInSeconds > metadata.clipLengthInSeconds) {
                        BlockRecording();
                        return;
                    }
                    State = GlobalState.RecordingInsertion;
                    BeginRecording(new InsertionStrategy(replayManager), replayManager.ReplayTimeInSeconds,
                        false);
                    replayModeManager.StartRecordInsertion();
                    break;
                }
                case GlobalState.Playing: {
                    var metadata = replayManager.GetMetadata();
                    if(metadata != null && replayManager.ReplayTimeInSeconds > metadata.clipLengthInSeconds) {
                        BlockRecording();
                        return;
                    }
                    State = GlobalState.RecordingCommentary;
                    BeginRecording(new CommentaryStrategy(replayManager), replayManager.ReplayTimeInSeconds,
                        false);
                    replayModeManager.StartRecordCommentary();
                    break;
                }
                case GlobalState.PlayingGuidanceClip or GlobalState.PresentingReplayUIWithoutClip: {
                    BlockRecording();
                    break;
                }
                default:
                    throw new InvalidOperationException($"Invalid state: {State}");
            }
        }

        public void UserWantsToToggleRecordingAudio() {
            switch(State) {
                case GlobalState.Idle:
                    State = GlobalState.Recording;
                    var config = RecordingConfiguration.Default;
                    config.recordAudio = true;
                    BeginRecording(new NewRecordingStrategy(config), 0, true);
                    break;
                case GlobalState.Recording:
                    Debug.Log($"State {State} (unchanged): toggle audio recording");
                    recordManager.ToggleAudioRecording();
                    break;
                case GlobalState.PlayingGuidanceClip:
                    BlockRecording();
                    break;
                default:
                    throw new InvalidOperationException($"Invalid state: {State}");
            }
        }

        public void UserWantsToToggleReplayUI() {
            switch(State) {
                case GlobalState.Idle:
                    SetReplayUIStateBasedOnMetadata();
                    EnableReplayMode();
                    break;
                case GlobalState.PresentingReplayUI or GlobalState.PresentingReplayUIWithoutClip:
                    State = GlobalState.Idle;
                    DisableReplayMode();
                    break;
                default:
                    Debug.LogWarning($"Cannot toggle replay UI while in state {State}. Doing nothing.");
                    break;
            }
        }

        public void UserWantsToToggleReplay() {
            switch(State) {
                case GlobalState.PresentingReplayUI:
                    State = GlobalState.Playing;
                    break;
                case GlobalState.Playing:
                    State = GlobalState.PresentingReplayUI;
                    break;
                case GlobalState.PlayingGuidanceClip:
                    State = GlobalState.PausedGuidanceClip;
                    break;
                case GlobalState.PausedGuidanceClip:
                    State = GlobalState.PlayingGuidanceClip;
                    break;
                case GlobalState.PlayingInsertion:
                    State = GlobalState.PausedInsertion;
                    break;
                case GlobalState.PausedInsertion:
                    State = GlobalState.PlayingInsertion;
                    break;
                default:
                    throw new InvalidOperationException($"Invalid state: {State}");
            }

            if(IsPlaying)
                replayManager.Play();
            else
                replayManager.Pause();
        }

        public void UserWantsToToggleGuidanceReplay() {
            switch(State) {
                case GlobalState.Idle:
                    State = GlobalState.PlayingGuidanceClip;
                    replayModeManager.SetInteractionsAllowed(false);
                    replayManager.Play();
                    break;
                case GlobalState.PlayingGuidanceClip or GlobalState.PausedGuidanceClip:
                    State = GlobalState.Idle;
                    replayModeManager.SetInteractionsAllowed(true);
                    break;
                default:
                    throw new InvalidOperationException($"Invalid state: {State}");
            }
        }

        public void UserWantsToPlayInsertion(Annotation insertion) {
            switch(State) {
                case GlobalState.Playing:
                    State = GlobalState.PlayingInsertion;
                    AnnotationHelper.Instance.PlayInsertion(insertion, true);
                    break;
                case GlobalState.PresentingReplayUI:
                    State = GlobalState.PausedInsertion;
                    AnnotationHelper.Instance.PlayInsertion(insertion, false);
                    break;
                case GlobalState.PlayingInsertion:
                    AnnotationHelper.Instance.StopPlayingInsertion();
                    AnnotationHelper.Instance.PlayInsertion(insertion, true);
                    break;
                case GlobalState.PausedInsertion:
                    AnnotationHelper.Instance.StopPlayingInsertion();
                    AnnotationHelper.Instance.PlayInsertion(insertion, false);
                    break;
                default:
                    throw new InvalidOperationException($"Invalid state: {State}");
            }
        }

        public void UserWantsToStopPlayingInsertion() {
            if(!IsInsertionLoaded)
                throw new InvalidOperationException($"Invalid state: {State}");

            AnnotationHelper.Instance.StopPlayingInsertion();
            if(State is GlobalState.PlayingInsertion) {
                State = GlobalState.Playing;
                replayManager.Play();
            }
            else {
                State = GlobalState.PresentingReplayUI;
            }
        }

        public void UserChangedLoadedClip() {
            switch(State) {
                case GlobalState.PresentingReplayUIWithoutClip or GlobalState.PresentingReplayUI:
                    SetReplayUIStateBasedOnMetadata();
                    break;
                case GlobalState.PlayingInsertion or GlobalState.PausedInsertion:
                    AnnotationHelper.Instance.CancelInsertion();
                    SetReplayUIStateBasedOnMetadata();
                    break;
                default:
                    throw new InvalidOperationException($"Invalid state: {State}");
            }
        }

        internal void FinishedPlaying() {
            switch(State) {
                case GlobalState.Playing:
                    State = GlobalState.PresentingReplayUI;
                    break;
                case GlobalState.PlayingInsertion:
                    State = GlobalState.PausedInsertion;
                    break;
                case GlobalState.PlayingGuidanceClip:
                    UserWantsToToggleGuidanceReplay();
                    break;
                case GlobalState.RecordingCommentary:
                    // Stay at the last frame while the commentary recording continues.
                    // The user can stop recording to end the commentary.
                    break;
                default:
                    throw new InvalidOperationException($"Invalid state: {State}");
            }
        }

        private void SetReplayUIStateBasedOnMetadata() {
            if(replayManager.GetMetadata() != null)
                State = GlobalState.PresentingReplayUI;
            else
                State = GlobalState.PresentingReplayUIWithoutClip;
        }

        private void EnableReplayMode() {
            recordingIndicatorUI.OnEnableReplayMode();
            onEnableReplayMode?.Invoke();
            replayModeManager.SetReplayModeEnabled(true);
        }

        private void DisableReplayMode() {
            recordingIndicatorUI.OnDisableReplayMode();
            onDisableReplayMode?.Invoke();
            replayModeManager.SetReplayModeEnabled(false);
        }

        private void BeginRecording(IRecordingStrategy strategy, float relativeStartTimestamp = 0,
            bool fireEvent = true) {
            if(fireEvent) onStartRecording?.Invoke();
            recordManager.StartRecording(strategy, relativeStartTimestamp);
            recordingIndicatorUI.OnStartRecording();
            recordingSoundsEffects.PlayRecordStartSfx();
        }

        private async Task StopRecording() {
            await recordManager.StopRecording();
            replayUI.PopulateReplayClipDropdown();
            recordingIndicatorUI.OnStopRecording();
            recordingSoundsEffects.PlayRecordStopSfx();
        }

        private void BlockRecording() {
            recordingIndicatorUI.OnBlockRecording();
            recordingSoundsEffects.PlayBlockedSfx();
        }
    }
}