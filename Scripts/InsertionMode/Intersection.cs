using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Intersection {
    public class Intersection : MonoBehaviour {
        [SerializeField] private Slider timeSlider;
        private ReplayManager replayManager;
        private IntersectionReplay intersectionReplay;
        private Outline outline;
        private MotionData motionData;
        
        
        private void Awake() {
            replayManager = FindObjectOfType<ReplayManager>();
            intersectionReplay = FindObjectOfType<IntersectionReplay>();
            outline = GetComponent<Outline>();
            timeSlider.onValueChanged.AddListener(newValue => {
                if(intersectionReplay.GetMotionData() != motionData) intersectionReplay.SetMotionData(motionData);
                intersectionReplay.JumpToTime(newValue); 
            });
            timeSlider?.GetComponent<PointerUpHandler>()?.onPointerUp.AddListener(() => {
                if(intersectionReplay.GetMotionData() != motionData) intersectionReplay.SetMotionData(motionData);
                replayManager.SetIntersectionAsActiveTrack();
                replayManager.Selection = gameObject;
                outline.enabled = true;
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
    }
}