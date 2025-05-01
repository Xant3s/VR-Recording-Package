using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Intersection {
    public class Intersection : MonoBehaviour {
        [SerializeField] private Slider timeSlider;
        private IntersectionReplay intersectionReplay;
        private MotionData motionData;
        
        
        private void Awake() {
            intersectionReplay = FindObjectOfType<IntersectionReplay>();
            timeSlider.onValueChanged.AddListener(newValue => {
                intersectionReplay.SetMotionData(motionData);
                intersectionReplay.JumpToTime(newValue); 
            });
            timeSlider?.GetComponent<PointerUpHandler>()?.onPointerUp.AddListener(() => {
                intersectionReplay.SetMotionData(motionData);
                intersectionReplay.SetIntersectionAsActiveTrack();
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