using System.Collections.Generic;
using Core;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Insertion;
using Event = VRRecorder.Core.Event;

namespace VRRecorder.EventRecording {
    // cache events until then next recorded frame (depends on fps)
    public class EventRecorder : Recorder {
        private RecordManager recordingManager;
        private InsertionRecorder insertionRecorder;
        private readonly List<Event> cachedEvents = new();

        
        private void Awake() {
            recordingManager = FindObjectOfType<RecordManager>();
            insertionRecorder = FindObjectOfType<InsertionRecorder>();
        }
        
        public void CacheEvent(string id) {
            if(recordingManager.State == RecordingState.Recording || insertionRecorder.State == RecordingState.Recording) {
                cachedEvents.Add(new Event {eventID = id});
            }
        }
        
        public void CacheEvent(Event newEvent) {
            if(recordingManager.State == RecordingState.Recording || insertionRecorder.State == RecordingState.Recording) {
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