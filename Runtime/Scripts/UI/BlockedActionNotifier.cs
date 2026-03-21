using System.Collections;
using TMPro;
using UnityEngine;

namespace VRRecorder.Utils {
    public class BlockedActionNotifier : MonoBehaviour {
        [SerializeField] private TMP_Text blockedActionText;
        [SerializeField] private AudioClip blockedSfx;
        [SerializeField] private float startFadeAfter = 5f;
        [SerializeField] private float fadeEffectDuration = 1f;

        private Coroutine fadeCoroutine;

        public void NotifyBlockedAction() {
            if (blockedActionText == null) return;

            blockedActionText.enabled = true;
            if(fadeCoroutine != null) StopCoroutine(fadeCoroutine);

            var color = blockedActionText.color;
            color.a = 1f;
            blockedActionText.color = color;

            if (blockedSfx != null) {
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
                color.a = Mathf.Lerp(1f, 0f, elapsed / fadeEffectDuration);
                blockedActionText.color = color;
                yield return null;
            }

            color.a = 0f;
            blockedActionText.color = color;
            blockedActionText.enabled = false;
        }
    }
}
