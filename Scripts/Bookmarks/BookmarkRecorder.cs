using System.Collections.Generic;
using UnityEngine;
using VRRecorder;

namespace Bookmarks {
    public class BookmarkRecorder : MonoBehaviour {
        private RecordManager recordingManager;
        private readonly List<float> cachedTimestamps = new();
        
        
        private void Awake() {
            recordingManager = FindObjectOfType<RecordManager>();
        }
        
        public void AddBookmark() {
            if(recordingManager.IsRecording) {
                cachedTimestamps.Add(Time.time);
            }
        }
        
        public ICollection<float> GetCachedTimestamps() {
            return cachedTimestamps;
        }
        
        public void ClearCachedTimestamps() {
            cachedTimestamps.Clear();
        }
    }
}