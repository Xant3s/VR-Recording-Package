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

        private void Update() {
            timeSlider.SetValueWithoutNotify(intersectionReplay.NormalizedReplayTime);
        }

        public void SetMotionData(MotionData motionData) {
            this.motionData = motionData;
        }
    }
}