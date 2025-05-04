using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Commentary {
    public class Commentary: MonoBehaviour {
        [SerializeField] private Outline outline;
        
        [HideInInspector] public float normalizedTimestamp;

        private ReplayManager replayManager;
        private Action deleteAnnotationFunction;


        private void Start() {
            replayManager = FindObjectOfType<ReplayManager>();
            replayManager.OnSelectionChanged.AddListener(DisableOutline);
            var pointerUpHandler = GetComponentInChildren<PointerUpHandler>();
            pointerUpHandler?.onPointerUp.AddListener(Select);
            
            var replayUI = FindObjectOfType<ReplayUI>();
            pointerUpHandler?.onPointerUp.AddListener(() => {
                replayManager.JumpToTime(normalizedTimestamp);
                replayUI.timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
            });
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