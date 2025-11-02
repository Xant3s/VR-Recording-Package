using UnityEngine.Events;

namespace VRRecorder.Core {
    public interface CanRecord {
        UnityEvent OnStartRecording { get; }
        UnityEvent OnStopRecording { get; }
        UnityEvent OnBlockedStartRecording { get; }
    }
}