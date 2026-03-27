using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Voiceover {
    public class VoiceoverUI : MonoBehaviour {
        [SerializeField] private GameObject annotationPrefab;
        [SerializeField] private GameObject verticalBarPrefab;
        [SerializeField] private GameObject label;
        [SerializeField] private Slider timeSlider;

        internal readonly List<Voiceover> voiceovers = new();
        private readonly List<GameObject> verticalBars = new();
        private float minX;
        private float maxX;
        private CanvasGroup canvasGroup;
        private CanvasGroup labelCanvasGroup;


        private void Awake() {
            var timeSliderRectTransform = timeSlider.GetComponent<RectTransform>();
            var halfSliderWidth = timeSliderRectTransform.rect.width / 2;
            var handleOffset = timeSlider.handleRect != null ? timeSlider.handleRect.rect.width / 2 : 0f;
            minX = timeSliderRectTransform.anchoredPosition.x - halfSliderWidth + handleOffset;
            maxX = timeSliderRectTransform.anchoredPosition.x + halfSliderWidth - handleOffset;

            canvasGroup = GetComponent<CanvasGroup>();
            if(canvasGroup == null) canvasGroup = gameObject.AddComponent<CanvasGroup>();

            if(label) {
                labelCanvasGroup = label.GetComponent<CanvasGroup>();
                if(labelCanvasGroup == null) labelCanvasGroup = label.AddComponent<CanvasGroup>();
            }
        }

        private void Start() {
            if(GlobalStateMachine.Instance) {
                GlobalStateMachine.Instance.OnStateChanged += HandleGlobalStateChanged;
            }
        }

        private void OnDestroy() {
            if(GlobalStateMachine.Instance) {
                GlobalStateMachine.Instance.OnStateChanged -= HandleGlobalStateChanged;
            }
        }

        private void HandleGlobalStateChanged(GlobalState state) {
            var isBranching = GlobalStateMachine.Instance.IsBranchingRecordingLoaded;
            ToggleVisuals(!isBranching);
        }

        private void ToggleVisuals(bool active) {
            var alpha = active ? 1f : 0.3f;
            
            if(canvasGroup) {
                canvasGroup.alpha = alpha;
            }
            if(labelCanvasGroup) {
                labelCanvasGroup.alpha = alpha;
            }
            if(label) label.SetActive(voiceovers.Count > 0);
        }

        public void CreateAnnotations(Metadata metadata) {
            var effectiveClipLength = MetadataUtils.GetEffectiveClipLength(metadata);
            foreach(var voiceoverData in metadata.Voiceovers) {
                var annotationObject = Instantiate(annotationPrefab, transform);

                var normalizedStartTime = voiceoverData.timestamp / effectiveClipLength;
                var normalizedEndTime =
                    (voiceoverData.timestamp + voiceoverData.durationInSeconds) / effectiveClipLength;

                SetAnnotationPosition(annotationObject, normalizedStartTime, normalizedEndTime);

                var voiceover = annotationObject.GetComponent<Voiceover>();
                voiceover.Init(voiceoverData, metadata);
                voiceovers.Add(voiceover);

                AddVerticalBars(voiceover, normalizedStartTime, normalizedEndTime);
            }

            label.SetActive(metadata.Voiceovers.Count > 0);
            
            if(GlobalStateMachine.Instance) {
                ToggleVisuals(!GlobalStateMachine.Instance.IsBranchingRecordingLoaded);
            }
        }

        public void ClearAnnotations() {
            foreach(var voiceover in voiceovers) {
                if(voiceover)
                    Destroy(voiceover.gameObject);
            }

            foreach(var verticalBar in verticalBars) {
                Destroy(verticalBar);
            }

            voiceovers.Clear();
            verticalBars.Clear();
        }

        private void SetAnnotationPosition(GameObject annotationObject, float normalizedStartTime,
            float normalizedEndTime) {
            var minXPos = Mathf.Lerp(minX, maxX, normalizedStartTime);
            var maxXPos = Mathf.Lerp(minX, maxX, normalizedEndTime);
            var rectTransform = annotationObject.GetComponent<RectTransform>();
            var width = maxXPos - minXPos;
            var centerX = minXPos + (width / 2.0f);
            rectTransform.anchoredPosition = new Vector2(centerX, rectTransform.anchoredPosition.y);
            rectTransform.sizeDelta = new Vector2(width, rectTransform.sizeDelta.y);
        }

        private void AddVerticalBars(Voiceover voiceover, float normalizedStartTime, float normalizedEndTime) {
            var startBarObject = Instantiate(verticalBarPrefab, transform);
            var endBarObject = Instantiate(verticalBarPrefab, transform);

            var startBarRectTransform = startBarObject.GetComponent<RectTransform>();
            var endBarRectTransform = endBarObject.GetComponent<RectTransform>();

            var startBarXPosition = Mathf.Lerp(minX, maxX, normalizedStartTime) + startBarRectTransform.rect.width / 2;
            startBarRectTransform.anchoredPosition =
                new Vector2(startBarXPosition, startBarRectTransform.anchoredPosition.y);
            var endBarXPosition = Mathf.Lerp(minX, maxX, normalizedEndTime) - endBarRectTransform.rect.width / 2;
            endBarRectTransform.anchoredPosition = new Vector2(endBarXPosition, endBarRectTransform.anchoredPosition.y);

            startBarObject.transform.SetParent(voiceover.transform);
            endBarObject.transform.SetParent(voiceover.transform);

            verticalBars.Add(startBarObject);
            verticalBars.Add(endBarObject);
        }
    }
}