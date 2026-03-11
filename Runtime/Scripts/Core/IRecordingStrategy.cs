using System.Threading.Tasks;
using VRRecorder.Binary;

namespace VRRecorder.Core {
    public interface IRecordingStrategy {
        RecordingConfiguration Configuration { get; }
        
        (string filePath, StreamingRecordingWriter writer) SetupWriter();
        
        Task Finalize(RecordingSession session);
    }
}
