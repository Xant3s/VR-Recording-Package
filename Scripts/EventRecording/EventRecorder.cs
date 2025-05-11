using System.Collections.Generic;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Insertion;

namespace VRRecorder.EventRecording {
    // cache events until then next recorded frame (depends on fps)
    public class EventRecorder : MonoBehaviour {
        private RecordManager recordingManager;
        private InsertionRecorder insertionRecorder;
        private readonly List<string> cachedEvents = new();

        
        private void Awake() {
            recordingManager = FindObjectOfType<RecordManager>();
            insertionRecorder = FindObjectOfType<InsertionRecorder>();
        }
        
        public void CacheEvent(string id) {
            if(recordingManager.IsRecording || insertionRecorder.IsRecording) {
                cachedEvents.Add(id);
            }
        }

        internal void CollectEvents(MotionData motionData, float timestamp) {
            if(cachedEvents.Count == 0) return;
            
            var eventKeyframe = new EventKeyframe {
                timestamp = timestamp
            };
            eventKeyframe.eventIds.AddRange(cachedEvents);
            motionData.eventKeyframes.Add(eventKeyframe);
            cachedEvents.Clear();
        }
    }
}