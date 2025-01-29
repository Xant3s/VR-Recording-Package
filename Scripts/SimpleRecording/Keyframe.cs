using UnityEngine;

namespace VRRecorder.SimpleRecording {
    public class Keyframe {
        public float timestamp;
        public Vector3 position;
        public Quaternion rotation;
    }

    public class ScaledKeyframe : Keyframe {
        public Vector3 scale;
    }
}