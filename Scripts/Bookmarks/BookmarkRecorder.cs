using System.Collections.Generic;
using Core;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Bookmarks {
    public class BookmarkRecorder : Recorder {
        private RecordManager recordingManager;
        private readonly List<float> cachedTimestamps = new();
        
        
        private void Awake() {
            recordingManager = FindObjectOfType<RecordManager>();
        }
        
        public void AddBookmark() {
            if(recordingManager.State == RecordingState.Recording) {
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