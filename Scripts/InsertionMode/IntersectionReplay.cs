using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VRRecorder.AudioRecording;
using VRRecorder.Core;
using VRRecorder.EventRecording;
using VRRecorder.GestureRecording;
using VRRecorder.ObjectRecording;
using VRRecorder.Utils;

namespace VRRecorder.Intersection {
    public class IntersectionReplay : MonoBehaviour {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private GestureReplay gestureReplay;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private AudioSource originalAudioSource;
        [SerializeField] private Transform[] recordTransforms;
        [SerializeField] private float speed = 1;
        [Range(0, 1)] private float normalizedStartTime;

        [HideInInspector] public UnityEvent OnReplayStart;
        [HideInInspector] public UnityEvent OnReplayPaused;
        [HideInInspector] public UnityEvent OnReplayFinished;
        
        public bool IsPlaying { get; protected set; }
        public bool IsLooping { get; protected set; }
        public float NormalizedReplayTime { get; protected set; }
        public float ReplayTimeInSeconds { get; protected set; } 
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
            audioReplay = FindObjectOfType<AudioReplay>();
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
            objectReplay.SetRecordedTransforms(recordTransforms);
            fixedFrameTime = new FixedFrameTime(motionData.framesPerSecond);
            fixedFrameTime.SetCallback(PlayNextFrame);
            fixedFrameTime.speed = speed;
        }
        
        public void TogglePlayState() {
            if(!replayManager.IntersectionIsActive) return;
            var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);
            var clipFinished = currentFrameIndex >= eitherTrajectory.Count;
            if(clipFinished) JumpToTime(0);
            IsPlaying = !IsPlaying;
            if(IsPlaying) {
                OnReplayStart.Invoke();
                audioReplay?.Resume();
            }
            else {
                OnReplayPaused.Invoke();
                audioReplay?.Pause();
            }
            originalAudioSource.mute = IsPlaying;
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
                    return;
                }
            }

            gestureReplay?.PlayKeyframe(motionData, currentFrameIndex);
            objectReplay?.PlayKeyframe(motionData, currentFrameIndex);
            eventReplay?.PlayKeyframe(motionData, currentFrameIndex);
            audioReplay?.TryStartPlayingAudio(motionData, eitherTrajectory[currentFrameIndex].timestamp);

            ReplayTimeInSeconds = eitherTrajectory[currentFrameIndex].timestamp;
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
            
            SetIntersectionAsActiveTrack();
            
            if(currentFrameIndex == frameIndexBeforeJumping) {
                // nothing to do.
                return;
            }

            gestureReplay.PlayKeyframe(motionData, currentFrameIndex);
            objectReplay.PlayKeyframe(motionData, currentFrameIndex);
            eventReplay.JumpToFrameIndex(motionData, currentFrameIndex, frameIndexBeforeJumping);
            
            if(audioReplay) {
                audioReplay.JumpToTime(targetTime, motionData, IsPlaying);
                CancelInvoke(nameof(RestoreOriginalAudio));
                originalAudioSource.mute = true;
                var remainingTime = motionData.clipLengthInSeconds - (targetTime - motionData.audioRecordings[0].timestamp);
                Invoke(nameof(RestoreOriginalAudio), remainingTime);
            }
            
            PlayNextFrame();
        }

        private void SetIntersectionAsActiveTrack() {
            if(replayManager.IntersectionIsActive) return;
            Debug.Log("set intersection active");
            IsPlaying = replayManager.IsPlaying;
            if(replayManager.IsPlaying) replayManager.TogglePlayState();
            replayManager.IntersectionIsActive = true;
        }

        private void RestoreOriginalAudio() {
            if(originalAudioSource) originalAudioSource.mute = false;
        }
    }
}