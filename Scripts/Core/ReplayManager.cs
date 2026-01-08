using System.Collections;
using System.Collections.Generic;
using CommentaryMode;
using Core;
using VRRecorder.EventRecording;
using UnityEngine;
using UnityEngine.Events;
using VRRecorder.AudioRecording;
using VRRecorder.GestureRecording;
using VRRecorder.ObjectRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class ReplayManager : MonoBehaviour {
        [SerializeField] private SavegameManagerAdapter savegameManager;
        [SerializeField] private GestureReplay gestureReplay;
        [SerializeField] private GestureReplay insertionGestureReplay;
        [SerializeField] private ObjectReplay objectReplay;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private EventReplay eventReplay;
        [SerializeField] private CommentaryReplay commentaryReplay;
        [SerializeField] private RecordingIndicatorUI recordingIndicatorUI;

        [HideInInspector] public UnityEvent OnReplayStart;
        [HideInInspector] public UnityEvent OnReplayPaused;
        [HideInInspector] public UnityEvent OnReplayFinished;
        [HideInInspector] public UnityEvent OnJumpToTime;

        public ReplayConfiguration ReplayConfiguration { get; private set; } = ReplayConfiguration.DefaultConfiguration();

        public bool IsLooping { get; protected set; }

        public float NormalizedReplayTime { get; private set; }
        public float ReplayTimeInSeconds { get; private set; }

        public float ClipLengthInSeconds { get; private set; }
        
        private readonly List<Player> activePlayers = new();
        private MotionData motionData;
        private FixedFrameTime fixedFrameTime;
        private string loadedFilePath;
        private float normalizedStartTime;
        private int currentFrameIndex;


        private void Start() {
            UpdateActivePlayers();
        }
        
        private void Update() {
            if(GlobalStateMachine.Instance.IsPlaying) 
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

        public void SetMotionData(MotionData data, string filePath) {
            motionData = data;
            loadedFilePath = filePath;
            ClipLengthInSeconds = data?.clipLengthInSeconds ?? 0;
            ResetReplayTime();

            if(data == null) {
                fixedFrameTime = null;
                return;
            }
            
            fixedFrameTime = new FixedFrameTime(data.framesPerSecond);
            fixedFrameTime.SetCallback(PlayNextFrame);

            foreach(var player in activePlayers) {
                player.Init(data);
            }
        }


        public void Play() {
            var clipFinished = currentFrameIndex >= motionData.totalFrameCount;
            if(clipFinished) JumpToTime(0);
            
            var targetNormalizedReplayTime = NormalizedReplayTime;
            
            savegameManager.LoadSave(motionData.savegameId, () => {
                ResetReplayTime();
                JumpToTime(targetNormalizedReplayTime);
                OnReplayStart.Invoke();

                foreach(var player in activePlayers) {
                    player.StartReplay(motionData);
                }
            });
        }

        public void Pause() {
            OnReplayPaused.Invoke();
            
            foreach(var player in activePlayers) {
                player.Pause();
            }
        }
        
        public MotionData GetMotionData() => motionData;
        
        public string GetLoadedFilePath() => loadedFilePath;
        
        public void ToggleIsLooping() => IsLooping = !IsLooping;

        private void PlayNextFrame() {
            if(currentFrameIndex >= motionData.totalFrameCount) {
                if(IsLooping) {
                    JumpToTime(0);
                }
                else {
                    OnReplayFinished?.Invoke();
                    
                    foreach(var player in activePlayers) {
                        player.StopReplay();
                    }
                    
                    GlobalStateMachine.Instance.FinishedPlaying();
                    return;
                }
            }
            
            var tempCopyOfActivePlayers = new List<Player>(activePlayers);
            foreach(var player in tempCopyOfActivePlayers) {
                // Players may change the replay manager's configuration in this step.
                player.EvaluateNextKeyframe(motionData, currentFrameIndex);
            }
            
            foreach(var player in activePlayers) {
                player.PlayNextKeyframe(motionData, currentFrameIndex);
            }

            ReplayTimeInSeconds = MotionDataUtils.GetTimestampForIndex(motionData, currentFrameIndex);
            NormalizedReplayTime = ReplayTimeInSeconds / ClipLengthInSeconds;
            currentFrameIndex++;
        }

        public void JumpToTime(float normalizedTargetTime) {
            var frameIndexBeforeJumping = currentFrameIndex;
            var allTimestamps = MotionDataUtils.GetAllGestureTimestamps(motionData);

            // Get target frame index:
            // A faster method would be to estimate which keyframe is closest to the target time,
            // then search in both directions (time-wise) and abort as soon as the time delta is increasing again.
            var targetTime = normalizedTargetTime * ClipLengthInSeconds;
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
            NormalizedReplayTime = ReplayTimeInSeconds / ClipLengthInSeconds;
            
            var tempCopyOfActivePlayers = new List<Player>(activePlayers);
            foreach(var player in tempCopyOfActivePlayers) {
                // Players may change the replay manager's configuration in this step.
                player.EvaluateKeyframeAtIndex(motionData, currentFrameIndex);
            }
            
            foreach(var player in activePlayers) {
                player.JumpToKeyframeAtIndex(motionData, currentFrameIndex, frameIndexBeforeJumping);
            }
            
            // TODO: unify
            if(ReplayConfiguration.replayAudio) {
                audioReplay.JumpToTime(targetTime, motionData, GlobalStateMachine.Instance.IsPlaying);
            }
            
            OnJumpToTime?.Invoke();

            var jumpedToLastTimestampInClip = currentFrameIndex >= motionData.totalFrameCount - 1;
            if(jumpedToLastTimestampInClip && !IsLooping) {
                OnReplayFinished?.Invoke();
                
                foreach(var player in activePlayers) {
                    player.StopReplay();
                }
            }
            
            currentFrameIndex++;
        }
        
        public float GetCurrentTimestamp() {
            // Frame index points to the next frame to replay, so we subtract 1
            var clampedFrameIndex = Mathf.Clamp(currentFrameIndex - 1, 0, motionData.totalFrameCount - 1);
            return MotionDataUtils.GetTimestampForIndex(motionData, clampedFrameIndex);            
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
        
        private void ResetReplayTime() {
            currentFrameIndex = 0;
            ReplayTimeInSeconds = 0;
            NormalizedReplayTime = 0;
        }
    }
}