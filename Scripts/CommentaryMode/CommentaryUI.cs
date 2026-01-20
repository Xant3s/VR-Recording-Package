using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Commentary {
    public class CommentaryUI : MonoBehaviour {
        [SerializeField] private GameObject annotationPrefab;
        [SerializeField] private GameObject verticalBarPrefab;
        [SerializeField] private GameObject label;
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
            var effectiveClipLength = MotionDataUtils.GetEffectiveClipLength(motionData);
            foreach(var commentaryData in motionData.commentaries) {
                var annotationObject = Instantiate(annotationPrefab, transform);
                
                var normalizedStartTime = commentaryData.timestamp / effectiveClipLength;
                var normalizedEndTime = (commentaryData.timestamp + commentaryData.durationInSeconds) / effectiveClipLength;
                
                SetAnnotationPosition(annotationObject, normalizedStartTime, normalizedEndTime);

                var commentary = annotationObject.GetComponent<Commentary>();
                commentary.Init(commentaryData, motionData);
                commentaries.Add(commentary);
                
                AddVerticalBars(commentary, normalizedStartTime, normalizedEndTime);
            }
            
            label.SetActive(motionData.commentaries.Count > 0);
        }
        
        public void ClearAnnotations() {
            foreach(var commentary in commentaries) {
                if(commentary)
                    Destroy(commentary.gameObject);
            }
            foreach(var verticalBar in verticalBars) {
                Destroy(verticalBar);
            }
            commentaries.Clear();
            verticalBars.Clear();
        }
        
        private void SetAnnotationPosition(GameObject annotationObject, float normalizedStartTime, float normalizedEndTime) {
            var minXPos = Mathf.Lerp(minX, maxX, normalizedStartTime);
            var maxXPos = Mathf.Lerp(minX, maxX, normalizedEndTime);
            var rectTransform = annotationObject.GetComponent<RectTransform>();
            var width = maxXPos - minXPos;
            var centerX = minXPos + (width / 2.0f);
            rectTransform.anchoredPosition = new Vector2(centerX, rectTransform.anchoredPosition.y);
            rectTransform.sizeDelta = new Vector2(width, rectTransform.sizeDelta.y);
        }

        private void AddVerticalBars(Commentary commentary, float normalizedStartTime, float normalizedEndTime) {
            var startBarObject = Instantiate(verticalBarPrefab, transform);
            var endBarObject = Instantiate(verticalBarPrefab, transform);
            
            var startBarRectTransform = startBarObject.GetComponent<RectTransform>();
            var endBarRectTransform = endBarObject.GetComponent<RectTransform>();
            
            var startBarXPosition = Mathf.Lerp(minX, maxX, normalizedStartTime) + startBarRectTransform.rect.width / 2;
            startBarRectTransform.anchoredPosition = new Vector2(startBarXPosition, startBarRectTransform.anchoredPosition.y);
            var endBarXPosition = Mathf.Lerp(minX, maxX, normalizedEndTime) - endBarRectTransform.rect.width / 2;
            endBarRectTransform.anchoredPosition = new Vector2(endBarXPosition, endBarRectTransform.anchoredPosition.y);
            
            startBarObject.transform.SetParent(commentary.transform);
            endBarObject.transform.SetParent(commentary.transform);
            
            verticalBars.Add(startBarObject);
            verticalBars.Add(endBarObject);
        }
    }
}