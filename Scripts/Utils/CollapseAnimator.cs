using System;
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
            var originalAnchoredPosition = rectTransform.anchoredPosition;
            var originalPivot = rectTransform.pivot;
            var currentWidth = rectTransform.sizeDelta.x; 
            var leftEdgeAnchoredX = originalAnchoredPosition.x - (originalPivot.x * currentWidth);
            rectTransform.pivot = new Vector2(0, originalPivot.y);
            
            // Apply the new anchoredPosition.
            // Since pivot.x is now 0, anchoredPosition.x will directly correspond to the
            // anchored position of the left edge. We set it to the value calculated above
            // to keep the left edge visually stationary during this setup.
            rectTransform.anchoredPosition = new Vector2(leftEdgeAnchoredX, originalAnchoredPosition.y);
        }

        public void ExpandInstantly() {
            if(!rectTransform) rectTransform = GetComponent<RectTransform>();
            rectTransform.sizeDelta = new Vector2(expandedWidth, rectTransform.sizeDelta.y);
            IsExpanded = true;
        }

        public void CollapseInstantly() {
            if(!rectTransform) rectTransform = GetComponent<RectTransform>();
            rectTransform.sizeDelta = new Vector2(collapsedWidth, rectTransform.sizeDelta.y);
            IsExpanded = false;
        }

        public void Toggle(Action callback = null) {
            if(runningCoroutine != null) StopCoroutine(runningCoroutine);
            var targetWidth = IsExpanded ? collapsedWidth : expandedWidth;
            runningCoroutine = StartCoroutine(AnimateWidth(targetWidth, callback));
        }

        private IEnumerator AnimateWidth(float targetWidth, Action callback = null) {
            var elapsedTime = 0f;
            var startSize = rectTransform.sizeDelta;
            var targetSize = new Vector2(targetWidth, rectTransform.sizeDelta.y);
            while(elapsedTime < animationDuration) {
                elapsedTime += Time.deltaTime;
                var t = Mathf.Clamp01(elapsedTime / animationDuration);
                rectTransform.sizeDelta = Vector2.Lerp(startSize, targetSize, t);
                yield return null;
            }
            
            rectTransform.sizeDelta = targetSize;
            IsExpanded = !IsExpanded;
            runningCoroutine = null;
            callback?.Invoke();
        }
    }
}