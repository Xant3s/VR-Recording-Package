using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRRecorder.Core {
    [Serializable]
    public class Metadata {
        public List<Bookmark> bookmarks = new();
        public List<AudioRecording> audioRecordings = new();
        public List<Annotation> Voiceovers = new();
        public List<Annotation> BranchingRecordings = new();
        public string savegameId;
        public float clipLengthInSeconds;
        public float firstFrameTimestamp = -1;
        public float lastFrameTimestamp;
        public int framesPerSecond;
        public int totalFrameCount;

        
        public void Reset() {
            bookmarks.Clear();
            audioRecordings.Clear();
            Voiceovers.Clear();
            BranchingRecordings.Clear();
            savegameId = null;
            clipLengthInSeconds = 0;
            firstFrameTimestamp = -1;
            lastFrameTimestamp = 0;
            framesPerSecond = 0;
            totalFrameCount = 0;
        }
    }

    [Serializable]
    public struct Frame {
        public float timestamp;
        public bool isKeyframe;
        public HandData? leftHand;
        public HandData? rightHand;
        public List<ObjectKeyframe> objects;
        public List<Event> events;

        
        public void Clear() {
            timestamp = -1;
            isKeyframe = false;
            leftHand = null;
            rightHand = null;
            objects?.Clear();
            events?.Clear();
        }
    }

    [Serializable]
    public struct HandData {
        public Vector3 position;
        public Quaternion rotation;
        public string animationName; // open, fist, pinch
    }

    [Serializable]
    public struct ObjectKeyframe {
        public string transformId;
        public Vector3 position;
        public Quaternion rotation;
        public bool isLocal;
    }

    [Serializable]
    public class Event {
        public string eventID;
        public List<object> parameters = new();
    }

    [Serializable]
    public struct Bookmark {
        public float timestamp;
    }

    [Serializable]
    public class AudioRecording {
        public float timestamp;
        public float durationInSeconds;
        public int sampleRate = 48000;
        public string streamId;
        public byte[] data;
    }

    [Serializable]
    public class Annotation {
        public float timestamp;
        public float durationInSeconds;
        public int sampleRate = 48000;
        public string streamId;
        public List<ulong> chunkIds = new();
    }
}