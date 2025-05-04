using System;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Intersection {
    public class Intersection : MonoBehaviour {
        [SerializeField] private Slider timeSlider;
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
            replayManager = FindObjectOfType<ReplayManager>();
            replayManager.OnSelectionChanged.AddListener(DisableOutline);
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

        public void Delete() {
            replayManager.OnSelectionChanged.RemoveListener(DisableOutline);
            deleteAnnotationFunction?.Invoke();
            Destroy(gameObject);
        }
        
        private void DisableOutline() {
            if(replayManager.Selection != gameObject) outline.enabled = false;
        }
    }
}