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
        PresentingReplayUI,
        Playing,
        PlayingGuidanceRecording
    }
}