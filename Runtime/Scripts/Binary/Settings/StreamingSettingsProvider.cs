using UnityEngine;
using VRRecorder.Binary;

namespace VRRecorder.Core {
    public class StreamingSettingsProvider : MonoBehaviour {
        public static StreamingSettings Settings { get; private set; }

        [Tooltip("The StreamingSettings asset to use as the global instance.")]
        public StreamingSettings settings;

        private void Awake() {
            if(settings != null) {
                Settings = settings;
            }
        }
    }
}