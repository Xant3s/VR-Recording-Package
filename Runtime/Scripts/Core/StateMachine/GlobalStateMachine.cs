using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;
using VRRecorder.BranchingRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    [DisallowMultipleComponent]
    public class GlobalStateMachine : Singleton<GlobalStateMachine> {
        [SerializeField] private RecordManager recordManager;
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private ReplayUI replayUI;
        [SerializeField] private BranchingRecordingUI branchingRecordingUI;
        [SerializeField] private RecordingIndicatorUI recordingIndicatorUI;
        [SerializeField] private BlockedActionNotifier blockedActionNotifier;
        [SerializeField] private RecordingSoundsEffects recordingSoundsEffects;
        [SerializeField] private ReplayModeManager replayModeManager;

        public event Action<GlobalState> OnStateChanged;

        public GlobalState State {
            get => state;
            private set {
                // Debug.Log($"State changing from {state} to {value}");
                state = value;
                OnStateChanged?.Invoke(value);
            }
        }

        [HideInInspector] public UnityEvent onStartRecording = new();
        [HideInInspector] public UnityEvent onStopRecording = new();
        [HideInInspector] public UnityEvent onEnableReplayMode = new();
        [HideInInspector] public UnityEvent onDisableReplayMode = new();
        [HideInInspector] public UnityEvent onStartBranchingRecording = new();
        [HideInInspector] public UnityEvent onStopBranchingRecording = new();

        private AnnotationHelper annotationHelper;
        private GlobalState state = GlobalState.Idle;
        private string lastRecordedFilePath;
        private bool isQuitting;

        private void Start() {
            annotationHelper = AnnotationHelper.Instance;
            annotationHelper.Init(replayManager, replayUI, branchingRecordingUI);
            Application.wantsToQuit += OnWantsToQuit;
        }

        private new void OnDestroy() {
            Application.wantsToQuit -= OnWantsToQuit;
        }

        private bool OnWantsToQuit() {
            if(!IsRecording || isQuitting) return true;
            isQuitting = true;
            Notify("Saving recording...");
            SaveRecordingThenQuit();
            return false;
        }

        // ReSharper disable once AsyncVoidMethod
        private async void SaveRecordingThenQuit() {
            try {
                var timeoutTask = Task.Delay(5000);
                var stopTask = StopRecording();
                await Task.WhenAny(stopTask, timeoutTask);
            }
            catch(Exception e) {
                Debug.LogError($"[GlobalStateMachine] Error saving recording on quit: {e}");
            }
            Application.Quit();
        }

        public bool IsRecording => State is GlobalState.Recording
            or GlobalState.RecordingBranchingRecording
            or GlobalState.RecordingVoiceover;

        public bool IsPlaying => State is GlobalState.Playing
            or GlobalState.PlayingBranchingRecording
            or GlobalState.PlayingGuidanceClip
            or GlobalState.RecordingVoiceover;

        public bool IsBranchingRecordingLoaded => State is GlobalState.PlayingBranchingRecording
            or GlobalState.PausedBranchingRecording
            or GlobalState.FinishedBranchingRecording;

        public async Task UserWantsToToggleRecordingAsync() {
            switch(State) {
                case GlobalState.Idle: {
                    State = GlobalState.Recording;
                    await BeginRecordingAsync(new NewRecordingStrategy());
                    break;
                }
                case GlobalState.Recording: {
                    try { onStopRecording?.Invoke(); }
                    catch(Exception e) { Debug.LogError($"[GlobalStateMachine] onStopRecording listener error: {e}"); }
                    lastRecordedFilePath = recordManager.ActiveWriter?.FilePath;
                    await StopRecording();
                    State = GlobalState.Idle;
                    break;
                }
                case GlobalState.RecordingBranchingRecording: {
                    await StopRecording();
                    onStopBranchingRecording?.Invoke();
                    replayModeManager.StopRecordBranchingRecording();
                    replayUI.SetReplayControlsInteractable(true);
                    State = GlobalState.PresentingReplayUI;
                    replayUI.PopulateTimeline(replayManager.GetMetadata());
                    replayUI.UpdateTimeSlider();
                    break;
                }
                case GlobalState.RecordingVoiceover: {
                    await StopRecording();
                    replayModeManager.StopRecordVoiceover();
                    replayUI.SetReplayControlsInteractable(true);
                    State = GlobalState.PresentingReplayUI;
                    replayManager.Pause();
                    break;
                }
                case GlobalState.PresentingReplayUI: {
                    var metadata = replayManager.GetMetadata();
                    if(metadata != null && replayManager.ReplayTimeInSeconds > metadata.clipLengthInSeconds) {
                        Notify("Cannot record past the end of the original clip.");
                        return;
                    }
                    State = GlobalState.RecordingBranchingRecording;
                    replayUI.SetReplayControlsInteractable(false);
                    await BeginRecordingAsync(new BranchingRecordingStrategy(replayManager), replayManager.ReplayTimeInSeconds,
                        false);
                    onStartBranchingRecording?.Invoke();
                    replayModeManager.StartRecordBranchingRecording();
                    break;
                }
                case GlobalState.Playing: {
                    var metadata = replayManager.GetMetadata();
                    if(metadata != null && replayManager.ReplayTimeInSeconds > metadata.clipLengthInSeconds) {
                        Notify("Cannot record past the end of the original clip.");
                        return;
                    }
                    State = GlobalState.RecordingVoiceover;
                    replayUI.SetReplayControlsInteractable(false);
                    await BeginRecordingAsync(new VoiceoverStrategy(replayManager), replayManager.ReplayTimeInSeconds,
                        false);
                    replayModeManager.StartRecordVoiceover();
                    break;
                }
                case GlobalState.PlayingGuidanceClip: {
                    Notify("Stop guidance playback first.");
                    break;
                }
                case GlobalState.PresentingReplayUIWithoutClip: {
                    Notify("Exit replay mode or load a clip.");
                    break;
                }
                case GlobalState.PlayingBranchingRecording:
                case GlobalState.PausedBranchingRecording:
                case GlobalState.FinishedBranchingRecording: 
                    Notify("Stop the branching replay first.");
                    break;
                case GlobalState.PausedGuidanceClip:
                    Notify("Stop the guidance replay first.");
                    break;
                default:
                    throw new InvalidOperationException($"Invalid state: {State}");
            }
        }

        public void UserWantsToToggleRecording() {
            UserWantsToToggleRecordingAsync().RunAsCoroutine(this);
        }

        public async Task UserWantsToToggleRecordingAudioAsync() {
            switch(State) {
                case GlobalState.Idle:
                    State = GlobalState.Recording;
                    var config = RecordingConfiguration.Default;
                    config.recordAudio = true;
                    await BeginRecordingAsync(new NewRecordingStrategy(config), 0, true);
                    break;
                case GlobalState.Recording:
                    await recordManager.ToggleAudioRecording();
                    break;
                case GlobalState.PlayingGuidanceClip:
                    Notify("Stop guidance playback first.");
                    break;
                case GlobalState.RecordingBranchingRecording:
                case GlobalState.RecordingVoiceover:
                    Notify("Stop recording first.");
                    break;
                default:
                    throw new InvalidOperationException($"Invalid state: {State}");
            }
        }

        public void UserWantsToToggleRecordingAudio() {
            UserWantsToToggleRecordingAudioAsync().RunAsCoroutine(this);
        }

        public void UserWantsToToggleReplayUI() {
            switch(State) {
                case GlobalState.Idle:
                    if(ReplayModeManager.IsAnyObjectBeingInteracted()) {
                        Notify("Let go of the object first.");
                        return;
                    }
                    if(!string.IsNullOrEmpty(lastRecordedFilePath)) {
                        replayUI.SelectClipByPath(lastRecordedFilePath);
                        lastRecordedFilePath = null;
                        State = GlobalState.PresentingReplayUI;
                    }
                    else {
                        SetReplayUIStateBasedOnMetadata();
                    }
                    EnableReplayMode();
                    break;
                case GlobalState.PresentingReplayUI or GlobalState.PresentingReplayUIWithoutClip:
                    replayManager.JumpToTime(0);
                    replayManager.StopPlayers();
                    State = GlobalState.Idle;
                    DisableReplayMode();
                    break;
                case GlobalState.PausedBranchingRecording or GlobalState.FinishedBranchingRecording:
                    onStopBranchingRecording?.Invoke();
                    AnnotationHelper.Instance.StopPlayingBranchingRecording();
                    replayUI.SetRecordButtonInteractable(true);
                    replayManager.JumpToTime(0);
                    replayUI.PopulateTimeline(replayManager.GetMetadata());
                    replayUI.UpdateTimeSlider();
                    State = GlobalState.Idle;
                    DisableReplayMode();
                    break;
                case GlobalState.Playing:
                    replayManager.JumpToTime(0);
                    replayManager.StopPlayers();
                    State = GlobalState.Idle;
                    DisableReplayMode();
                    break;
                case GlobalState.PlayingBranchingRecording:
                    onStopBranchingRecording?.Invoke();
                    AnnotationHelper.Instance.StopPlayingBranchingRecording();
                    replayUI.SetRecordButtonInteractable(true);
                    replayManager.JumpToTime(0);
                    replayManager.StopPlayers();
                    State = GlobalState.Idle;
                    DisableReplayMode();
                    break;
                default:
                    Notify(IsRecording ? "Stop recording first." : "Stop the replay first.");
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
                case GlobalState.PlayingBranchingRecording:
                    State = GlobalState.PausedBranchingRecording;
                    break;
                case GlobalState.PausedBranchingRecording or GlobalState.FinishedBranchingRecording:
                    State = GlobalState.PlayingBranchingRecording;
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
                    ReplayModeManager.SetInteractionsAllowed(false);
                    replayManager.Play();
                    break;
                case GlobalState.PlayingGuidanceClip or GlobalState.PausedGuidanceClip:
                    replayManager.StopPlayers();
                    State = GlobalState.Idle;
                    ReplayModeManager.SetInteractionsAllowed(true);
                    break;
                default:
                    throw new InvalidOperationException($"Invalid state: {State}");
            }
        }

        public void UserWantsToPlayBranchingRecording(Annotation branchingRecording) {
            replayUI.SetRecordButtonInteractable(false);
            
            switch(State) {
                case GlobalState.Playing:
                    State = GlobalState.PlayingBranchingRecording;
                    AnnotationHelper.Instance.PlayBranchingRecording(branchingRecording, true);
                    break;
                case GlobalState.PresentingReplayUI:
                    State = GlobalState.PausedBranchingRecording;
                    AnnotationHelper.Instance.PlayBranchingRecording(branchingRecording, false);
                    break;
                case GlobalState.PlayingBranchingRecording:
                    AnnotationHelper.Instance.StopPlayingBranchingRecording();
                    AnnotationHelper.Instance.PlayBranchingRecording(branchingRecording, true);
                    break;
                case GlobalState.PausedBranchingRecording or GlobalState.FinishedBranchingRecording:
                    AnnotationHelper.Instance.StopPlayingBranchingRecording();
                    AnnotationHelper.Instance.PlayBranchingRecording(branchingRecording, false);
                    break;
                default:
                    throw new InvalidOperationException($"Invalid state: {State}");
            }
        }

        public void UserWantsToStopPlayingBranchingRecording() {
            StopBranchingRecordingAndJumpTo(null);
        }

        public void StopBranchingRecordingAndJumpTo(float? normalizedJumpTarget) {
            if(!IsBranchingRecordingLoaded)
                throw new InvalidOperationException($"Invalid state: {State}");

            var wasPlaying = State is GlobalState.PlayingBranchingRecording;
            onStopBranchingRecording?.Invoke();
            var targetTime = AnnotationHelper.Instance.StopPlayingBranchingRecording();
            if(normalizedJumpTarget.HasValue)
                targetTime = normalizedJumpTarget.Value;
            State = wasPlaying ? GlobalState.Playing : GlobalState.PresentingReplayUI;
            replayUI.SetRecordButtonInteractable(true);
            if(wasPlaying) {
                replayManager.Play(targetTime);
            }
            else {
                replayManager.JumpToTime(targetTime);
            }
            replayUI.PopulateTimeline(replayManager.GetMetadata());
        }

        public void UserChangedLoadedClip() {
            var isBranching = State is GlobalState.PlayingBranchingRecording or GlobalState.PausedBranchingRecording;
            
            switch(State) {
                case GlobalState.PresentingReplayUIWithoutClip or GlobalState.PresentingReplayUI:
                    SetReplayUIStateBasedOnMetadata();
                    break;
                case GlobalState.PlayingBranchingRecording or GlobalState.PausedBranchingRecording or GlobalState.FinishedBranchingRecording:
                    AnnotationHelper.Instance.CancelBranchingRecording();
                    SetReplayUIStateBasedOnMetadata();
                    replayUI.PopulateTimeline(replayManager.GetMetadata());
                    break;
                default:
                    throw new InvalidOperationException($"Invalid state: {State}");
            }

            if(isBranching) {
                replayUI.SetRecordButtonInteractable(true);
            }
        }

        internal void FinishedPlaying() {
            switch(State) {
                case GlobalState.Playing:
                    State = GlobalState.PresentingReplayUI;
                    break;
                case GlobalState.PlayingBranchingRecording:
                    State = GlobalState.FinishedBranchingRecording;
                    break;
                case GlobalState.PlayingGuidanceClip:
                    UserWantsToToggleGuidanceReplay();
                    break;
                case GlobalState.RecordingVoiceover:
                    // Stay at the last frame while the voiceover recording continues.
                    // The user can stop recording to end the voiceover.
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
            try { onEnableReplayMode?.Invoke(); }
            catch(Exception e) { Debug.LogError($"[GlobalStateMachine] onEnableReplayMode listener error: {e}"); }
            replayModeManager.SetReplayModeEnabled(true);
        }

        private void DisableReplayMode() {
            recordingIndicatorUI.OnDisableReplayMode();
            try { onDisableReplayMode?.Invoke(); }
            catch(Exception e) { Debug.LogError($"[GlobalStateMachine] onDisableReplayMode listener error: {e}"); }
            replayModeManager.SetReplayModeEnabled(false);
        }

        private async Task BeginRecordingAsync(IRecordingStrategy strategy, float relativeStartTimestamp = 0, bool fireEvent = true) {
            await recordManager.StartRecordingAsync(strategy, relativeStartTimestamp);

            if(fireEvent) {
                try { onStartRecording?.Invoke(); }
                catch(Exception e) { Debug.LogError($"[GlobalStateMachine] onStartRecording listener error: {e}"); }
            }

            switch(State) {
                case GlobalState.RecordingVoiceover:
                    recordingIndicatorUI.OnStartVoiceoverRecording();
                    break;
                case GlobalState.RecordingBranchingRecording:
                    recordingIndicatorUI.OnStartBranchingRecording();
                    break;
                default:
                    recordingIndicatorUI.OnStartRecording();
                    break;
            }

            recordingSoundsEffects.PlayRecordStartSfx();
        }

        private async Task StopRecording() {
            await recordManager.StopRecording();
            replayUI.PopulateReplayClipDropdown();
            recordingIndicatorUI.OnStopRecording();
            recordingSoundsEffects.PlayRecordStopSfx();
        }

        internal void Notify(string message) {
            blockedActionNotifier.NotifyBlockedAction(message);
        }
    }
}