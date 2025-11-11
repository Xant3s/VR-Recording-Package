using UnityEngine;


namespace VRRecorder.Utils {
    public class RecordingSoundsEffects : MonoBehaviour {
        [SerializeField] private AudioClip recordStartSfx;
        [SerializeField] private AudioClip recordStopSfx;
        [SerializeField] private AudioClip blockedSfx;


        public void PlayRecordStartSfx() {
            if(recordStartSfx) {
                AudioSource.PlayClipAtPoint(recordStartSfx, transform.position);
            }
        }

        public void PlayRecordStopSfx() {
            if(recordStopSfx) {
                AudioSource.PlayClipAtPoint(recordStopSfx, transform.position);
            }
        }
        
        public void PlayBlockedSfx() {
            if(blockedSfx) {
                AudioSource.PlayClipAtPoint(blockedSfx, transform.position);
            }
        }
    }
}