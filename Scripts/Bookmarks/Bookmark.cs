using UnityEngine;
using VRRecorder.SimpleRecording;

namespace Bookmarks {
    // TODO: only allow jumping in time when recording is paused?
    public class Bookmark : MonoBehaviour {
        public float normalizedTargetTime;
        private SimpleReplay simpleReplay;
        
        
        private void Awake() {
            simpleReplay = FindObjectOfType<SimpleReplay>();
        }
        
        public void JumpToBookmark() {
            if(simpleReplay) {
                simpleReplay.JumpToTime(normalizedTargetTime);
            }
        }
    }
}