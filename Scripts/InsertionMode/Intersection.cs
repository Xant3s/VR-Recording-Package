using System;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Intersection {
    public class Intersection : MonoBehaviour {
        [SerializeField] private Slider timeSlider;
        [SerializeField] private Button deleteButton;
        [SerializeField] private Outline outline;
        
        [HideInInspector] public float timestamp;

        private ReplayManager replayManager;
        private IntersectionReplay intersectionReplay;
        private MotionData motionData;
        private Action deleteAnnotationFunction;

        
        
        private void Awake() {
            replayManager = FindObjectOfType<ReplayManager>();
            intersectionReplay = FindObjectOfType<IntersectionReplay>();
            var replayUI = FindObjectOfType<ReplayUI>();
            timeSlider.onValueChanged.AddListener(newValue => {
                if(intersectionReplay.GetMotionData() != motionData) intersectionReplay.SetMotionData(motionData);
                intersectionReplay.JumpToTime(newValue); 
            });
            timeSlider?.GetComponent<PointerUpHandler>()?.onPointerUp.AddListener(() => {
                if(intersectionReplay.GetMotionData() != motionData) intersectionReplay.SetMotionData(motionData);
                replayManager.SetIntersectionAsActiveTrack(timestamp);
                replayUI.timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
            });
        }
        
        private void Start() {
            var rectTransform = GetComponent<RectTransform>();
            var deleteButtonRectTransform = deleteButton.GetComponent<RectTransform>();
            deleteButtonRectTransform.anchoredPosition = new Vector2(rectTransform.rect.width / 2, deleteButtonRectTransform.anchoredPosition.y);

            deleteButton.onClick.AddListener(() => {
                deleteAnnotationFunction?.Invoke();
                Destroy(gameObject);
            });
            
            replayManager = FindObjectOfType<ReplayManager>();
            replayManager.OnSelectionChanged.AddListener(() => {
                if(replayManager.Selection != gameObject) outline.enabled = false;
            });
            var pointerUpHandler = GetComponentInChildren<PointerUpHandler>();
            pointerUpHandler?.onPointerUp.AddListener(Select);
        }

        private void Update() {
            timeSlider.SetValueWithoutNotify(intersectionReplay.NormalizedReplayTime);
        }

        public void SetMotionData(MotionData motionData) {
            this.motionData = motionData;
        }
        
        public void Select() {
            replayManager.Selection = gameObject;
            outline.enabled = true;
        }
        
        public void SetDeleteFunction(Action deleteFunction) {
            deleteAnnotationFunction = deleteFunction;
        }
        
        public void ToggleDeleteButtonVisibility() {
            deleteButton.gameObject.SetActive(!deleteButton.gameObject.activeSelf);
        }
    }
}