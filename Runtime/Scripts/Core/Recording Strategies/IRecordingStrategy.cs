using System.Threading.Tasks;
using VRRecorder.Binary;

namespace VRRecorder.Core {
    public interface IRecordingStrategy {
        RecordingConfiguration Configuration { get; }
        
        StreamingRecordingWriter SetupWriter();
        
        Task Finalize(RecordingSession session);
    }
}
