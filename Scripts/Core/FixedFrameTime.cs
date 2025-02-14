using System;
using UnityEngine;

namespace VRRecorder {
    public class FixedFrameTime {
        private Action callback;
        private float fixedTimeStep;
        private float frameTimeAccumulator;

        
        public FixedFrameTime(int framesPerSecond) {
            fixedTimeStep = 1.0f / framesPerSecond;
        }
        
        public void SetCallback(Action newCallback) {
            callback = newCallback;
        }
        
        public void Update() {
            frameTimeAccumulator += Time.deltaTime;
            
            if(frameTimeAccumulator >= fixedTimeStep) {
                callback?.Invoke();
                frameTimeAccumulator -= fixedTimeStep;
            }
        }
    }
}