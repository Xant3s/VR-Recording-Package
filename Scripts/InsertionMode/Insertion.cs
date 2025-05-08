using System;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Insertion {
    public class Insertion : MonoBehaviour {
        [SerializeField] private Slider timeSlider;
        [SerializeField] private Outline outline;
        
        [HideInInspector] public float timestamp;

        private static readonly int expandTrigger = Animator.StringToHash("Expand");
        private static readonly int collapseTrigger = Animator.StringToHash("Collapse");
        private ReplayManager replayManager;
        private InsertionReplay insertionReplay;
        private MotionData motionData;
        private Action deleteAnnotationFunction;
        private Animator animator;
        private bool isExpanded;


        private void Awake() {
            replayManager = FindObjectOfType<ReplayManager>();
            insertionReplay = FindObjectOfType<InsertionReplay>();
            var replayUI = FindObjectOfType<ReplayUI>();
            animator = GetComponent<Animator>();
            timeSlider.onValueChanged.AddListener(newValue => {
                if(insertionReplay.GetMotionData() != motionData) insertionReplay.SetMotionData(motionData);
                insertionReplay.JumpToTime(newValue); 
            });
            timeSlider?.GetComponent<PointerUpHandler>()?.onPointerUp.AddListener(() => {
                if(insertionReplay.GetMotionData() != motionData) insertionReplay.SetMotionData(motionData);
                replayManager.SetInsertionAsActiveTrack(timestamp);
                replayUI.timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
                transform.SetAsLastSibling();
                animator.SetTrigger(expandTrigger);
                isExpanded = true;
            });
            replayManager.OnSelectionChanged.AddListener(() => {
                timeSlider.transform.GetLastChild().gameObject.SetActive(replayManager.Selection == gameObject);
                if(isExpanded && replayManager.Selection != gameObject) {
                    animator.SetTrigger(collapseTrigger);
                    isExpanded = false;
                }
            });
        }
        
        private void Start() {
            replayManager = FindObjectOfType<ReplayManager>();
            replayManager.OnSelectionChanged.AddListener(DisableOutline);
            var pointerUpHandler = GetComponentInChildren<PointerUpHandler>();
            pointerUpHandler?.onPointerUp.AddListener(Select);
        }

        private void Update() {
            timeSlider.SetValueWithoutNotify(insertionReplay.NormalizedReplayTime);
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