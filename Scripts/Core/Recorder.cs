using UnityEngine;

namespace VRRecorder {
    public abstract class Recorder : MonoBehaviour {
        public abstract void StartRecording();
        public abstract void StopRecording();
        public abstract void RecordFrame();
        [HideInInspector] public int framesPerSecond;
    }
}