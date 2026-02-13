using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRRecorder.Core {
    [Serializable]
    public class MotionData {
        public List<Bookmark> bookmarks = new();
        public List<AudioRecording> audioRecordings = new();
        public List<Annotation> commentaries = new();
        public List<Annotation> insertions = new();
        public string savegameId;
        public float clipLengthInSeconds;
        public float firstFrameTimestamp = -1;
        public float lastFrameTimestamp;
        public int framesPerSecond;
        public int totalFrameCount;

        [NonSerialized] public List<Frame> frames = new();
    }

    [Serializable]
    public class Frame {
        public float timestamp;
        public HandData leftHand;
        public HandData rightHand;
        public List<ObjectKeyframe> objects;
        public List<Event> events;
    }

    [Serializable]
    public class HandData {
        public Vector3 position;
        public Quaternion rotation;
        public string animationName; // open, fist, pinch
    }

    [Serializable]
    public class ObjectKeyframe {
        public string transformId;
        public Vector3 position;
        public Quaternion rotation;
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
        public byte[] data;
    }

    [Serializable]
    public class Annotation {
        public float timestamp;
        public float durationInSeconds;
        public string fileName;
        public List<ulong> chunkIds = new();
    }
}
