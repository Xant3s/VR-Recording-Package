using VRRecorder.Binary;

namespace VRRecorder.Core {
    public interface IRecordingStrategy {
        RecordingConfiguration Configuration { get; }
        
        (string filePath, StreamingRecordingWriter writer) SetupWriter();
        
        void Finalize(RecordingSession session);
    }
}
