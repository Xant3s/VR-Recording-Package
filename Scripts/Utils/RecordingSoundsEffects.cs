using UnityEngine;
using VRRecorder.Core;

namespace VRRecorder.Utils {
    [RequireComponent(typeof(RecordManager))]
    public class RecordingSoundsEffects : MonoBehaviour {
        public AudioClip recordStartSfx;
        public AudioClip recordStopSfx;

        private RecordManager recordManager;


        private void Awake() {
            recordManager = FindObjectOfType<RecordManager>();
            recordManager.OnStartRecording.AddListener(PlayRecordStartSfx);
            recordManager.OnStopRecording.AddListener(PlayRecordStopSfx);
        }

        private void OnDestroy() {
            recordManager.OnStartRecording.RemoveListener(PlayRecordStartSfx);
            recordManager.OnStopRecording.RemoveListener(PlayRecordStopSfx);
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