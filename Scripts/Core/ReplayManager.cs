using System.Collections.Generic;
using CommentaryMode;
using Core;
using VRRecorder.EventRecording;
using UnityEngine;
using UnityEngine.Events;
using VRRecorder.AudioRecording;
using VRRecorder.GestureRecording;
using VRRecorder.Insertion;
using VRRecorder.ObjectRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private SavegameManagerAdapter savegameManager;
        [SerializeField] private GestureReplay gestureReplay;
        [SerializeField] private GestureReplay insertionGestureReplay;
        [SerializeField] private ObjectReplay objectReplay;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private CommentaryReplay commentaryReplay;
        [SerializeField] private RecordingIndicatorUI recordingIndicatorUI;
        [SerializeField][Range(0, 1)] private float normalizedStartTime;

        [HideInInspector] public UnityEvent OnReplayStart;
        [HideInInspector] public UnityEvent OnReplayPaused;
        [HideInInspector] public UnityEvent OnReplayFinished;
        [HideInInspector] public UnityEvent OnJumpToTime;

        public ReplayConfiguration ReplayConfiguration { get; private set; } = ReplayConfiguration.DefaultConfiguration();

        public PlaybackState State { get; private set; } = PlaybackState.Idle;
        public bool IsLooping { get; protected set; }

        public bool InsertionIsActive { get; private set; }

        public float NormalizedReplayTime { get; private set; }
        public float ReplayTimeInSeconds { get; private set; } 
        public float NormalizedStartTime {
            get => normalizedStartTime;
            set {
                normalizedStartTime = value;
                ReplayTimeInSeconds = normalizedStartTime * clipLengthInSeconds;
            }
        }

        private static ReplayManager instance;
        private readonly List<Player> activePlayers = new();
        private EventReplay eventReplay;
        private InsertionReplay insertionReplay;
        private ReplayUI replayUI;
        private MotionData motionData;
        private MotionData originalMotionData;
        private FixedFrameTime fixedFrameTime;
        private string loadedFilePath;
        private string originalLoadedFilePath;
        private float originalNormalizedReplay;  // before playing insertion // TODO: improve
        private float clipLengthInSeconds;
        private int currentFrameIndex;


        private void Awake() {
            eventReplay = FindObjectOfType<EventReplay>();
            insertionReplay = FindObjectOfType<InsertionReplay>();
            replayUI = FindObjectOfType<ReplayUI>();
            var timeSlider = FindObjectOfType<ReplayUI>()?.timeSlider;
            timeSlider?.onValueChanged.AddListener(JumpToTime);
            timeSlider?.GetComponent<PointerUpHandler>()?.onPointerUp.AddListener(SetOriginalAsActiveTrack);

            UpdateActivePlayers();
        }
        
        private void Update() {
            if(!IsPlaying) return;
            fixedFrameTime.Update();
        }

        private void OnDestroy() {
            FileUtils.ClearAuxiliaryFiles();
        }

        private void OnApplicationPause(bool pauseStatus) {
            #if !UNITY_EDITOR
            if(pauseStatus) FileUtils.ClearAuxiliaryFiles();
            else if(loadedFilePath != null) FileUtils.ExtractRecFile(loadedFilePath);
            #endif
        }
        
        public void SetReplayConfiguration(ReplayConfiguration newConfig) {
            ReplayConfiguration = newConfig;
            UpdateActivePlayers();
        }
        
        private void UpdateActivePlayers() {
            activePlayers.Clear();
            if(ReplayConfiguration.replayAudio) activePlayers.Add(audioReplay);
            if(ReplayConfiguration.replayObjects) activePlayers.Add(objectReplay);
            if(ReplayConfiguration.replayEvents) activePlayers.Add(eventReplay);
            if(ReplayConfiguration.replayGestures) activePlayers.Add(gestureReplay);
            if(ReplayConfiguration.replayCommentary) activePlayers.Add(commentaryReplay);
            if(ReplayConfiguration.replayInsertionGestures) activePlayers.Add(insertionGestureReplay);
        }

        public void SetMotionData(MotionData data, string filePath) {
            motionData = data;
            loadedFilePath = filePath;
            clipLengthInSeconds = data?.clipLengthInSeconds ?? 0;
            currentFrameIndex = 0;
            ReplayTimeInSeconds = 0;
            NormalizedReplayTime = 0;
            fixedFrameTime = new FixedFrameTime(data.framesPerSecond);
            fixedFrameTime.SetCallback(PlayNextFrame);

            foreach(var player in activePlayers) {
                player.Init(data);
            }
        }
        
        public bool IsPlaying => State == PlaybackState.Playing;

        public void Play() {
            // TODO: should become unnecessary as this should only ever be called from the state machine.
            if(GlobalStateMachine.Instance.State is not GlobalState.Playing
                                                and not GlobalState.PlayingGuidanceRecording
                                                and not GlobalState.PlayingInsertion
                                                and not GlobalState.PausedInsertion) {
                GlobalStateMachine.Instance.UserWantsToToggleReplay();
            }
            
            var clipFinished = currentFrameIndex >= motionData.totalFrameCount;
            if(clipFinished) JumpToTime(0);
            
            var targetNormalizedReplayTime = NormalizedReplayTime;
            
            savegameManager.LoadSave(motionData.savegameId, () => {
                currentFrameIndex = 0;
                NormalizedReplayTime = 0;
                ReplayTimeInSeconds = 0;
                JumpToTime(targetNormalizedReplayTime);
                OnReplayStart.Invoke();

                foreach(var player in activePlayers) {
                    player.StartReplay(motionData);
                }
                
                State = PlaybackState.Playing;
            });
        }

        public void Pause() {
            // TODO: should become unnecessary as this should only ever be called from the state machine.
            if(GlobalStateMachine.Instance.State is not GlobalState.PlayingGuidanceRecording
                                                and not GlobalState.PresentingReplayUI
                                                and not GlobalState.PausedInsertion
                                                and not GlobalState.PlayingInsertion) {
                GlobalStateMachine.Instance.UserWantsToToggleReplay();
            }
            State = PlaybackState.Paused;
            OnReplayPaused.Invoke();
            
            foreach(var player in activePlayers) {
                player.Pause();
            }
        }
        
        public MotionData GetMotionData() => motionData;
        
        public string GetLoadedFilePath() => loadedFilePath;

        internal void RestoreOriginalMotionData() {
            SetMotionData(originalMotionData, originalLoadedFilePath);
            JumpToTime(originalNormalizedReplay);
        }
        
        public void ToggleIsLooping() => IsLooping = !IsLooping;

        private void PlayNextFrame() {
            if(currentFrameIndex >= motionData.totalFrameCount) {
                if(IsLooping) {
                    JumpToTime(0);
                }
                else {
                    State = PlaybackState.Idle;
                    OnReplayFinished?.Invoke();
                    
                    foreach(var player in activePlayers) {
                        player.StopReplay();
                    }
                    
                    GlobalStateMachine.Instance.FinishedPlaying();
                    return;
                }
            }
            
            foreach(var player in activePlayers) {
                player.PlayNextKeyframe(motionData, currentFrameIndex);
            }

            ReplayTimeInSeconds = MotionDataUtils.GetTimestampForIndex(motionData, currentFrameIndex);
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            currentFrameIndex++;
        }

        public void JumpToTime(float normalizedTargetTime) {
            var frameIndexBeforeJumping = currentFrameIndex;
            var allTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);

            // Get target frame index:
            // A faster method would be to estimate which keyframe is closest to the target time,
            // then search in both directions (time-wise) and abort as soon as the time delta is increasing again.
            var targetTime = normalizedTargetTime * clipLengthInSeconds;
            var minDelta = float.MaxValue;
            for(var i = 0; i < motionData.totalFrameCount; i++) {
                var delta = Mathf.Abs(allTimestamps[i] - targetTime);
                if(delta < minDelta) {
                    minDelta = delta;
                    currentFrameIndex = i;
                }
                else {
                    break; // currentFrameIndex is now set to the closest keyframe.
                }
            }
            
            if(currentFrameIndex == frameIndexBeforeJumping) {
                // nothing to do.
                return;
            }
            
            ReplayTimeInSeconds = allTimestamps[currentFrameIndex];
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            
            if(audioReplay) audioReplay.JumpToTime(targetTime, motionData, IsPlaying);  // TODO: unify
            
            foreach(var player in activePlayers) {
                player.JumpToKeyframeAtIndex(motionData, currentFrameIndex, frameIndexBeforeJumping);
            }
            
            OnJumpToTime?.Invoke();

            var jumpedToLastTimestampInClip = currentFrameIndex >= motionData.totalFrameCount - 1;
            if(jumpedToLastTimestampInClip && !IsLooping) {
                State = PlaybackState.Idle;
                OnReplayFinished?.Invoke();
                
                foreach(var player in activePlayers) {
                    player.StopReplay();
                }
            }
            
            currentFrameIndex++;
        }

        public void SetOriginalAsActiveTrack() {
            if(!InsertionIsActive) return;
            var shouldStartPlaying = IsPlaying != insertionReplay.IsPlaying;
            if(insertionReplay.IsPlaying) insertionReplay.TogglePlayState();
            InsertionIsActive = false;
            if(shouldStartPlaying) Play();
            replayUI.Selection = null;
            audioReplay.Unmute();
            insertionReplay.Mute();
        }
        
        public void SetInsertionAsActiveTrack(float timestamp) {
            if(InsertionIsActive) return;
            var shouldStartPlaying = insertionReplay.IsPlaying != IsPlaying;
            if(IsPlaying) Pause();
            var normalizedTargetTime = timestamp / clipLengthInSeconds;
            JumpToTime(normalizedTargetTime);
            InsertionIsActive = true;
            if(shouldStartPlaying) insertionReplay.TogglePlayState();
            audioReplay.Mute();
            insertionReplay.Unmute();
        }

        public void JumpToNextAnnotation() {
            if(motionData == null) return;
            
            // if(InsertionIsActive) {
            //     SetOriginalAsActiveTrack();
            //     return;
            // }
            
            if(GlobalStateMachine.Instance.State is GlobalState.PlayingInsertion or GlobalState.PausedInsertion) {
                GlobalStateMachine.Instance.UserWantsToStopPlayingInsertion();
                return;
            }
            
            var currentTimestamp = GetCurrentTimestamp();
            
            if(MotionDataUtils.TryFindAnnotationTimestamp(motionData, currentTimestamp, true, out var targetTime)) {
                JumpToAnnotation(targetTime);
            }
        }

        public void JumpToPreviousAnnotation() {
            if(motionData == null) return;
            
            // if(InsertionIsActive) SetOriginalAsActiveTrack();   // TODO: should return?
            if(GlobalStateMachine.Instance.State is GlobalState.PlayingInsertion or GlobalState.PausedInsertion) {
                GlobalStateMachine.Instance.UserWantsToStopPlayingInsertion();
                return;
            }
            
            var currentTimestamp = GetCurrentTimestamp();
            
            if(MotionDataUtils.TryFindAnnotationTimestamp(motionData, currentTimestamp, false, out var targetTime)) {
                JumpToAnnotation(targetTime);
            }
        }
        private float GetCurrentTimestamp() {
            var allTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);
            
            // Frame index points to the next frame to replay, so we subtract 1
            var clampedFrameIndex = Mathf.Clamp(currentFrameIndex - 1, 0, motionData.totalFrameCount - 1);
            return allTimestamps[clampedFrameIndex];
        }
        
        internal void JumpToAnnotation(float targetTimestamp) {
            var normalizedTargetTime = targetTimestamp / clipLengthInSeconds;
            JumpToTime(normalizedTargetTime);
            TryToPlayInsertion(targetTimestamp);
        }

        private bool TryToPlayInsertion(float timestamp) {
            if(insertionReplay == null) return false;
            const float epsilon = 0.0001f;

            var insertion = MotionDataUtils.TryGetInsertionThatStartsAtTimestamp(motionData, timestamp);
            // if(insertion == null && GlobalStateMachine.Instance.State == GlobalState.PlayingInsertion) {
            //     GlobalStateMachine.Instance.UserWantsToStopPlayingInsertion();
            //     return false;
            // }
            if(insertion == null) 
                return false;

            originalLoadedFilePath = loadedFilePath;
            originalMotionData = motionData;
            originalNormalizedReplay = NormalizedReplayTime;
            GlobalStateMachine.Instance.UserWantsToPlayInsertion(insertion);
            // insertionReplay.LoadMotionDataFromFile(insertionFilePath);
            // insertionReplay.JumpToTime(0);
            // SetInsertionAsActiveTrack(timestamp);
            return true;
        }
    }
}