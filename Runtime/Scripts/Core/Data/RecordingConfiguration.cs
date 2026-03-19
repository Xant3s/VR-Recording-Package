namespace VRRecorder.Core {
    public class RecordingConfiguration {
        public const int framesPerSecond = 30;

        public bool recordObjects = true;
        public bool recordGestures = true;
        public bool recordAudio = false;
        public bool recordEvents = true;
        public bool recordBookmarks = true;

        
        public static RecordingConfiguration Default => new();

        public static RecordingConfiguration Voiceover => new() {
            recordObjects = false,
            recordGestures = true,
            recordAudio = true,
            recordEvents = false,
            recordBookmarks = false
        };

        public static RecordingConfiguration BranchingRecording => new() {
            recordObjects = true,
            recordGestures = true,
            recordAudio = true,
            recordEvents = true,
            recordBookmarks = true
        };
    }
}