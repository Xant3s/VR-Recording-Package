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
        private readonly List<GameObject> connectionLines = new();
        private float annotationHeight;
        private float timeSliderHeight;
        private float minX;
        private float maxX;
        private bool boundsInitialized;
        private const float CurveWidth = 30f;


        private void Awake() {
            var timeSliderRectTransform = timeSlider.GetComponent<RectTransform>();
            timeSliderHeight = timeSliderRectTransform.anchoredPosition.y + timeSliderRectTransform.rect.height / 4;

            var annotationRectTransform = annotationPrefab.GetComponent<RectTransform>();
            annotationHeight = annotationRectTransform.anchoredPosition.y - annotationRectTransform.rect.height / 2;
        }

        private void EnsureBoundsInitialized() {
            if(boundsInitialized) return;
            boundsInitialized = true;

            // Use the Handle Slide Area bounds so bezier positions match where the slider handle actually moves.
            var handleSlideArea = timeSlider.handleRect.parent as RectTransform;
            var corners = new Vector3[4];
            handleSlideArea.GetWorldCorners(corners);
            // corners: 0=bottom-left, 1=top-left, 2=top-right, 3=bottom-right
            minX = transform.InverseTransformPoint(corners[0]).x;
            maxX = transform.InverseTransformPoint(corners[2]).x;
        }

        public void CreateAnnotations(Metadata metadata) {
            EnsureBoundsInitialized();
            var effectiveClipLength = MetadataUtils.GetEffectiveClipLength(metadata);
            foreach(var branchingRecordingData in metadata.BranchingRecordings) {
                var annotationObject = Instantiate(annotationPrefab, transform);

                var normalizedStartTime = branchingRecordingData.timestamp / effectiveClipLength;
                var normalizedEndTime = (branchingRecordingData.timestamp + branchingRecordingData.durationInSeconds) /
                                        effectiveClipLength;

                var width = SetAnnotationPosition(normalizedStartTime, normalizedEndTime, annotationObject);

                var collapseAnimator = annotationObject.GetComponentInChildren<CollapseAnimator>();
                collapseAnimator.Init();
                collapseAnimator.expandedWidth = width;
                collapseAnimator.CollapseInstantly();

                var branchingRecording = annotationObject.GetComponent<BranchingRecording>();
                branchingRecording.Init(branchingRecordingData, metadata, this);
                branchingRecordings.Add(branchingRecording);

                CreateConnectionLine(branchingRecording.transform, branchingRecordingData, metadata, Color.white);
            }

            label.SetActive(metadata.BranchingRecordings.Count > 0);
        }

        private float SetAnnotationPosition(float normalizedStartTime, float normalizedEndTime,
            GameObject annotationObject) {
            var minXPos = Mathf.Lerp(minX, maxX, normalizedStartTime) + CurveWidth;
            var trueWidth = Mathf.Lerp(minX, maxX, normalizedEndTime) - Mathf.Lerp(minX, maxX, normalizedStartTime);
            var rectTransform = annotationObject.GetComponent<RectTransform>();
            var width = Mathf.Max(5f, trueWidth - CurveWidth);
            rectTransform.anchoredPosition = new Vector2(minXPos, rectTransform.anchoredPosition.y);
            rectTransform.sizeDelta = new Vector2(width, rectTransform.sizeDelta.y);
            return width;
        }

        public static void TryClearConnectionLine(Transform annotationTransform) {
            if(annotationTransform.childCount == 2) {
                Destroy(annotationTransform.GetChild(0).gameObject);
            }
        }

        public void CreateConnectionLine(Transform annotationTransform, Annotation branchingRecordingData, Metadata metadata, Color color) {
            EnsureBoundsInitialized();
            var effectiveClipLength = MetadataUtils.GetEffectiveClipLength(metadata);
            var normalizedStartTime = branchingRecordingData.timestamp / effectiveClipLength;

            var topX = Mathf.Lerp(minX, maxX, normalizedStartTime);
            var bottomX = topX + CurveWidth;

            var annotationStartPosition = new Vector2(bottomX, annotationHeight);
            var originalAnnotationPosition = new Vector2(topX, timeSliderHeight);

            CreateBezierLine(originalAnnotationPosition, annotationStartPosition, annotationTransform, color);
        }

        private void CreateBezierLine(Vector2 from, Vector2 to, Transform parent, Color color) {
            var lineObject = new GameObject("BezierCurve", typeof(RectTransform), typeof(CanvasRenderer), typeof(UI.UIBezierLine));

            // Convert points to the parent local space because Graphic vertices are in its RectTransform space
            var worldFrom = transform.TransformPoint(from);
            var worldTo = transform.TransformPoint(to);
            Vector2 localFrom = parent.InverseTransformPoint(worldFrom);
            Vector2 localTo = parent.InverseTransformPoint(worldTo);

            var bezierLine = lineObject.GetComponent<UI.UIBezierLine>();
            bezierLine.color = color;
            bezierLine.SetPoints(localFrom, localTo);
            bezierLine.raycastTarget = false;

            connectionLines.Add(lineObject);
            lineObject.transform.SetParent(parent, false);
            lineObject.transform.SetAsFirstSibling();
        }

        public void ClearAnnotations() {
            foreach(var branchingRecording in branchingRecordings) {
                if(branchingRecording)
                    Destroy(branchingRecording.gameObject);
            }

            foreach(var verticalBar in connectionLines) {
                Destroy(verticalBar);
            }

            branchingRecordings.Clear();
            connectionLines.Clear();
        }
    }
}