using System;
using System.Collections.Generic;
using UnityEngine;

namespace EventRecording {
    // cache events until then next recorded frame (depends on fps)
    public class EventRecorder : MonoBehaviour {     // TODO: is there a need for monobehavior?
        private readonly List<Guid> cachedEvents = new();

        // TODO: only record events if recording is active
        public void CacheEvent(Guid id) {
            cachedEvents.Add(id);
        }
        
        public ICollection<Guid> GetCachedEventIds() {
            return cachedEvents;
        }
        
        public void ClearCachedEvents() {
            cachedEvents.Clear();
        }
    }
}