namespace VRRecorder {
    public enum PlaybackState {
        Idle,
        Playing,
        Paused,
        Blocked
    }

    public enum RecordingState {
        Idle,
        Recording,
        Blocked
    }

    public enum GlobalState {
        Idle,
        Recording,
        RecordingInsertion,
        RecordingCommentary,
        PresentingReplayUI, // alias paused
        PresentingReplayUIWithoutClip,
        Playing,
        PlayingGuidanceClip,
        PausedGuidanceClip,
        PlayingInsertion,
        PausedInsertion
    }
}