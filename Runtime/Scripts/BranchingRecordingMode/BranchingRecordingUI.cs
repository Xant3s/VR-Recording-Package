using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.BranchingRecording {
    public class BranchingRecordingUI : MonoBehaviour {
        [SerializeField] private GameObject annotationPrefab;
        [SerializeField] private GameObject verticalBarPrefab;
        [SerializeField] private GameObject label;
        [SerializeField] private Slider timeSlider;

        public readonly List<BranchingRecording> branchingRecordings = new();
        private readonly List<GameObject> diagonalBars = new();
        private float annotationHeight;
        private float timeSliderHeight;
        private float minX;
        private float maxX;


        private void Awake() {
            var timeSliderRectTransform = timeSlider.GetComponent<RectTransform>();
            timeSliderHeight = timeSliderRectTransform.anchoredPosition.y + timeSliderRectTransform.rect.height / 4;

            minX = timeSliderRectTransform.anchoredPosition.x - timeSliderRectTransform.rect.width / 2;
            maxX = timeSliderRectTransform.anchoredPosition.x + timeSliderRectTransform.rect.width / 2;

            var annotationRectTransform = annotationPrefab.GetComponent<RectTransform>();
            annotationHeight = annotationRectTransform.anchoredPosition.y - annotationRectTransform.rect.height / 2;
        }

        public void CreateAnnotations(Metadata metadata) {
            foreach(var branchingRecordingData in metadata.BranchingRecordings) {
                var annotationObject = Instantiate(annotationPrefab, transform);

                var normalizedStartTime = branchingRecordingData.timestamp / metadata.clipLengthInSeconds;
                var normalizedEndTime = (branchingRecordingData.timestamp + branchingRecordingData.durationInSeconds) /
                                        metadata.clipLengthInSeconds;

                var width = SetAnnotationPosition(normalizedStartTime, normalizedEndTime, annotationObject);

                var collapseAnimator = annotationObject.GetComponentInChildren<CollapseAnimator>();
                collapseAnimator.Init();
                collapseAnimator.expandedWidth = width;
                collapseAnimator.CollapseInstantly();

                var branchingRecording = annotationObject.GetComponent<BranchingRecording>();
                branchingRecording.Init(branchingRecordingData, metadata, this);
                branchingRecordings.Add(branchingRecording);

                CreateDiagonalLines(branchingRecording.transform, branchingRecordingData, metadata, collapseAnimator.collapsedWidth);
            }

            label.SetActive(metadata.BranchingRecordings.Count > 0);
        }

        private float SetAnnotationPosition(float normalizedStartTime, float normalizedEndTime,
            GameObject annotationObject) {
            var minXPos = Mathf.Lerp(minX, maxX, normalizedStartTime);
            var maxXPos = Mathf.Lerp(minX, maxX, normalizedEndTime);
            var rectTransform = annotationObject.GetComponent<RectTransform>();
            var width = maxXPos - minXPos;
            rectTransform.anchoredPosition = new Vector2(minXPos, rectTransform.anchoredPosition.y);
            rectTransform.sizeDelta = new Vector2(width, rectTransform.sizeDelta.y);
            return width;
        }

        public void TryClearDiagonalLines(Transform annotationTransform) {
            if(annotationTransform.childCount == 3) {
                Destroy(annotationTransform.GetChild(1).gameObject);
                Destroy(annotationTransform.GetChild(0).gameObject);
            }
        }

        public void CreateDiagonalLines(Transform annotationTransform, Annotation branchingRecordingData, Metadata metadata,
            float collapsedWidth = -1) {
            var normalizedStartTime = branchingRecordingData.timestamp / metadata.clipLengthInSeconds;
            var normalizedEndTime = (branchingRecordingData.timestamp + branchingRecordingData.durationInSeconds) /
                                    metadata.clipLengthInSeconds;

            var annotationStartPosition = new Vector2(Mathf.Lerp(minX, maxX, normalizedStartTime), annotationHeight);
            var annotationEndPosition = new Vector2(Mathf.Lerp(minX, maxX, normalizedEndTime), annotationHeight);
            var originalAnnotationPosition = new Vector2(Mathf.Lerp(minX, maxX, normalizedStartTime), timeSliderHeight);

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
            foreach(var branchingRecording in branchingRecordings) {
                if(branchingRecording)
                    Destroy(branchingRecording.gameObject);
            }

            foreach(var verticalBar in diagonalBars) {
                Destroy(verticalBar);
            }

            branchingRecordings.Clear();
            diagonalBars.Clear();
        }
    }
}