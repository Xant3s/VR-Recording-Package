using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder.Utils {
    public class RecordingIndicatorUI : MonoBehaviour {
        [SerializeField] private GameObject recordingIndicator;
        [SerializeField] private GameObject audioRecordingRadialProgressBar;
        [SerializeField] private GameObject annotationOutline;
        [SerializeField] private Image touchIndicatorImage;
        [SerializeField] private Sprite touchEnabledSprite;
        [SerializeField] private Sprite touchDisabledSprite;

        
        public void OnStartRecording() {
            recordingIndicator.SetActive(true);
            annotationOutline.SetActive(false);
            touchIndicatorImage.sprite = touchEnabledSprite;
        }

        public void OnStartVoiceoverRecording() {
            recordingIndicator.SetActive(true);
            annotationOutline.SetActive(true);
            touchIndicatorImage.sprite = touchDisabledSprite;
        }

        public void OnStartBranchingRecording() {
            recordingIndicator.SetActive(true);
            annotationOutline.SetActive(true);
            touchIndicatorImage.sprite = touchEnabledSprite;
        }

        public void OnStopRecording() {
            recordingIndicator.SetActive(false);
            annotationOutline.SetActive(false);
        }

        public void OnEnableReplayMode() {
            audioRecordingRadialProgressBar.SetActive(false);
        }

        public void OnDisableReplayMode() {
            audioRecordingRadialProgressBar.SetActive(true);
        }
    }
}