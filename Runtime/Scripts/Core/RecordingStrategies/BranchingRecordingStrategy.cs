namespace VRRecorder.Core {
    public class BranchingRecordingStrategy : AppendedRecordingStrategy {
        public override RecordingConfiguration Configuration { get; } = RecordingConfiguration.BranchingRecording;

        public BranchingRecordingStrategy(ReplayManager replayManager) : base(replayManager) {
        }

        protected override void ApplyAnnotation(Metadata metadata, Annotation annotation) {
            metadata.BranchingRecordings.Add(annotation);
        }
    }
}