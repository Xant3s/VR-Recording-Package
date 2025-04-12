using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;

namespace VRRecorder.Commentary {
    public class CommentaryUI : MonoBehaviour {
        [SerializeField] private GameObject annotationPrefab;
        [SerializeField] private GameObject verticalBarPrefab;
        [SerializeField] private Slider timeSlider;
        private readonly List<Commentary> commentaries = new();
        private readonly List<GameObject> verticalBars = new();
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
                commentaries.Add(annotationObject.GetComponent<Commentary>());
                
                var startBarObject = Instantiate(verticalBarPrefab, transform);
                var endBarObject = Instantiate(verticalBarPrefab, transform);
                var startBarRectTransform = startBarObject.GetComponent<RectTransform>();
                var endBarRectTransform = endBarObject.GetComponent<RectTransform>();
                var startBarXPosition = Mathf.Lerp(minX, maxX, normalizedStartTime) + startBarRectTransform.rect.width / 2;
                startBarRectTransform.anchoredPosition = new Vector2(startBarXPosition, startBarRectTransform.anchoredPosition.y);
                var endBarXPosition = Mathf.Lerp(minX, maxX, normalizedEndTime) - endBarRectTransform.rect.width / 2;
                endBarRectTransform.anchoredPosition = new Vector2(endBarXPosition, endBarRectTransform.anchoredPosition.y);
                verticalBars.Add(startBarObject);
                verticalBars.Add(endBarObject);
            }
        }

        public void ClearAnnotations() {
            foreach(var commentary in commentaries) {
                Destroy(commentary.gameObject);
            }
            foreach(var verticalBar in verticalBars) {
                Destroy(verticalBar);
            }
            commentaries.Clear();
            verticalBars.Clear();
        }

        public void ToggleDeleteMode() {
            foreach(var commentary in commentaries) {
                commentary.ToggleDeleteButtonVisibility();
            }
        }
    }
}