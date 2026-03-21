using System.Collections;
using TMPro;
using UnityEngine;

namespace VRRecorder.Utils {
    public class BlockedActionNotifier : MonoBehaviour {
        [SerializeField] private TMP_Text blockedActionText;
        [SerializeField] private CanvasGroup backgroundCanvasGroup;
        [SerializeField] private AudioClip blockedSfx;
        [SerializeField] private float startFadeAfter = 5f;
        [SerializeField] private float fadeEffectDuration = 1f;

        private Coroutine fadeCoroutine;

        public void NotifyBlockedAction(string message) {
            if(blockedActionText == null) return;

            blockedActionText.text = message;

            if(backgroundCanvasGroup != null) {
                backgroundCanvasGroup.alpha = 1f;
                backgroundCanvasGroup.gameObject.SetActive(true);
            }

            if(fadeCoroutine != null) StopCoroutine(fadeCoroutine);

            var color = blockedActionText.color;
            color.a = 1f;
            blockedActionText.color = color;

            if(blockedSfx != null) {
                AudioSource.PlayClipAtPoint(blockedSfx, transform.position);
            }

            fadeCoroutine = StartCoroutine(FadeOutBlockedActionText());
        }

        private IEnumerator FadeOutBlockedActionText() {
            var elapsed = 0f;
            var color = blockedActionText.color;

            yield return new WaitForSeconds(startFadeAfter);

            while(elapsed < fadeEffectDuration) {
                elapsed += Time.deltaTime;
                var alpha = Mathf.Lerp(1f, 0f, elapsed / fadeEffectDuration);

                color.a = alpha;
                blockedActionText.color = color;

                if(backgroundCanvasGroup != null) {
                    backgroundCanvasGroup.alpha = alpha;
                }

                yield return null;
            }

            color.a = 0f;
            blockedActionText.color = color;

            if(backgroundCanvasGroup != null) {
                backgroundCanvasGroup.alpha = 0f;
                backgroundCanvasGroup.gameObject.SetActive(false);
            }
        }
    }
}