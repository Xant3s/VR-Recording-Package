using System.Collections.Generic;
using UnityEngine;
using VRRecorder.Utils;

namespace VRRecorder.EventRecording {
    public delegate void EventAction(IReadOnlyList<object> args);

    // Stores all events that can be recorded. Exists at runtime only, i.e. cannot be serialized.
    public class EventRegistry : Singleton<EventRegistry> {
        private readonly Dictionary<string, EventEntry> eventTable =
            new(); // Using string instead of Guid is slower, but allows for deterministic dynamic registration of events.

        public void RegisterEvent(string id, EventAction action, string inverseActionId) {
            if(eventTable.ContainsKey(id)) {
                Debug.LogError("Event with id " + id +
                               " is already registered. Make sure to unregister it when destroying the object that registered it.");
                return;
            }

            eventTable.Add(id, new EventEntry {
                id = id,
                action = action,
                inverseActionId = inverseActionId
            });
        }

        public void UnregisterEvent(string id) {
            if(!eventTable.Remove(id)) {
                Debug.LogError("Event with id " + id +
                               " is not registered. Make sure to register it before unregistering.");
            }
        }

        public EventAction GetAction(string id) {
            return eventTable[id].action;
        }

        public EventAction GetInverseAction(string id) {
            return eventTable[eventTable[id].inverseActionId].action;
        }
    }

    public struct EventEntry {
        public string id;
        public EventAction action;
        public string inverseActionId;
    }
}