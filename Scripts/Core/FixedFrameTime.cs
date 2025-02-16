using System;
using UnityEngine;

namespace VRRecorder {
    public class FixedFrameTime {
        public float speed = 1;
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
            frameTimeAccumulator += Time.deltaTime * speed;
            
            if(frameTimeAccumulator >= fixedTimeStep) {
                callback?.Invoke();
                frameTimeAccumulator -= fixedTimeStep;
            }
        }
    }
}