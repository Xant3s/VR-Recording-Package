using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRRecorder.Core {
    [Serializable]
    public class MotionData {
        // Existing arrays (for JSON serialization - backward compatibility)
        public List<HandKeyframe> leftHandTrajectory = new();
        public List<HandKeyframe> rightHandTrajectory = new();
        public List<Trajectory> recordedObjectTrajectories = new();
        public List<EventKeyframe> eventKeyframes = new();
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

        // NEW: Frame-based access (populated on load, used during replay)
        [NonSerialized] public List<Frame> frames = new();

        /// <summary>
        /// Converts array-based data to frame-based representation.
        /// Call after loading from JSON.
        /// </summary>
        // BuildFrameIndex logic removed as legacy JSON loading is no longer supported. 
        // Binary format loads directly into 'frames'.

        /// <summary>
        /// Converts frame-based data to array-based representation.
        /// Call before saving to JSON.
        /// </summary>
        public void BuildArraysFromFrames() {
            if(frames == null || frames.Count == 0) return;

            leftHandTrajectory = new List<HandKeyframe>(frames.Count);
            rightHandTrajectory = new List<HandKeyframe>(frames.Count);
            eventKeyframes = new List<EventKeyframe>();

            var objectTrajectoryLookup = new Dictionary<string, Trajectory>();

            foreach(var frame in frames) {
                // Left hand
                if(frame.leftHand != null) {
                    leftHandTrajectory.Add(new HandKeyframe {
                        timestamp = frame.timestamp,
                        position = frame.leftHand.position,
                        rotation = frame.leftHand.rotation,
                        animationName = frame.leftHand.animationName
                    });
                }

                // Right hand
                if(frame.rightHand != null) {
                    rightHandTrajectory.Add(new HandKeyframe {
                        timestamp = frame.timestamp,
                        position = frame.rightHand.position,
                        rotation = frame.rightHand.rotation,
                        animationName = frame.rightHand.animationName
                    });
                }

                // Objects
                if(frame.objects != null) {
                    foreach(var obj in frame.objects) {
                        if(!objectTrajectoryLookup.TryGetValue(obj.transformId, out var trajectory)) {
                            trajectory = new Trajectory { transformId = obj.transformId };
                            objectTrajectoryLookup[obj.transformId] = trajectory;
                        }

                        // Only add if position/rotation changed (deduplication)
                        var keyframes = trajectory.keyframes;
                        if(keyframes.Count == 0 ||
                           keyframes[^1].position != obj.position ||
                           keyframes[^1].rotation != obj.rotation) {
                            keyframes.Add(new Keyframe {
                                timestamp = frame.timestamp,
                                position = obj.position,
                                rotation = obj.rotation
                            });
                        }
                    }
                }

                // Events
                if(frame.events != null && frame.events.Count > 0) {
                    eventKeyframes.Add(new EventKeyframe {
                        timestamp = frame.timestamp,
                        events = frame.events
                    });
                }
            }

            recordedObjectTrajectories = new List<Trajectory>(objectTrajectoryLookup.Values);
            totalFrameCount = frames.Count;

            if(frames.Count > 0) {
                firstFrameTimestamp = frames[0].timestamp;
                lastFrameTimestamp = frames[^1].timestamp;
            }
        }
    }

    // NEW: Frame-based structure for internal use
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

    // Existing classes (kept for backward compatibility)
    [Serializable]
    public class Keyframe {
        public float timestamp;
        public Vector3 position;
        public Quaternion rotation;
    }

    [Serializable]
    public class HandKeyframe : Keyframe {
        public string animationName; // open, fist, pinch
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