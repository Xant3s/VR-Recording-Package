using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRRecorder.SimpleRecording {
    [Serializable]
    public class Keyframe {
        public float timestamp;
        public Vector3 position;
        public Quaternion rotation;
    }

    [Serializable]
    public class Trajectory {
        public List<Keyframe> keyframes = new();
    }

    [Serializable]
    public class ScaledKeyframe : Keyframe {
        public Vector3 scale;
    }
}