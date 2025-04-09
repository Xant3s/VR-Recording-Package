using System;
using System.IO;
using UnityEngine;
using VRRecorder.AudioRecording;
using VRRecorder.SimpleRecording;
using VRRecorder.Utils;

namespace VRRecorder {
    public class CommentaryReplay : ReplayManager {
        [SerializeField] private Transform leftHandCommentaryTarget;
        [SerializeField] private Transform rightHandCommentaryTarget;
        [SerializeField] private AudioReplay audioReplay;
        [SerializeField] private AudioSource originalAudioSource;
        private MotionData motionData;
        private FixedFrameTime fixedFrameTime;
        private Animator leftHandCommentaryAnimator;
        private Animator rightHandCommentaryAnimator;
        private string loadedFilePath;
        private static readonly int gripParam = Animator.StringToHash("Grip");
        private static readonly int triggerParam = Animator.StringToHash("Trigger");
        private int currentFrameIndex;


        private void Start() {
            leftHandCommentaryTarget.gameObject.SetActive(false);
            rightHandCommentaryTarget.gameObject.SetActive(false);
            leftHandCommentaryAnimator = leftHandCommentaryTarget?.GetComponentInChildren<Animator>();
            rightHandCommentaryAnimator = rightHandCommentaryTarget?.GetComponentInChildren<Animator>();
        }
        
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
            var eitherTrajectory = GetEitherValidTrajectory();
            currentFrameIndex = Mathf.FloorToInt(eitherTrajectory.keyframes.Count * NormalizedStartTime);
            fixedFrameTime = new FixedFrameTime(motionData.framesPerSecond);
            fixedFrameTime.SetCallback(PlayNextFrame);
            fixedFrameTime.speed = speed;
        }
        
        public override void TogglePlayState() {
            Debug.Log("commentary toggle play state " + !IsPlaying);
            if(motionData == null) return;
            var eitherTrajectory = GetEitherValidTrajectory();
            var clipFinished = currentFrameIndex >= eitherTrajectory.keyframes.Count;
            if(clipFinished) currentFrameIndex = 0;
            base.TogglePlayState();
            leftHandCommentaryTarget.gameObject.SetActive(IsPlaying);
            rightHandCommentaryTarget.gameObject.SetActive(IsPlaying);
            if(audioReplay != null) {
                if(IsPlaying) {
                    audioReplay.Resume();
                }
                else {
                    audioReplay.Pause();
                }
            }
        }

        public override void SetPlayState(bool isPlaying) {
            Debug.Log("commentary set play state " + isPlaying);
            base.SetPlayState(isPlaying);
            leftHandCommentaryTarget.gameObject.SetActive(isPlaying);
            rightHandCommentaryTarget.gameObject.SetActive(isPlaying);
            originalAudioSource.mute = isPlaying;
            if(audioReplay != null) {
                if(IsPlaying) {
                    audioReplay.Resume();
                }
                else {
                    audioReplay.Pause();
                }
            }
        }
        
        public MotionData GetMotionData() => motionData;
        
        public string GetLoadedFilePath() => loadedFilePath;

