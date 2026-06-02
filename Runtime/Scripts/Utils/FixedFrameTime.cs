using System;
using UnityEngine;

namespace VRRecorder.Utils {
    public class FixedFrameTime {
        private Action callback;
        private readonly float fixedTimeStep;
        private float frameTimeAccumulator;


        public FixedFrameTime(int framesPerSecond) {
            fixedTimeStep = 1.0f / framesPerSecond;
        }

        public void SetCallback(Action newCallback) {
            callback = newCallback;
        }

        public void Update() {
            frameTimeAccumulator += Time.deltaTime;

            while(frameTimeAccumulator >= fixedTimeStep) {
                callback?.Invoke();
                frameTimeAccumulator -= fixedTimeStep;
            }
        }
    }
}