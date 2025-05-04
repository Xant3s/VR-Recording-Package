using System;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Commentary {
    public class Annotation: MonoBehaviour {
        [SerializeField] private Button deleteButton;
        [SerializeField] private Outline outline;
        
        [HideInInspector] public float normalizedTimestamp;

        private ReplayManager replayManager;
        private Action deleteAnnotationFunction;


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
            
            var replayUI = FindObjectOfType<ReplayUI>();
            pointerUpHandler?.onPointerUp.AddListener(() => {
                replayManager.JumpToTime(normalizedTimestamp);
                replayUI.timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
                Debug.Log(replayManager.NormalizedReplayTime);
            });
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