        private void PlayNextFrame() {
            var eitherTrajectory = GetEitherValidTrajectory();
            
            if(currentFrameIndex >= eitherTrajectory.keyframes.Count) {
                if(IsLooping) {
                    // Jump to start.
                    currentFrameIndex = 0;
                    
                    PlayNextFrame();    // Play one frame to ensure hands are in the correct position.
                }
                else {
                    IsPlaying = false;
                    leftHandCommentaryTarget.gameObject.SetActive(false);
                    rightHandCommentaryTarget.gameObject.SetActive(false);
                    OnReplayFinished?.Invoke();
                    return;
                }
            }

            if(leftHandCommentaryTarget) {
                leftHandCommentaryTarget.position = motionData.leftHandTrajectory.keyframes[currentFrameIndex].position;
                leftHandCommentaryTarget.rotation = motionData.leftHandTrajectory.keyframes[currentFrameIndex].rotation;
                leftHandCommentaryAnimator.SetFloat(triggerParam, motionData.leftHandTrajectory.keyframes[currentFrameIndex].animationName == "pinch" ? 1 : 0);
                leftHandCommentaryAnimator.SetFloat(gripParam, motionData.leftHandTrajectory.keyframes[currentFrameIndex].animationName == "fist" ? 1 : 0);
            }

            if(rightHandCommentaryAnimator) {
                rightHandCommentaryTarget.position = motionData.rightHandTrajectory.keyframes[currentFrameIndex].position;
                rightHandCommentaryTarget.rotation = motionData.rightHandTrajectory.keyframes[currentFrameIndex].rotation;
                rightHandCommentaryAnimator.SetFloat(triggerParam, motionData.rightHandTrajectory.keyframes[currentFrameIndex].animationName == "pinch" ? 1 : 0);
                rightHandCommentaryAnimator.SetFloat(gripParam, motionData.rightHandTrajectory.keyframes[currentFrameIndex].animationName == "fist" ? 1 : 0);
            }

            if(audioReplay != null) {
                var audioStartedThisFrame = audioReplay.TryStartPlayingAudio(motionData, GetEitherValidTrajectory().keyframes[currentFrameIndex].timestamp);
                if(audioStartedThisFrame) {
                    originalAudioSource.mute = true;
                    Invoke(nameof(RestoreOriginalAudio), motionData.clipLengthInSeconds);
                }
            }

            ReplayTimeInSeconds = eitherTrajectory.keyframes[currentFrameIndex].timestamp;
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            currentFrameIndex++;
        }
        
        public void JumpToTime(float normalizedTargetTime) {
            var frameIndexBeforeJumping = currentFrameIndex;
            
            // Get target frame index:
            // A faster method would be to estimate which keyframe is closest to the target time,
            // then search in both directions (time-wise) and abort as soon as the time delta is increasing again.
            var eitherTrajectory = GetEitherValidTrajectory();
            var targetTime = normalizedTargetTime * clipLengthInSeconds;
            var minDelta = float.MaxValue;
            for(var i = 0; i < eitherTrajectory.keyframes.Count; i++) {
                var delta = Mathf.Abs(eitherTrajectory.keyframes[i].timestamp - targetTime);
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

            if(audioReplay != null) {
                audioReplay.JumpToTime(targetTime, motionData);
                if(IsPlaying) audioReplay.Resume();
                CancelInvoke(nameof(RestoreOriginalAudio));
                originalAudioSource.mute = true;
                var remainingTime = motionData.clipLengthInSeconds - (targetTime - motionData.audioRecordings[0].timestamp);
                Invoke(nameof(RestoreOriginalAudio), remainingTime);
            }
            
            PlayNextFrame();    // Play one frame to ensure hands are in the correct position.
        }
        
        public void TryStartPlayingCommentary(MotionData originalMotionData, float timestamp) {
            var commentaryToPlay = originalMotionData.commentaries.Find(commentary => Math.Abs(commentary.timestamp - timestamp) < 0.0001f);
            if(commentaryToPlay == null) return;
            var filePath = Path.Combine(FileUtils.GetRecordingsPath(), commentaryToPlay.fileName);
            LoadMotionDataFromFile(filePath);
            SetPlayState(true);
            Debug.Log($"start playing commentary. currentFrameIndex: {currentFrameIndex}");
        }

        public void Unload() {
            loadedFilePath = string.Empty;
            motionData = null;
            leftHandCommentaryTarget.gameObject.SetActive(false);
            rightHandCommentaryTarget.gameObject.SetActive(false);
            currentFrameIndex = 0;
            clipLengthInSeconds = 0;
            fixedFrameTime = null;
            originalAudioSource.mute = false;
            IsPlaying = false;
            if(audioReplay != null) {
                audioReplay.Pause();
            }
        }

        private bool TrajectoriesNullOrEmpty() {
            return (motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) ||
                   (motionData.leftHandTrajectory?.keyframes.Count == 0 && motionData.rightHandTrajectory?.keyframes.Count == 0);
        }

        // Return the trajectory that has more keyframes. They should either have the same number of keyframes or one of them should have 0.
        private HandTrajectory GetEitherValidTrajectory() {
            if(motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) return null;
            if(motionData.leftHandTrajectory?.keyframes.Count > motionData.rightHandTrajectory?.keyframes.Count) {
                return motionData.leftHandTrajectory;
            }
            return motionData.rightHandTrajectory;
        }
        
        private void RestoreOriginalAudio() {
            if(originalAudioSource != null) {
                originalAudioSource.mute = false;
            }
        }
    }
}