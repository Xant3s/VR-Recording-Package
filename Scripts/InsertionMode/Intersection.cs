using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Commentary;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Intersection {
    public class Intersection : Annotation {
        [SerializeField] private Slider timeSlider;

        [HideInInspector] public float timestamp;

        private MotionData motionData;
        private ReplayManager replayManager;
        private IntersectionReplay intersectionReplay;
        private Outline outline;
        
        
        private void Awake() {
            replayManager = FindObjectOfType<ReplayManager>();
            intersectionReplay = FindObjectOfType<IntersectionReplay>();
            var replayUI = FindObjectOfType<ReplayUI>();
            outline = GetComponent<Outline>();
            timeSlider.onValueChanged.AddListener(newValue => {
                if(intersectionReplay.GetMotionData() != motionData) intersectionReplay.SetMotionData(motionData);
                intersectionReplay.JumpToTime(newValue); 
            });
            timeSlider?.GetComponent<PointerUpHandler>()?.onPointerUp.AddListener(() => {
                if(intersectionReplay.GetMotionData() != motionData) intersectionReplay.SetMotionData(motionData);
                replayManager.SetIntersectionAsActiveTrack(timestamp);
                replayUI.timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
                Select();
            });
            replayManager.OnSelectionChanged.AddListener(() => {
                if(replayManager.Selection != gameObject) outline.enabled = false;
            });
        }

        private void Update() {
            if(intersectionReplay.IsPlaying) {
                timeSlider.SetValueWithoutNotify(intersectionReplay.NormalizedReplayTime);
            }
        }

        public void SetMotionData(MotionData motionData) {
            this.motionData = motionData;
        }
        
        public void Select() {
            replayManager.Selection = gameObject;
            outline.enabled = true;
        }
    }
}