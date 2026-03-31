using System.Threading.Tasks;
using VRRecorder.Binary;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class NewRecordingStrategy : IRecordingStrategy {
        public RecordingConfiguration Configuration { get; }

        public NewRecordingStrategy(RecordingConfiguration configuration = null) {
            Configuration = configuration ?? RecordingConfiguration.Default;
        }

        public Task<StreamingRecordingWriter> SetupWriterAsync() {
            var filePath = FileUtils.CreateStreamingFilePath();
            return Task.Run(() => {
                var writer = new StreamingRecordingWriter(filePath);
                return writer;
            });
        }

        public async Task Finalize(RecordingSession session) {
            if(session.Writer != null) {
                session.Writer.AddMetadata(session.Metadata);
                await session.Writer.DisposeAsync();
            }
        }
    }
}
