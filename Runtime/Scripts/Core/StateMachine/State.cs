namespace VRRecorder {
    public enum GlobalState {
        Idle,
        Recording,
        RecordingBranchingRecording,
        RecordingVoiceover,
        PresentingReplayUI, // alias paused
        PresentingReplayUIWithoutClip,
        Playing,
        PlayingGuidanceClip,
        PausedGuidanceClip,
        PlayingBranchingRecording,
        PausedBranchingRecording,
        FinishedBranchingRecording
    }
}