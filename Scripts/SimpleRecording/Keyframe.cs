using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRRecorder.SimpleRecording {
    [Serializable]
    public class Keyframe {
        public float timestamp;
        public string test = "asdf";
        public int i = 3;
        public float f = 3.3f;
        public Vector3 v = new Vector3(1, 2, 3);
        // public Vector3 position;
        // public Quaternion rotation;
    }

    [Serializable]
    public class Keyframes {
        public readonly List<Keyframe> keyframes = new();
    }

    [Serializable]
    public class ScaledKeyframe : Keyframe {
        public Vector3 scale;
    }
}