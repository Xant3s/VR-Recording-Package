using System;
using System.Collections.Generic;
using UnityEngine;
using VRRecorder;

namespace EventRecording {
    // cache events until then next recorded frame (depends on fps)
    public class EventRecorder : MonoBehaviour {     // TODO: is there a need for monobehavior?
        private RecordManager recordingManager;
        private readonly List<string> cachedEvents = new();

        
        private void Awake() {
            recordingManager = FindObjectOfType<RecordManager>();
        }
        
        public void CacheEvent(string id) {
            if(recordingManager.IsRecording) {
                cachedEvents.Add(id);
            }
        }
        
        public ICollection<string> GetCachedEventIds() {
            return cachedEvents;
        }
        
        public void ClearCachedEvents() {
            cachedEvents.Clear();
        }
    }
}