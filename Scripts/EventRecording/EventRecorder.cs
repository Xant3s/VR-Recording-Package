using System.Collections.Generic;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Intersection;

namespace VRRecorder.EventRecording {
    // cache events until then next recorded frame (depends on fps)
    public class EventRecorder : MonoBehaviour {
        private RecordManager recordingManager;
        private IntersectionRecorder intersectionRecorder;
        private readonly List<string> cachedEvents = new();

        
        private void Awake() {
            recordingManager = FindObjectOfType<RecordManager>();
            intersectionRecorder = FindObjectOfType<IntersectionRecorder>();
        }
        
        public void CacheEvent(string id) {
            if(recordingManager.IsRecording || intersectionRecorder.IsRecording) {
                cachedEvents.Add(id);
            }
        }

        internal void CollectEvents(MotionData motionData, float timestamp) {
            var eventKeyframe = new EventKeyframe {
                timestamp = timestamp
            };
            eventKeyframe.eventIds.AddRange(cachedEvents);
            motionData.eventKeyframes.Add(eventKeyframe);
            cachedEvents.Clear();
        }
    }
}