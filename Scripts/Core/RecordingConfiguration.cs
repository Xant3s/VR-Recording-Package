namespace VRRecorder.Core {
    public class RecordingConfiguration {
        public bool recordObjects = true;
        public bool recordGestures = true;
        public bool recordAudio = false;
        public bool recordEvents = true;
        public bool recordBookmarks = true;

        
        public static RecordingConfiguration Default => new();

        public static RecordingConfiguration Commentary => new() {
            recordObjects = false,
            recordGestures = true,
            recordAudio = true,
            recordEvents = false,
            recordBookmarks = false
        };

        public static RecordingConfiguration Insertion => new() {
            recordObjects = true,
            recordGestures = true,
            recordAudio = true,
            recordEvents = true,
            recordBookmarks = true
        };
    }
}