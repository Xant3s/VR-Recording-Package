using System.IO;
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
            var fileName = FileUtils.GenerateFileName();
            var folderPath = FileUtils.GetRecordingsPath();
            return Task.Run(() => {
                Directory.CreateDirectory(folderPath);
                var filePath = Path.Combine(folderPath, fileName);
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
