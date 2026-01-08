using System;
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

        public GlobalState State {
            get => state;
            private set {
                Debug.Log($"State changing from {state} to {value}");
                state = value;
            }
        }

        [HideInInspector] public UnityEvent OnStartRecording = new();
        [HideInInspector] public UnityEvent OnStopRecording = new();
        [HideInInspector] public UnityEvent OnEnableReplayMode = new();
        [HideInInspector] public UnityEvent OnDisableReplayMode = new();

        
        private static GlobalStateMachine instance;
        private AnnotationHelper annotationHelper;
        private GlobalState state = GlobalState.Idle;


        private void Awake() {
            if(Instance && Instance != this) {
                Destroy(this);
            }
        }

        private void Start() {
            annotationHelper = new AnnotationHelper(replayManager);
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

        public void UserWantsToToggleRecording() {
            switch(State) {
                case GlobalState.Idle: {
                    State = GlobalState.Recording;
                    OnStartRecording?.Invoke();
                    StartRecording();
                    break;
                }
                case GlobalState.Recording: {
                    OnStopRecording?.Invoke();
                    StopRecording();
                    State = GlobalState.Idle;
                    break;
                }
                case GlobalState.RecordingInsertion: {
                    StopRecording();
                    replayModeManager.StopRecordInsertion();
                    State = GlobalState.PresentingReplayUI;
                    break;
                }
                case GlobalState.RecordingCommentary: {
                    StopRecording();
                    replayModeManager.StopRecordCommentary();
                    State = GlobalState.PresentingReplayUI;
                    replayManager.Pause();
                    break;
                }
                case GlobalState.PresentingReplayUI: {
                    State = GlobalState.RecordingInsertion;
                    recordManager.SetRecordingConfiguration(RecordingConfiguration.InsertionConfiguration);
                    StartRecording(replayManager.ReplayTimeInSeconds);
                    replayModeManager.StartRecordInsertion();
                    break;
                }
                case GlobalState.Playing: {
                    State = GlobalState.RecordingCommentary;
                    recordManager.SetRecordingConfiguration(RecordingConfiguration.CommentaryConfiguration);
                    StartRecording(replayManager.ReplayTimeInSeconds);
                    replayModeManager.StartRecordCommentary();
                    break;
                }
                case GlobalState.PlayingGuidanceClip or GlobalState.PresentingReplayUIWithoutClip: {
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
                    State = GlobalState.Recording;
                    StartRecordingWithAudio();
                    OnStartRecording?.Invoke();
                    break;
                case GlobalState.Recording:
                    Debug.Log($"State {State} (unchanged): toggle audio recording");
                    recordManager.ToggleAudioRecording();
                    break;
                case GlobalState.PlayingGuidanceClip:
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
                    SetReplayUIStateBasedOnMotionData();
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
                    replayManager.Play();
                    break;
                case GlobalState.Playing:
                    State = GlobalState.PresentingReplayUI;
                    replayManager.Pause();
                    break;
                case GlobalState.PlayingGuidanceClip:
                    State = GlobalState.PausedGuidanceClip;
                    replayManager.Pause();
                    break;
                case GlobalState.PausedGuidanceClip:
                    State = GlobalState.PlayingGuidanceClip;
                    replayManager.Play();
                    break;
                case GlobalState.PlayingInsertion:
                    State = GlobalState.PausedInsertion;
                    replayManager.Pause();
                    break;
                case GlobalState.PausedInsertion:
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
                    State = GlobalState.PlayingGuidanceClip;
                    replayModeManager.SetInteractionsAllowed(false);
                    replayManager.Play();
                    break;
                case GlobalState.PlayingGuidanceClip:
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
            
            annotationHelper.JumpToNextAnnotation();
        }
        
        public void JumpToPreviousAnnotation() {
            if(Instance.IsInsertionLoaded) {
                Instance.UserWantsToStopPlayingInsertion();
                return;
            }

            annotationHelper.JumpToPreviousAnnotation();
        }

        public void UserWantsToPlayInsertion(Commentary insertion) {
            switch(State) {
                case GlobalState.Playing:
                    State = GlobalState.PlayingInsertion;
                    PlayInsertion(insertion, true);
                    break;
                case GlobalState.PresentingReplayUI:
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
                    StopPlayingInsertion();
                    if(State is GlobalState.PlayingInsertion) {
                        State = GlobalState.Playing;
                        replayManager.Play();
                    }
                    else {
                        State = GlobalState.PresentingReplayUI;
                    }
                    break;
                default:
                    Debug.LogError($"Invalid state: {State}");
                    throw new ArgumentOutOfRangeException();
            }
        }

        public void UserChangedLoadedClip() {
            switch(State) {
                case GlobalState.PresentingReplayUIWithoutClip or GlobalState.PresentingReplayUI:
                    SetReplayUIStateBasedOnMotionData();
                    break;
                case GlobalState.PlayingInsertion or GlobalState.PausedInsertion:
                    StopPlayingInsertion();
                    replayManager.SetMotionData(null, null);
                    SetReplayUIStateBasedOnMotionData();
                    break;
                default:
                    Debug.LogError($"Invalid state: {State}");
                    throw new ArgumentOutOfRangeException();
            }
        }

        public void ReloadAfterAnnotationChange() {
            var loadedFilePath = replayManager.GetLoadedFilePath();
            var data = FileUtils.LoadMotionDataFromFile(loadedFilePath);
            replayManager.SetMotionData(data, loadedFilePath);
            replayUI.PopulateTimeline(data);
        }
        
        private void EnableReplayMode() {
            recordingIndicatorUI.OnEnableReplayMode();
            OnEnableReplayMode?.Invoke();
            replayModeManager.SetReplayModeEnabled(true);
        }
        
        private void SetReplayUIStateBasedOnMotionData() {
            if(replayManager.GetMotionData() != null)
                State = GlobalState.PresentingReplayUI;
            else
                State = GlobalState.PresentingReplayUIWithoutClip;
        }
        
        private void DisableReplayMode() {
            recordingIndicatorUI.OnDisableReplayMode();
            OnDisableReplayMode?.Invoke();
            replayModeManager.SetReplayModeEnabled(false);
        }

        private void PlayInsertion(Commentary insertion, bool shouldStartPlaying) {
            replayManager.Pause();
            replayUI.UpdateTimeSlider();
            replayUI.updateTimeSlider = false;
            SelectInsertionInUI(insertion);
            annotationHelper.PlayInsertion(insertion, shouldStartPlaying);
        }
        
        private void StopPlayingInsertion() {
            replayManager.SetReplayConfiguration(ReplayConfiguration.DefaultConfiguration());
            annotationHelper.RestoreOriginalMotionData();
            replayUI.updateTimeSlider = true;
            replayUI.UpdateTimeSlider();
            replayUI.Selection = null;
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
                    State = GlobalState.PresentingReplayUI;
                    break;
                case GlobalState.PlayingInsertion:
                    State = GlobalState.PausedInsertion;
                    break;
                case GlobalState.PlayingGuidanceClip:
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
        
        private void StartRecordingWithAudio() {
            var config = recordManager.RecordingConfiguration;
            config.recordAudio = true;
            recordManager.SetRecordingConfiguration(config);
            recordManager.StartRecording();
        }
        
        private void StopRecording() {
            recordManager.StopRecording();
            recordManager.SetRecordingConfiguration(RecordingConfiguration.DefaultConfiguration);
            replayUI.PopulateReplayClipDropdown();
            recordingIndicatorUI.OnStopRecording();
            recordingSoundsEffects.PlayRecordStopSfx();
        }
    }
}