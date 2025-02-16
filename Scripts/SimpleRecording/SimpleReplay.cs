using System.IO;
using UnityEngine;

namespace VRRecorder.SimpleRecording {
    public class SimpleReplay : ReplayManager {
        [SerializeField] private TextAsset initialReplayClip;
        [SerializeField] private Transform replayObject;    // TODO: allow multiple
        [SerializeField] [Range(1, 144)] private int framesPerSecond = 30;
        private Trajectory trajectory;  // TODO: one per replay object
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
                trajectory = JsonUtility.FromJson<Trajectory>(initialReplayClip.text);
                SetTrajectory(trajectory);
            }
        }
        
        private void Update() {
            if(!IsPlaying || trajectory == null || trajectory.keyframes.Count == 0) return;
            fixedFrameTime.Update();
        }

        public void SetTrajectory(Trajectory trajectory) {
            this.trajectory = trajectory;
            clipLengthInSeconds = (float) trajectory.keyframes.Count / framesPerSecond;
            currentFrameIndex = Mathf.FloorToInt(trajectory.keyframes.Count * NormalizedStartTime);
        }

        private void PlayNextFrame() {
            if(currentFrameIndex >= trajectory.keyframes.Count) {
                if(IsLooping) {
                    currentFrameIndex = 0;
                }
                else {
                    IsPlaying = false;
                    return;
                }
            }
            replayObject.localPosition = trajectory.keyframes[currentFrameIndex].position;
            replayObject.localRotation = trajectory.keyframes[currentFrameIndex].rotation;
            ReplayTimeInSeconds = trajectory.keyframes[currentFrameIndex].timestamp;
            NormalizedReplayTime = ReplayTimeInSeconds / clipLengthInSeconds;
            currentFrameIndex++;
        }

        private void JumpInTime(float normalizedTargetTime) {
            // A faster method would be to estimate which keyframe is closest to the target time,
            // then search in both directions (time-wise) and abort as soon as the time delta is increasing again.
            var targetTime = normalizedTargetTime * clipLengthInSeconds;
            var minDelta = float.MaxValue;
            for(var i = 0; i < trajectory.keyframes.Count; i++) {
                var delta = Mathf.Abs(trajectory.keyframes[i].timestamp - targetTime);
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