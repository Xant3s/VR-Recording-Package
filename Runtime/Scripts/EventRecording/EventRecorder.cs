using System.Collections.Generic;
using VRRecorder.Core;
using Event = VRRecorder.Core.Event;

namespace VRRecorder.EventRecording {
    // cache events until then next recorded frame (depends on fps)
    public class EventRecorder : Recorder {
        public static EventRecorder Instance { get; private set; }
        private GlobalStateMachine globalStateMachine;
        private RecordManager recordingManager;
        private readonly List<Event> cachedEvents = new();


        private void Awake() {
            if(Instance != null && Instance != this) {
                Destroy(this);
                return;
            }
            Instance = this;

            globalStateMachine = FindObjectOfType<GlobalStateMachine>();
            recordingManager = FindObjectOfType<RecordManager>();
        }

        public override void StartRecording(Metadata metadata) {
            cachedEvents.Clear();
        }

        public void CacheEvent(string id) {
            if(RecordingIsActive()) {
                cachedEvents.Add(new Event { eventID = id });
            }
        }

        public void CacheEvent(Event newEvent) {
            if(RecordingIsActive()) {
                cachedEvents.Add(newEvent);
            }
        }

        public override void RecordFrame(Metadata metadata, ref Frame frame, float timestamp) {
            if(cachedEvents.Count == 0) return;

            if(frame.events == null) {
                frame.events = new List<Event>(cachedEvents.Count);
            }

            frame.events.AddRange(cachedEvents);
            cachedEvents.Clear();
        }

        private bool RecordingIsActive() => recordingManager.RecordingConfiguration.recordEvents
                                            && globalStateMachine.State is GlobalState.Recording
                                                or GlobalState.RecordingBranchingRecording
                                                or GlobalState.RecordingVoiceover;
    }
}