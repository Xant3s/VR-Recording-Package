using System;
using System.Collections.Generic;
using UnityEngine;
using VRRecorder;

namespace EventRecording {
    // cache events until then next recorded frame (depends on fps)
    public class EventRecorder : MonoBehaviour {     // TODO: is there a need for monobehavior?
        private RecordManager recordingManager;
        private readonly List<Guid> cachedEvents = new();

        
        private void Awake() {
            recordingManager = FindObjectOfType<RecordManager>();
        }
        
        public void CacheEvent(Guid id) {
            if(recordingManager.IsRecording) {
                cachedEvents.Add(id);
            }
        }
        
        public ICollection<Guid> GetCachedEventIds() {
            return cachedEvents;
        }
        
        public void ClearCachedEvents() {
            cachedEvents.Clear();
        }
    }
}