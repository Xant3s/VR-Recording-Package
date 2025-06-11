using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Events;
using VRRecorder.AudioRecording;
using VRRecorder.Core;
using VRRecorder.EventRecording;
using VRRecorder.GestureRecording;
using VRRecorder.ObjectRecording;
using VRRecorder.Utils;

namespace VRRecorder.Insertion {
    public class InsertionReplay : MonoBehaviour {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private GestureReplay gestureReplay;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private float speed = 1;
        [Range(0, 1)] private float normalizedStartTime;

        [HideInInspector] public UnityEvent OnReplayStart;
        [HideInInspector] public UnityEvent OnReplayPaused;
        [HideInInspector] public UnityEvent OnReplayFinished;
        [HideInInspector] public UnityEvent OnJumpToTime;
        
        public bool IsPlaying { get; private set; }
        public bool IsLooping { get; private set; }
        public float NormalizedReplayTime { get; private set; }
        public float ReplayTimeInSeconds { get; private set; } 
        public float NormalizedStartTime {
            get => normalizedStartTime;
            set {
                normalizedStartTime = value;
                ReplayTimeInSeconds = normalizedStartTime * clipLengthInSeconds;
            }
        }
        
        private readonly ObjectReplay objectReplay = new();
        private EventReplay eventReplay;
        private MotionData motionData;
        private FixedFrameTime fixedFrameTime;
        private string loadedFilePath;
        private float clipLengthInSeconds;
        private int currentFrameIndex;


        private void Awake() {
            eventReplay = FindObjectOfType<EventReplay>();
        }
        
        private void Update() {
            if(!IsPlaying) return;
            fixedFrameTime.Update();
        }

        public void LoadMotionDataFromFile(string filePath) {
            loadedFilePath = filePath;
            var clip = File.ReadAllText(filePath);
            SetMotionData(JsonUtility.FromJson<MotionData>(clip));
        }

        public void SetMotionData(MotionData motionData) {
            this.motionData = motionData;
            clipLengthInSeconds = motionData.clipLengthInSeconds;
            var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);
            currentFrameIndex = Mathf.FloorToInt(eitherTrajectory.Count * NormalizedStartTime);
            fixedFrameTime = new FixedFrameTime(motionData.framesPerSecond);
            fixedFrameTime.SetCallback(PlayNextFrame);
            fixedFrameTime.speed = speed;
        }

        public void SetRecordedTransforms(Transform[] recordTransforms) {
            objectReplay.SetRecordedTransforms(recordTransforms);
        }
        
        public void TogglePlayState() {
            if(!replayManager.InsertionIsActive) return;
            IsPlaying = !IsPlaying;
            var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);
            var clipFinished = currentFrameIndex >= eitherTrajectory.Count;
            if(clipFinished) JumpToTime(0);
            if(IsPlaying) {
                OnReplayStart.Invoke();
                audioReplay?.Resume();
            }
            else {
                OnReplayPaused.Invoke();
                audioReplay?.Pause();
            }
            gestureReplay?.SetPlayState(IsPlaying);
        }
        
        public MotionData GetMotionData() => motionData;
        
        public string GetLoadedFilePath() => loadedFilePath;
        
        public void ToggleIsLooping() => IsLooping = !IsLooping;
        
        public static List<string> GetReplayClipNames() {
            var recordingsPath = FileUtils.GetRecordingsPath();
            var replayClipNames = new List<string>();
            foreach(var file in Directory.GetFiles(recordingsPath)) {
                if(Path.GetExtension(file) != ".json") continue;
                replayClipNames.Add(Path.GetFileNameWithoutExtension(file));
            }
            return replayClipNames;
        }

        private void PlayNextFrame() {
            var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);
            
            if(currentFrameIndex >= eitherTrajectory.Count) {
                if(IsLooping) {
                    JumpToTime(0);
                }
                else {
                    IsPlaying = false;
                    OnReplayFinished?.Invoke();
                    gestureReplay?.SetPlayState(IsPlaying);
                    return;
                }
            }

            var currentTimestamp = eitherTrajectory[currentFrameIndex].timestamp;
            gestureReplay?.PlayKeyframe(motionData, currentFrameIndex);
            objectReplay?.PlayKeyframe(motionData, currentFrameIndex);
            eventReplay?.PlayKeyframeAtTimestamp(motionData, currentTimestamp);
            audioReplay?.TryStartPlayingAudio(motionData, currentTimestamp, IsPlaying);

            ReplayTimeInSeconds = currentTimestamp;
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            currentFrameIndex++;
        }

        public void JumpToTime(float normalizedTargetTime) {
            var frameIndexBeforeJumping = currentFrameIndex;
            
            // Get target frame index:
            // A faster method would be to estimate which keyframe is closest to the target time,
            // then search in both directions (time-wise) and abort as soon as the time delta is increasing again.
            var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);
            var targetTime = normalizedTargetTime * clipLengthInSeconds;
            var minDelta = float.MaxValue;
            for(var i = 0; i < eitherTrajectory.Count; i++) {
                var delta = Mathf.Abs(eitherTrajectory[i].timestamp - targetTime);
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
            
            ReplayTimeInSeconds = eitherTrajectory[currentFrameIndex].timestamp;
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;

            gestureReplay.PlayKeyframe(motionData, currentFrameIndex);
            objectReplay.PlayKeyframe(motionData, currentFrameIndex);
            eventReplay.JumpToFrameIndex(motionData, currentFrameIndex, frameIndexBeforeJumping);
            if(audioReplay) audioReplay.JumpToTime(targetTime, motionData, IsPlaying);
            
            PlayNextFrame();
            OnJumpToTime.Invoke();
        }

        public void Mute() {
            audioReplay.Mute();
        }
        
        public void Unmute() {
            audioReplay.Unmute();
        }
    }
}