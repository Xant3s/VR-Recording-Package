using System.Threading.Tasks;
using UnityEngine;
using VRRecorder.Binary;

namespace VRRecorder.Core {
    public abstract class Recorder : MonoBehaviour {
        public virtual void StartRecording(Metadata metadata) {
        }

        /// <summary>
        /// Start recording with streaming support. Default forwards to non-streaming overload.
        /// </summary>
        public virtual void StartRecording(Metadata metadata, StreamingRecordingWriter writer) {
            StartRecording(metadata);
        }

        public virtual void RecordFrame(Metadata metadata, ref Frame frame, float timestamp) {
        }

        public virtual Task StopRecording(Metadata metadata) {
            return Task.CompletedTask;
        }
    }
}