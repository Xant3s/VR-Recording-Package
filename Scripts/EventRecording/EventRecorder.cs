using System.Collections.Generic;
using Core;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Insertion;
using Event = VRRecorder.Core.Event;

namespace VRRecorder.EventRecording {
    // cache events until then next recorded frame (depends on fps)
    public class EventRecorder : Recorder {
        private GlobalStateMachine globalStateMachine;
        private RecordManager recordingManager;
        private InsertionRecorder insertionRecorder;
        private readonly List<Event> cachedEvents = new();

        
        private void Awake() {
            globalStateMachine = FindObjectOfType<GlobalStateMachine>();
            recordingManager = FindObjectOfType<RecordManager>();
            insertionRecorder = FindObjectOfType<InsertionRecorder>();
        }
        
        public void CacheEvent(string id) {
            if(globalStateMachine.State == GlobalState.Recording && recordingManager.RecordingConfiguration.recordBookmarks || insertionRecorder.State == RecordingState.Recording) {
                cachedEvents.Add(new Event {eventID = id});
            }
        }
        
        public void CacheEvent(Event newEvent) {
            if(globalStateMachine.State == GlobalState.Recording && recordingManager.RecordingConfiguration.recordBookmarks || insertionRecorder.State == RecordingState.Recording) {
                cachedEvents.Add(newEvent);
            }
        }

        public override void RecordFrame(MotionData motionData, float timestamp) {
            if(cachedEvents.Count == 0) return;
            
            var eventKeyframe = new EventKeyframe {
                timestamp = timestamp
            };
            eventKeyframe.events.AddRange(cachedEvents);
            motionData.eventKeyframes.Add(eventKeyframe);
            cachedEvents.Clear();
        }
    }
}