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
            if(globalStateMachine.State == GlobalState.Recording && recordingManager.RecordingConfiguration.recordBookmarks) {
                cachedTimestamps.Add(Time.time);
            }
        }

        public override void RecordFrame(MotionData motionData, float timestamp) {
            foreach(var _ in cachedTimestamps) {
                var bookmark = new Bookmark {
                    timestamp = timestamp
                };
                motionData.bookmarks.Add(bookmark);
            }
            cachedTimestamps.Clear();
        }
    }
}