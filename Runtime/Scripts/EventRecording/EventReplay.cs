using System;
using VRRecorder.Binary;
using VRRecorder.Core;
using VRRecorder.Utils;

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
            if(batch == null) return;
            var frame = batch.frames[localFrameIndex];

            if(frame.events == null || frame.events.Count == 0) return;

            foreach(var e in frame.events) {
                eventRegistry.GetAction(e.eventID).Invoke(e.parameters.ToArray());
            }
        }

        public override void JumpToKeyframeAtIndex(int targetFrameIndex, int frameIndexBeforeSeek,
            Func<int, Core.Frame?> getFrame) {
            var eventIndex = reader?.EventIndex;
            if(eventIndex == null) return;

            if(targetFrameIndex > frameIndexBeforeSeek) {
                // Forward: play events in [frameIndexBeforeSeek, targetFrameIndex]
                var start = AlgorithmUtils.LowerBound(eventIndex, frameIndexBeforeSeek, e => e.frameIndex);
                for(var i = start; i < eventIndex.Count && eventIndex[i].frameIndex <= targetFrameIndex; i++) {
                    foreach(var e in eventIndex[i].events) {
                        eventRegistry.GetAction(e.eventID).Invoke(e.parameters.ToArray());
                    }
                }
            }
            else {
                // Backward: undo events in (targetFrameIndex, frameIndexBeforeSeek-1] in reverse
                var end = AlgorithmUtils.UpperBound(eventIndex, frameIndexBeforeSeek - 1, e => e.frameIndex);
                for(var i = end - 1; i >= 0 && eventIndex[i].frameIndex > targetFrameIndex; i--) {
                    foreach(var e in eventIndex[i].events) {
                        eventRegistry.GetInverseAction(e.eventID).Invoke(e.parameters.ToArray());
                    }
                }
            }
        }
    }
}