namespace VRRecorder.Core {
    public class ReplayConfiguration {
        public bool replayObjects = true;
        public bool replayGestures = true;
        public bool replayAudio = true;
        public bool replayEvents = true;
        public bool replayBookmarks = true;
        public bool replayVoiceover = true;
        public bool replayBranchingRecordingGestures = false;


        public static ReplayConfiguration DefaultConfiguration() => new();


        public static ReplayConfiguration BranchingRecordingConfiguration() => new() {
            replayObjects = true,
            replayGestures = false,
            replayAudio = true,
            replayEvents = true,
            replayBookmarks = true,
            replayVoiceover = false,
            replayBranchingRecordingGestures = true
        };
    }
}