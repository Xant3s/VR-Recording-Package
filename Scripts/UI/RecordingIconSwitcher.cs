using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder.Utils {
    public class RecordingIconSwitcher : MonoBehaviour {
        [SerializeField] private Image targetImage;
        [SerializeField] private Sprite startRecordingSprite;
        [SerializeField] private Sprite stopRecordingSprite;


        public void SetIsRecording(bool isRecording) {
            targetImage.sprite = isRecording ? stopRecordingSprite : startRecordingSprite;
        }
    }
}