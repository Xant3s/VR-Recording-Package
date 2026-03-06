using System;
using System.Collections.Generic;
using Core;
using VRRecorder.Binary;
using VRRecorder.Core;

namespace VRRecorder.EventRecording {
    public class EventReplay : Player {
        private EventRegistry eventRegistry;
        private StreamingRecordingReader reader;

        private void Awake() {
            eventRegistry = FindObjectOfType<EventRegistry>();
        }

        public void SetReader(StreamingRecordingReader reader) {
            this.reader = reader;
        }

        public override void PlayNextKeyframe(ReplayFrameBatch batch, int localFrameIndex) {
            var frame = batch.frames[localFrameIndex];
            if(frame.events == null || frame.events.Count == 0) return;

            foreach(var e in frame.events) {
                eventRegistry.GetAction(e.eventID).Invoke(e.parameters.ToArray());
            }
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeJumping,
            Func<int, Core.Frame?> getFrame) {
            var eventIndex = reader?.EventIndex;
            if(eventIndex == null) return;

            if(targetFrameIndex > frameIndexBeforeJumping) {
                // Forward: play events in [frameIndexBeforeJumping, targetFrameIndex]
                var start = LowerBound(eventIndex, frameIndexBeforeJumping);
                for(var i = start; i < eventIndex.Count && eventIndex[i].frameIndex <= targetFrameIndex; i++) {
                    foreach(var e in eventIndex[i].events)
                        eventRegistry.GetAction(e.eventID).Invoke(e.parameters.ToArray());
                }
            }
            else {
                // Backward: undo events in (targetFrameIndex, frameIndexBeforeJumping-1] in reverse
                var end = UpperBound(eventIndex, frameIndexBeforeJumping - 1);
                for(var i = end - 1; i >= 0 && eventIndex[i].frameIndex > targetFrameIndex; i--) {
                    foreach(var e in eventIndex[i].events)
                        eventRegistry.GetInverseAction(e.eventID).Invoke(e.parameters.ToArray());
                }
            }
        }

        private static int LowerBound(List<(int frameIndex, List<Event> events)> list, int value) {
            int lo = 0,
                hi = list.Count;
            while(lo < hi) {
                var mid = (lo + hi) / 2;
                if(list[mid].frameIndex < value) lo = mid + 1;
                else hi = mid;
            }

            return lo;
        }

        private static int UpperBound(List<(int frameIndex, List<Event> events)> list, int value) {
            int lo = 0,
                hi = list.Count;
            while(lo < hi) {
                var mid = (lo + hi) / 2;
                if(list[mid].frameIndex <= value) lo = mid + 1;
                else hi = mid;
            }

            return lo;
        }
    }
}