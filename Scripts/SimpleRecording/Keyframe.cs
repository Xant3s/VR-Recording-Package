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
    public class HandKeyframe : Keyframe {
        public string animationName;    // open, fist, pinch
    }

    [Serializable]
    public class Trajectory {
        public List<Keyframe> keyframes = new();
    }

    [Serializable]
    public class EventKeyframe {
        public float timestamp;
        public List<string> eventIds = new();
    }

    [Serializable]
    public class EventList {
        public List<EventKeyframe> eventKeyframes = new();
    }

    [Serializable]
    public class MotionData {
        public Trajectory leftHandTrajectory = new();
        public Trajectory rightHandTrajectory = new();
        public List<Trajectory> recordedObjectTrajectories = new();
        public EventList eventList = new();
        public float clipLengthInSeconds;
        public int framesPerSecond;
    }
}