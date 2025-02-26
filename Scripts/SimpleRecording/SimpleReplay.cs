using EventRecording;
using UnityEngine;

namespace VRRecorder.SimpleRecording {
    public class SimpleReplay : ReplayManager {
        [SerializeField] private TextAsset initialReplayClip;
        [SerializeField] private Transform leftHandReplayTarget;
        [SerializeField] private Transform rightHandReplayTarget;
        private EventRegistry eventRegistry;
        private MotionData motionData;
        private FixedFrameTime fixedFrameTime;
        private Animator leftHandReplayAnimator;
        private Animator rightHandReplayAnimator;
        private static readonly int gripParam = Animator.StringToHash("Grip");
        private static readonly int triggerParam = Animator.StringToHash("Trigger");
        private int currentFrameIndex;


        private void Awake() {
            eventRegistry = FindObjectOfType<EventRegistry>();
            FindObjectOfType<ReplayUI>().timeSlider.onValueChanged.AddListener(JumpInTime);
            leftHandReplayAnimator = leftHandReplayTarget?.GetComponent<Animator>();
            rightHandReplayAnimator = rightHandReplayTarget?.GetComponent<Animator>();
        }
        
        private void Start() {
            if(initialReplayClip != null) {
                motionData = JsonUtility.FromJson<MotionData>(initialReplayClip.text);
                SetMotionData(motionData);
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
            fixedFrameTime = new FixedFrameTime(motionData.framesPerSecond);
            fixedFrameTime.SetCallback(PlayNextFrame);
            fixedFrameTime.speed = speed;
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
                leftHandReplayTarget.position = motionData.leftHandTrajectory.keyframes[currentFrameIndex].position;
                leftHandReplayTarget.rotation = motionData.leftHandTrajectory.keyframes[currentFrameIndex].rotation;
                leftHandReplayTarget.Rotate(Vector3.forward, 90); // Quick fix.
                leftHandReplayAnimator.SetFloat(triggerParam, motionData.leftHandTrajectory.keyframes[currentFrameIndex].animationName == "pinch" ? 1 : 0);
                leftHandReplayAnimator.SetFloat(gripParam, motionData.leftHandTrajectory.keyframes[currentFrameIndex].animationName == "fist" ? 1 : 0);
            }

            if(rightHandReplayTarget) {
                rightHandReplayTarget.position = motionData.rightHandTrajectory.keyframes[currentFrameIndex].position;
                rightHandReplayTarget.rotation = motionData.rightHandTrajectory.keyframes[currentFrameIndex].rotation;
                rightHandReplayTarget.Rotate(Vector3.forward, -90); // Quick fix.
                rightHandReplayAnimator.SetFloat(triggerParam, motionData.rightHandTrajectory.keyframes[currentFrameIndex].animationName == "pinch" ? 1 : 0);
                rightHandReplayAnimator.SetFloat(gripParam, motionData.rightHandTrajectory.keyframes[currentFrameIndex].animationName == "fist" ? 1 : 0);
            }

            foreach(var actionId in motionData.eventList.eventIds) {
                eventRegistry.GetAction(actionId).Invoke();
            }

            ReplayTimeInSeconds = eitherTrajectory.keyframes[currentFrameIndex].timestamp;
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            currentFrameIndex++;
        }

        private void JumpInTime(float normalizedTargetTime) {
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
                    return; // currentFrameIndex is now set to the closest keyframe.
                }
            }
            
            // TODO: apply actions/inverseActions until the target time is reached.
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