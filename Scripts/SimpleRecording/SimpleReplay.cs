using UnityEngine;

namespace VRRecorder.SimpleRecording {
    public class SimpleReplay : ReplayManager {
        [SerializeField] private TextAsset initialReplayClip;
        [SerializeField] private Transform leftHandReplayTarget;
        [SerializeField] private Transform rightHandReplayTarget;
        [SerializeField] [Range(1, 144)] private int framesPerSecond = 30;
        private Trajectory leftHandTrajectory;
        private Trajectory rightHandTrajectory;
        private FixedFrameTime fixedFrameTime;
        private int currentFrameIndex;


        private void Awake() {
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(PlayNextFrame);
            fixedFrameTime.speed = speed;
            FindObjectOfType<ReplayUI>().timeSlider.onValueChanged.AddListener(JumpInTime);
        }
        
        private void Start() {
            if(initialReplayClip != null) {
                leftHandTrajectory = JsonUtility.FromJson<Trajectory>(initialReplayClip.text);
                SetTrajectories(leftHandTrajectory, null);
            }
        }
        
        private void Update() {
            if(!IsPlaying || leftHandTrajectory == null || leftHandTrajectory.keyframes.Count == 0) return;
            fixedFrameTime.Update();
        }

        public void SetTrajectories(Trajectory leftHandTrajectory, Trajectory rightHandTrajectory) {
            this.leftHandTrajectory = leftHandTrajectory;
            this.rightHandTrajectory = rightHandTrajectory;
            var eitherTrajectory = leftHandTrajectory ?? rightHandTrajectory;
            clipLengthInSeconds = (float) eitherTrajectory.keyframes.Count / framesPerSecond;
            currentFrameIndex = Mathf.FloorToInt(eitherTrajectory.keyframes.Count * NormalizedStartTime);
        }

        private void PlayNextFrame() {
            if(currentFrameIndex >= leftHandTrajectory.keyframes.Count) {
                if(IsLooping) {
                    currentFrameIndex = 0;
                }
                else {
                    IsPlaying = false;
                    return;
                }
            }
            leftHandReplayTarget.localPosition = leftHandTrajectory.keyframes[currentFrameIndex].position;
            leftHandReplayTarget.localRotation = leftHandTrajectory.keyframes[currentFrameIndex].rotation;
            ReplayTimeInSeconds = leftHandTrajectory.keyframes[currentFrameIndex].timestamp;
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            currentFrameIndex++;
        }

        private void JumpInTime(float normalizedTargetTime) {
            // A faster method would be to estimate which keyframe is closest to the target time,
            // then search in both directions (time-wise) and abort as soon as the time delta is increasing again.
            var targetTime = normalizedTargetTime * clipLengthInSeconds;
            var minDelta = float.MaxValue;
            for(var i = 0; i < leftHandTrajectory.keyframes.Count; i++) {
                var delta = Mathf.Abs(leftHandTrajectory.keyframes[i].timestamp - targetTime);
                if(delta < minDelta) {
                    minDelta = delta;
                    currentFrameIndex = i;
                }
                else {
                    return; // currentFrameIndex is now set to the closest keyframe.
                }
            }
        }
    }
}