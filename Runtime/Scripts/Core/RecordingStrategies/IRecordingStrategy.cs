using System.Threading.Tasks;
using VRRecorder.Binary;

namespace VRRecorder.Core {
    public interface IRecordingStrategy {
        RecordingConfiguration Configuration { get; }
        
        Task<StreamingRecordingWriter> SetupWriterAsync();
        
        Task Finalize(RecordingSession session);
    }
}
