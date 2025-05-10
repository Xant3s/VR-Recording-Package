using System.Collections;
using UnityEngine;

namespace VRRecorder.Utils {
    public class CollapseAnimator : MonoBehaviour {
        public float animationDuration = 0.5f;
        public float collapsedWidth = 10f;
        public float expandedWidth = 50f;

        public bool IsExpanded { get; private set; }
        
        private RectTransform rectTransform;
        private Coroutine runningCoroutine;
        
        
        private void Awake() {
            rectTransform = GetComponent<RectTransform>();
        }

        public void ExpandInstantly() {
            rectTransform.sizeDelta = new Vector2(expandedWidth, rectTransform.sizeDelta.y);
            IsExpanded = true;
        }

        public void CollapseInstantly() {
            rectTransform.sizeDelta = new Vector2(collapsedWidth, rectTransform.sizeDelta.y);
            IsExpanded = false;
        }

        public void Toggle() {
            if(runningCoroutine != null) StopCoroutine(runningCoroutine);
            var targetWidth = IsExpanded ? collapsedWidth : expandedWidth;
            runningCoroutine = StartCoroutine(AnimateWidth(targetWidth));
        }

        private IEnumerator AnimateWidth(float targetWidth) {
            var elapsedTime = 0f;
            var startSize = rectTransform.sizeDelta;
            var targetSize = new Vector2(targetWidth, rectTransform.sizeDelta.y);
            Debug.Log("start");
            while(elapsedTime < animationDuration) {
                elapsedTime += Time.deltaTime;
                var t = Mathf.Clamp01(elapsedTime / animationDuration);
                rectTransform.sizeDelta = Vector2.Lerp(startSize, targetSize, t);
                yield return null;
            }
            
            rectTransform.sizeDelta = targetSize;
            Debug.Log("done " + targetWidth);
            IsExpanded = !IsExpanded;
            runningCoroutine = null;
        }
    }
}