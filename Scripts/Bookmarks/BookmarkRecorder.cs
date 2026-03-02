using System.Collections.Generic;
using Core;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Bookmarks {
    public class BookmarkRecorder : Recorder {
        private GlobalStateMachine globalStateMachine;
        private RecordManager recordingManager;
        private readonly List<float> cachedTimestamps = new();
        
        
        private void Awake() {
            globalStateMachine = FindObjectOfType<GlobalStateMachine>();
            recordingManager = FindObjectOfType<RecordManager>();
        }
        
        public void AddBookmark() {
            if(RecordingIsActive()) {
                cachedTimestamps.Add(Time.time);
            }
        }

        public override void RecordFrame(MotionData motionData, VRRecorder.Core.Frame frame, float timestamp) {
            foreach(var _ in cachedTimestamps) {
                var bookmark = new Bookmark {
                    timestamp = timestamp
                };
                motionData.bookmarks.Add(bookmark);
            }
            cachedTimestamps.Clear();
        }
        
        private bool RecordingIsActive() => recordingManager.RecordingConfiguration.recordBookmarks 
                                            && globalStateMachine.State is GlobalState.Recording 
                                                or GlobalState.RecordingInsertion 
                                                or GlobalState.RecordingCommentary;
    }
}