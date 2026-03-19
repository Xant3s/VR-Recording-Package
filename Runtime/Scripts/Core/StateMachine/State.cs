namespace VRRecorder {
    public enum GlobalState {
        Idle,
        Recording,
        RecordingInsertion,
        RecordingVoiceover,
        PresentingReplayUI, // alias paused
        PresentingReplayUIWithoutClip,
        Playing,
        PlayingGuidanceClip,
        PausedGuidanceClip,
        PlayingInsertion,
        PausedInsertion
    }
    
    public enum PlaybackState {
        Idle,
        Playing,
        Paused,
        Blocked
    }
}