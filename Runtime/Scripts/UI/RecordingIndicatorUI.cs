using System.Collections;
using TMPro;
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
        [SerializeField] private TMP_Text blockedRecordingText;
        [SerializeField] private float startFadeAfter = 5f;
        [SerializeField] private float fadeEffectDuration = 1f;

        private Coroutine fadeCoroutine;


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

        public void OnBlockRecording() {
            blockedRecordingText.enabled = true;
            if(fadeCoroutine != null) StopCoroutine(fadeCoroutine);

            var color = blockedRecordingText.color;
            color.a = 1f;
            blockedRecordingText.color = color;

            fadeCoroutine = StartCoroutine(FadeOutBlockedRecordingText());
        }


        private IEnumerator FadeOutBlockedRecordingText() {
            var elapsed = 0f;
            var color = blockedRecordingText.color;

            yield return new WaitForSeconds(startFadeAfter);

            while(elapsed < fadeEffectDuration) {
                elapsed += Time.deltaTime;
                color.a = Mathf.Lerp(1f, 0f, elapsed / fadeEffectDuration);
                blockedRecordingText.color = color;
                yield return null;
            }

            color.a = 0f;
            blockedRecordingText.color = color;
            blockedRecordingText.enabled = false;
        }
    }
}