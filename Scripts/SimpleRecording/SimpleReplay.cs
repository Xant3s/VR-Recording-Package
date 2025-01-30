using UnityEngine;

namespace VRRecorder.SimpleRecording {
    public class SimpleReplay : MonoBehaviour {
        [SerializeField] private Transform replayObject;
        [SerializeField] [Range(1, 144)] private int framesPerSecond = 30;
        private Keyframe[] keyframes;
        private float fixedTimeStep;
        private float frameTimeAccumulator;
        private bool isPlaying;
        private int currentFrameIndex;
        
        
        public void Replay(Keyframe[] frames) {
            isPlaying = true;
            keyframes = frames;
        }

        private void Awake() {
            fixedTimeStep = 1.0f / framesPerSecond;
        }

        private void Update() {
            if(!isPlaying) return;
            frameTimeAccumulator += Time.deltaTime;

            if(frameTimeAccumulator >= fixedTimeStep) {
                // Fixed-FPS logic
                PlayNextFrame();
                frameTimeAccumulator -= fixedTimeStep;
            }
        }

        private void PlayNextFrame() {
            if(currentFrameIndex >= keyframes.Length) {
                isPlaying = false;
                return;
            }
            replayObject.localPosition = keyframes[currentFrameIndex].position;
            replayObject.localRotation = keyframes[currentFrameIndex].rotation;
            currentFrameIndex++;
        }
    }
}