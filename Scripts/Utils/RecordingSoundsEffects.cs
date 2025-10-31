using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Utils {
    public class RecordingSoundsEffects : MonoBehaviour {
        [SerializeField] private MonoBehaviour[] recorders;
        [SerializeField] private AudioClip recordStartSfx;
        [SerializeField] private AudioClip recordStopSfx;


        private void Awake() {
            foreach(var recorder in recorders) {
                if(recorder is CanRecord canRecord) {
                    canRecord.OnStartRecording.AddListener(PlayRecordStartSfx);
                    canRecord.OnStopRecording.AddListener(PlayRecordStopSfx);
                }
            }
        }

        private void OnDestroy() {
            foreach(var recorder in recorders) {
                if(recorder is CanRecord canRecord) {
                    canRecord.OnStartRecording.RemoveListener(PlayRecordStartSfx);
                    canRecord.OnStopRecording.RemoveListener(PlayRecordStopSfx);
                }
            }
        }

        private void PlayRecordStartSfx() {
            if(recordStartSfx) {
                AudioSource.PlayClipAtPoint(recordStartSfx, transform.position);
            }
        }

        private void PlayRecordStopSfx() {
            if(recordStopSfx) {
                AudioSource.PlayClipAtPoint(recordStopSfx, transform.position);
            }
        }
    }
}