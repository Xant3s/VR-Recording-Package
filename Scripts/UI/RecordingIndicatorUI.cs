using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder.Utils {
    public class RecordingIndicatorUI : MonoBehaviour {
        [SerializeField] private GameObject recordingIndicator;
        [SerializeField] private GameObject audioRecordingRadialProgressBar;
        [SerializeField] private Image touchIndicatorImage;
        [SerializeField] private Sprite touchEnabledSprite;
        [SerializeField] private Sprite touchDisabledSprite;
        [SerializeField] private TMP_Text blockedRecordingText;


        public void OnStartRecording() {
            recordingIndicator.SetActive(true);
            touchIndicatorImage.sprite = touchEnabledSprite;
        }
        
        public void OnStartCommentaryRecording() {
            recordingIndicator.SetActive(true);
            touchIndicatorImage.sprite = touchDisabledSprite;
        }

        public void OnStopRecording() {
            recordingIndicator.SetActive(false);
        }

        public void OnEnableReplayMode() {
            audioRecordingRadialProgressBar.SetActive(false);
        }

        public void OnDisableReplayMode() {
            audioRecordingRadialProgressBar.SetActive(true);
        }

        public void OnBlockRecording() {
            blockedRecordingText.gameObject.SetActive(true);
        }
    }
}