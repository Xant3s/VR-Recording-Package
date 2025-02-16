using UnityEngine;

namespace VRRecorder.SimpleRecording {
    public class SimpleReplay : ReplayManager {
        [SerializeField] private TextAsset initialReplayClip;
        [SerializeField] private Transform leftHandReplayTarget;
        [SerializeField] private Transform rightHandReplayTarget;
        private MotionData motionData;
        private FixedFrameTime fixedFrameTime;
        private int currentFrameIndex;


        private void Awake() {
            FindObjectOfType<ReplayUI>().timeSlider.onValueChanged.AddListener(JumpInTime);
        }
        
        private void Start() {
            if(initialReplayClip != null) {
                motionData = JsonUtility.FromJson<MotionData>(initialReplayClip.text);
                SetMotionData(motionData);
                fixedFrameTime = new FixedFrameTime(motionData.framesPerSecond);
                fixedFrameTime.SetCallback(PlayNextFrame);
                fixedFrameTime.speed = speed;
            }
        }
        
        private void Update() {
            if(!IsPlaying || TrajectoriesNullOrEmpty()) return;
            fixedFrameTime.Update();
        }

        public void SetMotionData(MotionData motionData) {
            this.motionData = motionData;
            clipLengthInSeconds = motionData.clipLengthInSeconds;
            var eitherTrajectory = GetEitherValidTrajectory();
            currentFrameIndex = Mathf.FloorToInt(eitherTrajectory.keyframes.Count * NormalizedStartTime);
        }

        private void PlayNextFrame() {
            var eitherTrajectory = GetEitherValidTrajectory();
            
            if(currentFrameIndex >= eitherTrajectory.keyframes.Count) {
                if(IsLooping) {
                    currentFrameIndex = 0;
                }
                else {
                    IsPlaying = false;
                    return;
                }
            }

            if(leftHandReplayTarget) {
                leftHandReplayTarget.localPosition = motionData.leftHandTrajectory.keyframes[currentFrameIndex].position;
                leftHandReplayTarget.localRotation = motionData.leftHandTrajectory.keyframes[currentFrameIndex].rotation;
            }

            if(rightHandReplayTarget) {
                rightHandReplayTarget.localPosition = motionData.rightHandTrajectory.keyframes[currentFrameIndex].position;
                rightHandReplayTarget.localRotation = motionData.rightHandTrajectory.keyframes[currentFrameIndex].rotation;
            }

            ReplayTimeInSeconds = eitherTrajectory.keyframes[currentFrameIndex].timestamp;
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            currentFrameIndex++;
        }

        private void JumpInTime(float normalizedTargetTime) {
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
                    return; // currentFrameIndex is now set to the closest keyframe.
                }
            }
        }

        private bool TrajectoriesNullOrEmpty() {
            return (motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) ||
                   (motionData.leftHandTrajectory?.keyframes.Count == 0 && motionData.rightHandTrajectory?.keyframes.Count == 0);
        }

        // Return the trajectory that has more keyframes. They should either have the same number of keyframes or one of them should have 0.
        private Trajectory GetEitherValidTrajectory() {
            if(motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) return null;
            if(motionData.leftHandTrajectory?.keyframes.Count > motionData.rightHandTrajectory?.keyframes.Count) {
                return motionData.leftHandTrajectory;
            }
            return motionData.rightHandTrajectory;
        }
    }
}