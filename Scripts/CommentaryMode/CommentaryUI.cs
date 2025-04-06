using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.SimpleRecording;

namespace VRRecorder {
    public class CommentaryUI : MonoBehaviour {
        [SerializeField] private GameObject annotationPrefab;
        [SerializeField] private Slider timeSlider;
        private readonly List<GameObject> annotations = new();
        private float minX;
        private float maxX;
        
        
        private void Awake() {
            var timeSliderRectTransform = timeSlider.GetComponent<RectTransform>();
            minX = timeSliderRectTransform.anchoredPosition.x - timeSliderRectTransform.rect.width / 2;
            maxX = timeSliderRectTransform.anchoredPosition.x + timeSliderRectTransform.rect.width / 2;
        }
        
        public void CreateAnnotations(MotionData motionData) {
            foreach(var commentary in motionData.commentaries) {
                var normalizedStartTime = commentary.timestamp / motionData.clipLengthInSeconds;
                var normalizedEndTime = (commentary.timestamp + commentary.durationInSeconds) / motionData.clipLengthInSeconds;
                var annotationObject = Instantiate(annotationPrefab, transform);
                var minXPos = Mathf.Lerp(minX, maxX, normalizedStartTime);
                var maxXPos = Mathf.Lerp(minX, maxX, normalizedEndTime);
                var rectTransform = annotationObject.GetComponent<RectTransform>();
                var width = maxXPos - minXPos;
                var centerX = minXPos + (width / 2.0f);
                rectTransform.anchoredPosition = new Vector2(centerX, rectTransform.anchoredPosition.y);
                rectTransform.sizeDelta = new Vector2(width, rectTransform.sizeDelta.y);
                annotations.Add(annotationObject);
            }
        }

        public void ClearAnnotations() {
            foreach(var annotationObject in annotations) {
                Destroy(annotationObject);
            }
            annotations.Clear();
        }
    }
}