using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRRecorder.EventRecording {
    // Stores all events that can be recorded. Exists at runtime only, i.e. cannot be serialized.
    public class EventRegistry : MonoBehaviour {
        private readonly Dictionary<Guid, EventEntry> eventTable = new();   // Using Guid as key instead of string to avoid runtime string comparison.
        
        public void RegisterEvent(Guid id, Action action, Guid inverseActionId) {
            if(eventTable.ContainsKey(id)) return;
            eventTable.Add(id, new EventEntry {
                id = id,
                action = action,
                inverseActionId = inverseActionId
            });
        }
        
        public Action GetAction(Guid id) {
            return eventTable[id].action;
        }
        
        public Action GetInverseAction(Guid id) {
            return eventTable[eventTable[id].inverseActionId].action;
        }
    }

    public struct EventEntry {
        public Guid id;
        public Action action;
        public Guid inverseActionId;
    }
}