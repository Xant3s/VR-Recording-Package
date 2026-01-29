using System.Collections;
using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Utils {
    public class RecordingTest : MonoBehaviour {
        [SerializeField] private float duration = 10f;
        [SerializeField] private bool recordAudio = false;

        [ContextMenu("Start Recording Test")]
        public void StartRecordingTest() {
            StartCoroutine(RecordingRoutine());
        }

        private IEnumerator RecordingRoutine() {
            var stateMachine = GlobalStateMachine.Instance;

            if (stateMachine.State != GlobalState.Idle) {
                Debug.LogWarning($"Cannot start test recording: GlobalStateMachine is in state {stateMachine.State} (expected Idle).");
                yield break;
            }

            Debug.Log($"[RecordingTest] Starting recording (Audio: {recordAudio}, Duration: {duration}s)...");

            if (recordAudio) {
                stateMachine.UserWantsToToggleRecordingAudio();
            } else {
                stateMachine.UserWantsToToggleRecording();
            }

            yield return new WaitForSeconds(duration);

            if (stateMachine.IsRecording) {
                Debug.Log("[RecordingTest] Stopping recording...");
                stateMachine.UserWantsToToggleRecording();
            } else {
                Debug.LogWarning($"[RecordingTest] Recording stopped early? Current state: {stateMachine.State}");
            }
            
            Debug.Log("[RecordingTest] Test finished.");
        }
    }
}
