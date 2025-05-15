using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Insertion {
    public class InsertionUI : MonoBehaviour {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private GameObject annotationPrefab;
        [SerializeField] private GameObject verticalBarPrefab;
        [SerializeField] private GameObject label;
        [SerializeField] private Slider originalTimeSlider;
        
        public readonly List<Insertion> insertions = new();
        private readonly List<GameObject> diagonalBars = new();
        private RectTransform originalTimeSliderRectTransform;
        private float annotationHeight;
        private float originalTimeSliderHeight;
        private float minX;
        private float maxX;
        
        
        private void Awake() {
            originalTimeSliderRectTransform = originalTimeSlider.GetComponent<RectTransform>();
            originalTimeSliderHeight = originalTimeSliderRectTransform.anchoredPosition.y + originalTimeSliderRectTransform.rect.height / 4;
            minX = originalTimeSliderRectTransform.anchoredPosition.x - originalTimeSliderRectTransform.rect.width / 2;
            maxX = originalTimeSliderRectTransform.anchoredPosition.x + originalTimeSliderRectTransform.rect.width / 2;
            var annotationRectTransform = annotationPrefab.GetComponent<RectTransform>();
            annotationHeight = annotationRectTransform.anchoredPosition.y - annotationRectTransform.rect.height / 2;
        }
        
        public void CreateAnnotations(MotionData motionData) {
            foreach(var insertionData in motionData.insertions) {
                var normalizedStartTime = insertionData.timestamp / motionData.clipLengthInSeconds;
                var normalizedEndTime = (insertionData.timestamp + insertionData.durationInSeconds) / motionData.clipLengthInSeconds;
                var annotationObject = Instantiate(annotationPrefab, transform);
                var minXPos = Mathf.Lerp(minX, maxX, normalizedStartTime);
                var maxXPos = Mathf.Lerp(minX, maxX, normalizedEndTime);
                var rectTransform = annotationObject.GetComponent<RectTransform>();
                var width = maxXPos - minXPos;
                rectTransform.anchoredPosition = new Vector2(minXPos, rectTransform.anchoredPosition.y);
                rectTransform.sizeDelta = new Vector2(width, rectTransform.sizeDelta.y);
                var collapseAnimator = annotationObject.GetComponentInChildren<CollapseAnimator>();
                collapseAnimator.Init();
                collapseAnimator.expandedWidth = width;
                collapseAnimator.CollapseInstantly();
                var insertion = annotationObject.GetComponent<Insertion>();
                insertion.Init(insertionData, motionData, this);
                insertions.Add(insertion);
                CreateDiagonalLines(insertion.transform, insertionData, motionData, collapseAnimator.collapsedWidth);
            }
            label.SetActive(motionData.insertions.Count > 0);
        }

        public void TryClearDiagonalLines(Transform annotationTransform) {
            if(annotationTransform.childCount == 3) {
                Destroy(annotationTransform.GetChild(1).gameObject);
                Destroy(annotationTransform.GetChild(0).gameObject);
            }
        }

        public void CreateDiagonalLines(Transform annotationTransform, Core.Commentary insertionData, MotionData motionData, float collapsedWidth = -1) {
            var normalizedStartTime = insertionData.timestamp / motionData.clipLengthInSeconds;
            var normalizedEndTime = (insertionData.timestamp + insertionData.durationInSeconds) / motionData.clipLengthInSeconds;
            
            var annotationStartPosition = new Vector2(Mathf.Lerp(minX, maxX, normalizedStartTime), annotationHeight);
            var annotationEndPosition = new Vector2(Mathf.Lerp(minX, maxX, normalizedEndTime), annotationHeight);
            var originalAnnotationPosition = new Vector2(Mathf.Lerp(minX, maxX, normalizedStartTime), originalTimeSliderHeight);

            if(!Mathf.Approximately(collapsedWidth, -1)) {
                annotationEndPosition.x = annotationStartPosition.x + collapsedWidth;
            }
                
            CreateDiagonalLine(annotationStartPosition, originalAnnotationPosition, annotationTransform);
            CreateDiagonalLine(annotationEndPosition, originalAnnotationPosition, annotationTransform);
        }
        
        private void CreateDiagonalLine(Vector2 from, Vector2 to, Transform parent) {
            var barObject = Instantiate(verticalBarPrefab, transform);
            var barRectTransform = barObject.GetComponent<RectTransform>();

            var direction = to - from;
            var length = direction.magnitude;

            // Set the size (length and thickness)
            // Assumes the prefab is oriented vertically (width is thickness, height is length)
            barRectTransform.sizeDelta = new Vector2(barRectTransform.sizeDelta.x, length);
            barRectTransform.anchoredPosition = from + direction / 2.0f;
            
            var angleInDegrees = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            angleInDegrees += 90;
            barRectTransform.localEulerAngles = new Vector3(0, 0, angleInDegrees);

            diagonalBars.Add(barObject);
            barObject.transform.SetParent(parent);
            barObject.transform.SetAsFirstSibling();
        }
        
        public void ClearAnnotations() {
            foreach(var commentary in insertions) {
                Destroy(commentary.gameObject);
            }
            foreach(var verticalBar in diagonalBars) {
                Destroy(verticalBar);
            }
            insertions.Clear();
            diagonalBars.Clear();
        }
    }
}