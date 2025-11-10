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
        private readonly List<Event> cachedEvents = new();

        
        private void Awake() {
            globalStateMachine = FindObjectOfType<GlobalStateMachine>();
            recordingManager = FindObjectOfType<RecordManager>();
        }
        
        public void CacheEvent(string id) {
            if(RecordingIsActive()) {
                cachedEvents.Add(new Event {eventID = id});
            }
        }

        public void CacheEvent(Event newEvent) {
            if(RecordingIsActive()) {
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

        private bool RecordingIsActive() => recordingManager.RecordingConfiguration.recordEvents 
                                            && globalStateMachine.State is GlobalState.Recording 
                                                                        or GlobalState.RecordingInsertion 
                                                                        or GlobalState.RecordingCommentary;
    }
}