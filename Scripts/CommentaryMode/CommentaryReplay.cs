using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Events;
using VRRecorder.AudioRecording;
using VRRecorder.Core;
using VRRecorder.GestureRecording;
using VRRecorder.Utils;

namespace VRRecorder.Commentary {
    public class CommentaryReplay : MonoBehaviour {
        [SerializeField] private GestureReplay gestureReplay;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private AudioSource originalAudioSource;
        [SerializeField][Range(0, 1)] private float normalizedStartTime;
        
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
        
        private MotionData motionData;
        private FixedFrameTime fixedFrameTime;
        private string loadedFilePath;
        private const float speed = 1;
        private float clipLengthInSeconds;
        private int currentFrameIndex;

        
        private void Update() {
            if(!IsPlaying || TrajectoriesNullOrEmpty()) return;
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
        
        public void TogglePlayState() {
            if(motionData == null) return;
            var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);
            var clipFinished = currentFrameIndex >= eitherTrajectory.Count;
            if(clipFinished) currentFrameIndex = 0;
            SetPlayState(!IsPlaying);
        }

        public void SetPlayState(bool isPlaying) {
            IsPlaying = isPlaying;
            if(IsPlaying) {
                audioReplay?.Resume();
                originalAudioSource.mute = true;
                var remainingTime = motionData.clipLengthInSeconds - ReplayTimeInSeconds;
                Invoke(nameof(RestoreOriginalAudio), remainingTime);
            }
            else {
                audioReplay?.Pause();
                CancelInvoke(nameof(RestoreOriginalAudio));
            }
            originalAudioSource.mute = isPlaying;
            gestureReplay?.SetPlayState(IsPlaying);
        }
        
        public MotionData GetMotionData() => motionData;
        
        public string GetLoadedFilePath() => loadedFilePath;

        private void PlayNextFrame() {
            var eitherTrajectory = MotionDataUtils.GetEitherValidTrajectory(motionData);
            
            if(currentFrameIndex >= eitherTrajectory.Count) {
                if(IsLooping) {
                    // Jump to start.
                    currentFrameIndex = 0;
                    
                    PlayNextFrame();    // Play one frame to ensure hands are in the correct position.
                }
                else {
                    IsPlaying = false;
                    gestureReplay?.SetPlayState(IsPlaying);
                    return;
                }
            }

            gestureReplay?.PlayKeyframe(motionData, currentFrameIndex);

            if(audioReplay) {
                var audioStartedThisFrame = audioReplay.TryStartPlayingAudio(motionData, eitherTrajectory[currentFrameIndex].timestamp, IsPlaying);
                if(audioStartedThisFrame) {
                    CancelInvoke(nameof(RestoreOriginalAudio));
                    originalAudioSource.mute = true;
                    Invoke(nameof(RestoreOriginalAudio), motionData.clipLengthInSeconds);
                }
            }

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
            
            if(currentFrameIndex == frameIndexBeforeJumping) {
                // nothing to do.
                return;
            }

            ReplayTimeInSeconds = eitherTrajectory[currentFrameIndex].timestamp;
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            
            if(audioReplay) {
                audioReplay.JumpToTime(targetTime, motionData, IsPlaying);
                if(IsPlaying) {
                    CancelInvoke(nameof(RestoreOriginalAudio));
                    originalAudioSource.mute = true;
                    var remainingTime = motionData.clipLengthInSeconds - (targetTime - motionData.audioRecordings[0].timestamp);
                    Invoke(nameof(RestoreOriginalAudio), remainingTime);
                }
            }
            
            PlayNextFrame();
        }
        
        public void TryStartPlayingCommentary(MotionData originalMotionData, float timestamp) {
            var commentaryToPlay = originalMotionData.commentaries.Find(commentary => Math.Abs(commentary.timestamp - timestamp) < 0.0001f);
            if(commentaryToPlay == null) return;
            var filePath = Path.Combine(FileUtils.GetRecordingsPath(), commentaryToPlay.fileName);
            LoadMotionDataFromFile(filePath);
            SetPlayState(true);
        }

        public void Unload() {
            loadedFilePath = string.Empty;
            motionData = null;
            currentFrameIndex = 0;
            clipLengthInSeconds = 0;
            fixedFrameTime = null;
            originalAudioSource.mute = false;
            IsPlaying = false;
            audioReplay?.Pause();
            gestureReplay?.SetPlayState(false);
        }

        private bool TrajectoriesNullOrEmpty() {
            return (motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) ||
                   (motionData.leftHandTrajectory?.Count == 0 && motionData.rightHandTrajectory?.Count == 0);
        }
        
        private void RestoreOriginalAudio() {
            if(originalAudioSource) originalAudioSource.mute = false;
        }
    }
}