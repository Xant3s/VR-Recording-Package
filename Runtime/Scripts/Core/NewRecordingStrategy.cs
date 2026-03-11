using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class NewRecordingStrategy : IRecordingStrategy {
        public RecordingConfiguration Configuration { get; }

        public NewRecordingStrategy(RecordingConfiguration configuration = null) {
            Configuration = configuration ?? RecordingConfiguration.Default;
        }

        public (string filePath, StreamingRecordingWriter writer) SetupWriter() {
            var filePath = FileUtils.CreateStreamingFilePath();
            var writer = new StreamingRecordingWriter(filePath);
            return (filePath, writer);
        }

        public async Task Finalize(RecordingSession session) {
            if(session.Writer != null) {
                session.Writer.AddMetadata(session.Metadata);
                await session.Writer.DisposeAsync();
            }
        }
    }
}
