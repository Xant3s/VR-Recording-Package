using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRRecorder.Core {
    [Serializable]
    public class MotionData {
        public List<HandKeyframe> leftHandTrajectory = new();
        public List<HandKeyframe> rightHandTrajectory = new();
        public List<Trajectory> recordedObjectTrajectories = new();
        public List<EventKeyframe> eventKeyframes = new();
        public List<Bookmark> bookmarks = new();
        public List<AudioRecording> audioRecordings = new();
        public List<Commentary> commentaries = new();
        public List<Commentary> insertions = new();
        public string savegameId;
        public float clipLengthInSeconds;
        public float firstFrameTimestamp = -1;
        public float lastFrameTimestamp;
        public int framesPerSecond;
        public int totalFrameCount;
    }
    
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
        public string transformId;
        public List<Keyframe> keyframes = new();
    }

    [Serializable]
    public class EventKeyframe {
        public float timestamp;
        public List<Event> events = new();
    }

    [Serializable]
    public class Event {
        public string eventID;
        public List<object> parameters = new();
    }

    [Serializable]
    public class Bookmark {
        public float timestamp;
    }

    [Serializable]
    public class AudioRecording {
        public float timestamp;
        public float durationInSeconds;
        public string fileName;
    }

    [Serializable]
    public class Commentary {
        public float timestamp;
        public float durationInSeconds;
        public string fileName; 
    }
}