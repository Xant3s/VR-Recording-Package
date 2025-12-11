using System;
using System.IO;
using System.Linq;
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

        public GlobalState State { get; private set; } = GlobalState.Idle;
        
        [HideInInspector] public UnityEvent OnStartRecording = new();
        [HideInInspector] public UnityEvent OnStopRecording = new();
        [HideInInspector] public UnityEvent OnEnableReplayMode = new();
        [HideInInspector] public UnityEvent OnDisableReplayMode = new();

        
        private static GlobalStateMachine instance;
        private static AnnotationHelper annotaionHelper;


        private void Awake() {
            if(Instance && Instance != this) {
                Destroy(this);
            }
        }

        private void Start() {
            annotaionHelper = new AnnotationHelper(replayManager);
        }

        public bool IsRecording => State is GlobalState.Recording 
                                         or GlobalState.RecordingInsertion  
                                         or GlobalState.RecordingCommentary;
        
        public bool IsPlaying => State is GlobalState.Playing 
                                       or GlobalState.PlayingInsertion
                                       or GlobalState.PlayingGuidanceRecording;
        
        public bool IsInsertionLoaded => State is GlobalState.PlayingInsertion
                                               or GlobalState.PausedInsertion;

        public void UserWantsToToggleRecording() {
            switch(State) {
                case GlobalState.Idle: {
                    Debug.Log($"State changing from {State} to {GlobalState.Recording}");
                    State = GlobalState.Recording;
                    OnStartRecording?.Invoke();
                    StartRecording();
                    break;
                }
                case GlobalState.Recording: {
                    Debug.Log($"State changing from {State} to {GlobalState.Idle}");
                    OnStopRecording?.Invoke();
                    StopRecording();
                    State = GlobalState.Idle;
                    break;
                }
                case GlobalState.RecordingInsertion: {
                    Debug.Log($"State changing from {State} to {GlobalState.PresentingReplayUI}");
                    StopRecording();
                    replayModeManager.StopRecordInsertion();
                    var loadedFilePath = replayManager.GetLoadedFilePath();
                    var data = FileUtils.LoadMotionDataFromFile(loadedFilePath);
                    replayManager.SetMotionData(data, loadedFilePath);
                    replayUI.PopulateTimeline(data);
                    State = GlobalState.PresentingReplayUI;
                    break;
                }
                case GlobalState.RecordingCommentary: {
                    Debug.Log($"State changing from {State} to {GlobalState.PresentingReplayUI}");
                    StopRecording();
                    replayModeManager.StopRecordCommentary();
                    var loadedFilePath = replayManager.GetLoadedFilePath();
                    var data = FileUtils.LoadMotionDataFromFile(loadedFilePath);
                    replayManager.SetMotionData(data, loadedFilePath);
                    replayUI.PopulateTimeline(data);
                    State = GlobalState.PresentingReplayUI;
                    replayManager.Pause();
                    break;
                }
                case GlobalState.PresentingReplayUI: {
                    Debug.Log($"State changing from {State} to {GlobalState.RecordingInsertion}");
                    State = GlobalState.RecordingInsertion;
                    recordManager.SetRecordingConfiguration(RecordingConfiguration.InsertionConfiguration);
                    StartRecording(replayManager.ReplayTimeInSeconds);
                    replayModeManager.StartRecordInsertion();
                    break;
                }
                case GlobalState.Playing: {
                    Debug.Log($"State changing from {State} to {GlobalState.RecordingCommentary}");
                    State = GlobalState.RecordingCommentary;
                    recordManager.SetRecordingConfiguration(RecordingConfiguration.CommentaryConfiguration);
                    StartRecording(replayManager.ReplayTimeInSeconds);
                    replayModeManager.StartRecordCommentary();
                    break;
                }
                case GlobalState.PlayingGuidanceRecording: {
                    Debug.Log($"State {State} (unchanged): Playing blocked recording");
                    recordingIndicatorUI.OnBlockRecording();
                    recordingSoundsEffects.PlayBlockedSfx();
                    break;
                }
                default:
                    Debug.LogError($"Invalid state: {State}");
                    throw new ArgumentOutOfRangeException();
            }
        }

        public void UserWantsToToggleRecordingAudio() {
            switch(State) {
                case GlobalState.Idle:
                    Debug.Log($"State changing from {State} to {GlobalState.Recording} with audio");
                    State = GlobalState.Recording;
                    var config = recordManager.RecordingConfiguration;
                    config.recordAudio = true;
                    recordManager.SetRecordingConfiguration(config);
                    OnStartRecording?.Invoke();
                    recordManager.StartRecording();
                    break;
                case GlobalState.Recording:
                    Debug.Log($"State {State} (unchanged): toggle audio recording");
                    recordManager.ToggleAudioRecording();
                    break;
                case GlobalState.RecordingInsertion:    // TODO: remove unsupported transitions
                    throw new NotImplementedException();
                    break;
                case GlobalState.RecordingCommentary:
                    throw new NotImplementedException();
                    break;
                case GlobalState.PresentingReplayUI:
                    throw new NotImplementedException();
                    break;
                case GlobalState.Playing:
                    Debug.Log($"State {State}: Cannot start audio recording while playing");
                    throw new NotImplementedException();
                    break;
                case GlobalState.PlayingGuidanceRecording:
                    Debug.Log($"State {State} (unchanged): Playing blocked recording with audio");
                    recordingIndicatorUI.OnBlockRecording();
                    recordingSoundsEffects.PlayBlockedSfx();
                    break;
                default:
                    Debug.LogError($"Invalid state: {State}");
                    throw new ArgumentOutOfRangeException();
            }
        }

        public void UserWantsToToggleReplayUI() {
            switch(State) {
                case GlobalState.Idle:
                    Debug.Log($"State changing from {State} to {GlobalState.PresentingReplayUI}");
                    State = GlobalState.PresentingReplayUI;
                    recordingIndicatorUI.OnEnableReplayMode();
                    OnEnableReplayMode?.Invoke();
                    replayModeManager.SetReplayUiPanelVisible(true);
                    replayModeManager.SetInteractionsAllowed(false);
                    break;
                case GlobalState.Recording:
                    Debug.Log($"State changing from {State} to {GlobalState.PresentingReplayUI}");
                    State = GlobalState.PresentingReplayUI;
                    StopRecording();
                    break;
                case GlobalState.RecordingInsertion:    // TODO: remove unsupported transitions
                    throw new NotImplementedException();
                    break;
                case GlobalState.RecordingCommentary:
                    throw new NotImplementedException();
                    break;
                case GlobalState.PresentingReplayUI:
                    Debug.Log($"State changing from {State} to {GlobalState.Idle}");
                    State = GlobalState.Idle;
                    recordingIndicatorUI.OnDisableReplayMode();
                    OnDisableReplayMode?.Invoke();
                    replayModeManager.SetReplayUiPanelVisible(false);
                    replayModeManager.SetInteractionsAllowed(true);
                    break;
                case GlobalState.Playing:
                    throw new NotImplementedException();
                    Debug.Log($"State changing from {State} to {GlobalState.Idle}");
                    break;
                case GlobalState.PlayingGuidanceRecording:
                    Debug.Log($"Cannot change from current state {State}, blocked.");
                    recordingIndicatorUI.OnBlockRecording();
                    break;
                default: {
                    Debug.LogError($"Invalid state: {State}");
                    throw new ArgumentOutOfRangeException();
                }
            }
        }

        public void UserWantsToToggleReplay() {
            switch(State) {
                case GlobalState.PresentingReplayUI:
                    Debug.Log($"State changing from {State} to {GlobalState.Playing}");
                    State = GlobalState.Playing;
                    replayManager.Play();
                    break;
                case GlobalState.Playing:
                    Debug.Log($"State changing from {State} to {GlobalState.PresentingReplayUI}");
                    State = GlobalState.PresentingReplayUI;
                    replayManager.Pause();
                    break;
                case GlobalState.PlayingGuidanceRecording:
                    Debug.Log($"Cannot change state from {State} - Not implemented");
                    throw new NotImplementedException();
                case GlobalState.PlayingInsertion:
                    Debug.Log($"State changing from {State} to {GlobalState.PausedInsertion}");
                    State = GlobalState.PausedInsertion;
                    replayManager.Pause();
                    break;
                case GlobalState.PausedInsertion:
                    Debug.Log($"State changing from {State} to {GlobalState.PlayingInsertion}");
                    State = GlobalState.PlayingInsertion;
                    replayManager.Play();
                    break;
                default:
                    Debug.LogError($"Invalid state: {State}");
                    throw new ArgumentOutOfRangeException();
            }
        }

        public void UserWantsToToggleGuidanceReplay() {
            switch(State) {
                case GlobalState.Idle:
                    Debug.Log($"State changing from {State} to {GlobalState.PlayingGuidanceRecording}");
                    State = GlobalState.PlayingGuidanceRecording;
                    replayModeManager.SetInteractionsAllowed(false);
                    replayManager.Play();
                    break;
                case GlobalState.PlayingGuidanceRecording:
                    Debug.Log($"State changing from {State} to {GlobalState.Idle}");
                    State = GlobalState.Idle;
                    replayModeManager.SetInteractionsAllowed(true);
                    break;
                default:
                    Debug.LogError($"Invalid state: {State}");
                    throw new ArgumentOutOfRangeException();
            }
        }

        public void JumpToNextAnnotation() {
            if(Instance.IsInsertionLoaded) {
                Instance.UserWantsToStopPlayingInsertion();
                return;
            }
            
            annotaionHelper.JumpToNextAnnotation();
        }
        
        public void JumpToPreviousAnnotation() {
            if(Instance.IsInsertionLoaded) {
                Instance.UserWantsToStopPlayingInsertion();
                return;
            }

            annotaionHelper.JumpToPreviousAnnotation();
        }

        public void UserWantsToPlayInsertion(Commentary insertion) {
            switch(State) {
                case GlobalState.Playing:
                    Debug.Log($"State changing from {State} to {GlobalState.PlayingInsertion}");
                    State = GlobalState.PlayingInsertion;
                    PlayInsertion(insertion, true);
                    break;
                case GlobalState.PresentingReplayUI:
                    Debug.Log($"State changing from {State} to {GlobalState.PausedInsertion}");
                    State = GlobalState.PausedInsertion;
                    PlayInsertion(insertion, false);
                    break;
                default:
                    Debug.LogError($"Invalid state: {State}");
                    throw new ArgumentOutOfRangeException();
            }
        }

        public void UserWantsToStopPlayingInsertion() {
            switch(State) {
                case GlobalState.PlayingInsertion or GlobalState.PausedInsertion:
                    Debug.Log($"Current state {State}, leaving insertion.");
                    replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
                    annotaionHelper.RestoreOriginalMotionData();
                    replayUI.Selection = null;
                    replayUI.updateTimeSlider = true;
                    replayUI.UpdateTimeSlider();
                    if(State is GlobalState.PlayingInsertion) {
                        Debug.Log($"State changing from {State} to {GlobalState.Playing}");
                        State = GlobalState.Playing;
                        replayManager.Play();
                    }
                    else {
                        Debug.Log($"State changing from {State} to {GlobalState.PresentingReplayUI}");
                        State = GlobalState.PresentingReplayUI;
                    }
                    break;
                default:
                    Debug.LogError($"Invalid state: {State}");
                    throw new ArgumentOutOfRangeException();
            }
        }

        private void PlayInsertion(Commentary insertion, bool shouldStartPlaying) {
            replayManager.Pause();
            replayUI.UpdateTimeSlider();
            replayUI.updateTimeSlider = false;
            SelectInsertionInUI(insertion);
            var insertionFilePath = Path.Combine(FileUtils.GetRecordingsPath(), insertion.fileName);
            var insertionData = FileUtils.LoadMotionDataFromFile(insertionFilePath);
            replayManager.SetReplayConfiguration(ReplayConfiguration.InsertionConfiguration());
            replayManager.SetMotionData(insertionData, insertionFilePath);
            if(shouldStartPlaying) 
                replayManager.Play();
        }

        private void SelectInsertionInUI(Commentary insertion) {
            const float epsilon = 0.001f;
            var correspondingAnnotation = insertionUI.insertions.First(annotation => Math.Abs(annotation.Timestamp - insertion.timestamp) < epsilon);
            correspondingAnnotation.Select();
            correspondingAnnotation.transform.SetAsLastSibling();
        }

        internal void FinishedPlaying() {
            switch(State) {
                case GlobalState.Playing:
                    Debug.Log($"State changing from {State} to {GlobalState.PresentingReplayUI}");
                    State = GlobalState.PresentingReplayUI;
                    break;
                case GlobalState.PlayingInsertion:
                    Debug.Log($"State changing from {State} to {GlobalState.PausedInsertion}");
                    State = GlobalState.PausedInsertion;
                    break;
                case GlobalState.PlayingGuidanceRecording:
                    Debug.Log($"State changing from {State} to {GlobalState.Idle}");
                    State = GlobalState.Idle;
                    break;
                default:
                    Debug.LogError($"Invalid state: {State}");
                    throw new ArgumentOutOfRangeException();
            }
        }
        
        private void StartRecording(float relativeStartTimestamp = 0) {
            recordManager.StartRecording(relativeStartTimestamp);
            recordingIndicatorUI.OnStartRecording();
            recordingSoundsEffects.PlayRecordStartSfx();
        }
        
        private void StopRecording() {
            recordManager.StopRecording();
            recordManager.RecordingConfiguration.recordAudio = false;   // Reset configuration after stopping recording.
            replayUI.PopulateReplayClipDropdown();
            recordingIndicatorUI.OnStopRecording();
            recordingSoundsEffects.PlayRecordStopSfx();
        }
    }
}