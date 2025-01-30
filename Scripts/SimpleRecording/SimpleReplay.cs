using UnityEngine;

namespace VRRecorder.SimpleRecording {
    public class SimpleReplay : ReplayManager {
        [SerializeField] private Transform replayObject;
        [SerializeField] [Range(1, 144)] private int framesPerSecond = 30;
        private Keyframe[] keyframes;
        private float fixedTimeStep;
        private float frameTimeAccumulator;
        private int currentFrameIndex;
        
        
        public void Replay(Keyframe[] frames) {
            IsPlaying = true;
            keyframes = frames;
        }

        private void Awake() {
            fixedTimeStep = 1.0f / framesPerSecond;
        }

        private void Update() {
            if(!IsPlaying || keyframes == null || keyframes.Length == 0) return;
            frameTimeAccumulator += Time.deltaTime;

            if(frameTimeAccumulator >= fixedTimeStep) {
                // Fixed-FPS logic
                PlayNextFrame();
                frameTimeAccumulator -= fixedTimeStep;
            }
        }

        private void PlayNextFrame() {
            if(currentFrameIndex >= keyframes.Length) {
                IsPlaying = false;
                return;
            }
            replayObject.localPosition = keyframes[currentFrameIndex].position;
            replayObject.localRotation = keyframes[currentFrameIndex].rotation;
            currentFrameIndex++;
        }

        public override void TogglePlayState() {
            IsPlaying = !IsPlaying;
        }
    }
}