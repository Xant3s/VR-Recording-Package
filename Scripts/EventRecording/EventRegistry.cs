using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRRecorder.EventRecording {
    // Stores all events that can be recorded. Exists at runtime only, i.e. cannot be serialized.
    public class EventRegistry : MonoBehaviour {
        private readonly Dictionary<Guid, EventEntry> eventTable = new();   // Using Guid as key instead of string to avoid runtime string comparison.
        
        public void RegisterEvent(Guid id, Action action, Guid inverseActionId) {
            if(eventTable.ContainsKey(id)) {
                Debug.LogError("Event with id " + id + " is already registered. Make sure to unregister it when destroying the object that registered it.");
                return;
            }
            eventTable.Add(id, new EventEntry {
                id = id,
                action = action,
                inverseActionId = inverseActionId
            });
        }
        
        public void UnregisterEvent(Guid id) {
            if(!eventTable.Remove(id)) {
                Debug.LogError("Event with id " + id + " is not registered. Make sure to register it before unregistering.");
            }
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