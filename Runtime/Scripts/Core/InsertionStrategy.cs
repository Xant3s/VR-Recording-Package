namespace VRRecorder.Core {
    public class InsertionStrategy : AppendedRecordingStrategy {
        public override RecordingConfiguration Configuration { get; } = RecordingConfiguration.Insertion;

        public InsertionStrategy(ReplayManager replayManager) : base(replayManager) {
        }

        protected override void ApplyAnnotation(Metadata metadata, Annotation annotation) {
            metadata.insertions.Add(annotation);
        }

        protected override string GetStreamId(Metadata metadata) {
            return $"insertion_{metadata.insertions.Count + 1}";
        }
    }
}