namespace VRRecorder.Core {
    public class ReplayConfiguration {
        public bool replayObjects = true;
        public bool replayGestures = true;
        public bool replayAudio = true;
        public bool replayEvents = true;
        public bool replayBookmarks = true;
        public bool replayCommentaryGestures = false;
        public bool replayCommentaryAudio = false;
        public bool replayInsertionGestures = false;


        public static ReplayConfiguration DefaultConfiguration() => new();

        public static ReplayConfiguration CommentaryConfiguration() => new() {
            replayObjects = true,
            replayGestures = true,
            replayAudio = false,
            replayEvents = true,
            replayBookmarks = true,
            replayCommentaryGestures = true,
            replayCommentaryAudio = true,
            replayInsertionGestures = false
        };

        public static ReplayConfiguration InsertionConfiguration() => new() {
            replayObjects = true,
            replayGestures = false,
            replayAudio = true,
            replayEvents = true,
            replayBookmarks = true,
            replayCommentaryGestures = false,
            replayCommentaryAudio = false,
            replayInsertionGestures = true
        };
    }
}