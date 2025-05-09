using System.Collections;
using UnityEngine;

namespace VRRecorder.Utils {
    public class CollapseAnimator : MonoBehaviour {
        [SerializeField] private float animationDuration = 0.5f;
        [SerializeField] private float collapsedWidth = 10f;
        
        public bool IsExpanded { get; private set; }
        
        private RectTransform rectTransform;
        private float expandedWidth;
        private Coroutine runningCoroutine;
        
        
        private void Awake() {
            rectTransform = GetComponent<RectTransform>();
        }
        
        private void Start() {
            expandedWidth = rectTransform.sizeDelta.x;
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
            while(elapsedTime < animationDuration) {
                elapsedTime += Time.deltaTime;
                var t = Mathf.Clamp01(elapsedTime / animationDuration);
                rectTransform.sizeDelta = Vector2.Lerp(startSize, targetSize, t);
                yield return null;
            }
            
            rectTransform.sizeDelta = targetSize;
            IsExpanded = !IsExpanded;
            runningCoroutine = null;
        }
    }
}