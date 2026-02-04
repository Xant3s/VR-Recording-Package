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
        public void BuildFrameIndex() {
            frames = new List<Frame>(totalFrameCount);

            // Build lookup for object trajectories by transformId
            var objectLookup = new Dictionary<string, List<Keyframe>>();
            foreach(var trajectory in recordedObjectTrajectories) {
                objectLookup[trajectory.transformId] = trajectory.keyframes;
            }

            // Build lookup for events by frame index (using timestamp matching)
            var eventLookup = new Dictionary<int, List<Event>>();
            foreach(var eventKeyframe in eventKeyframes) {
                var frameIndex =
                    FindFrameIndexForTimestamp(eventKeyframe.timestamp);
                if(frameIndex >= 0) {
                    eventLookup[frameIndex] = eventKeyframe.events;
                }
            }

            // Build frames from hand trajectories (they define the frame count)
            var handTrajectory = leftHandTrajectory.Count > 0
                ? leftHandTrajectory
                : rightHandTrajectory;

            for(int i = 0; i < handTrajectory.Count; i++) {
                var frame = new Frame {
                    timestamp = handTrajectory[i].timestamp
                };

                // Left hand
                if(i < leftHandTrajectory.Count) {
                    var lh = leftHandTrajectory[i];
                    frame.leftHand = new HandData {
                        position = lh.position,
                        rotation = lh.rotation,
                        animationName = lh.animationName
                    };
                }

                // Right hand
                if(i < rightHandTrajectory.Count) {
                    var rh = rightHandTrajectory[i];
                    frame.rightHand = new HandData {
                        position = rh.position,
                        rotation = rh.rotation,
                        animationName = rh.animationName
                    };
                }

                // Objects - find keyframes at this timestamp
                frame.objects = new List<ObjectKeyframe>();
                foreach(var (transformId, keyframes) in objectLookup) {
                    // Find keyframe at or before this timestamp
                    var objectKeyframe =
                        FindObjectKeyframeForFrame(keyframes, frame.timestamp);
                    if(objectKeyframe != null) {
                        frame.objects.Add(new ObjectKeyframe {
                            transformId = transformId,
                            position = objectKeyframe.position,
                            rotation = objectKeyframe.rotation
                        });
                    }
                }

                // Events
                if(eventLookup.TryGetValue(i, out var events)) {
                    frame.events = events;
                }

                frames.Add(frame);
            }
        }

        private int FindFrameIndexForTimestamp(float timestamp) {
            var handTrajectory = leftHandTrajectory.Count > 0
                ? leftHandTrajectory
                : rightHandTrajectory;
            for(int i = 0; i < handTrajectory.Count; i++) {
                if(Math.Abs(handTrajectory[i].timestamp - timestamp) < 0.001f) {
                    return i;
                }
            }

            return -1;
        }

        private static Keyframe FindObjectKeyframeForFrame(
            List<Keyframe> keyframes, float timestamp) {
            Keyframe result = null;
            foreach(var kf in keyframes) {
                if(kf.timestamp <= timestamp) {
                    result = kf;
                }
                else {
                    break; // Keyframes are sorted by timestamp
                }
            }

            return result;
        }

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
    }

    [Serializable]
    public class Annotation {
        public float timestamp;
        public float durationInSeconds;
        public string fileName;
    }
}