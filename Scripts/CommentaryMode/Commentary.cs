using System;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Commentary {
    public class Commentary: MonoBehaviour {
        [SerializeField] private Color regularColor;
        [SerializeField] private Color selectedColor;
        
        private ReplayManager replayManager;
        private ReplayUI replayUI;
        private MotionData originalMotionData;
        private Annotation commentaryData;
        private Action deleteAnnotationFunction;
        private Image image;
        private float normalizedTimestamp;


        private void Start() {
            image = GetComponent<Image>();
            replayManager = FindObjectOfType<ReplayManager>();
            replayUI = FindObjectOfType<ReplayUI>();
            image.color = regularColor;
            replayUI.OnSelectionChanged.AddListener(DisableSelectionEffect);
            var pointerUpHandler = GetComponentInChildren<PointerUpHandler>();
            pointerUpHandler?.onPointerUp.AddListener(OnSelectAnnotation);
        }

        public void Init(Annotation commentaryData, MotionData originalMotionData) {
            this.commentaryData = commentaryData;
            this.originalMotionData = originalMotionData;
            var effectiveClipLength = MotionDataUtils.GetEffectiveClipLength(originalMotionData);
            normalizedTimestamp = commentaryData.timestamp / effectiveClipLength;
        }

        public void Delete() {
            FileUtils.RemoveAnnotation(replayManager.GetMotionData(), commentaryData.fileName);
            // FileUtils.SaveToBinaryFile(replayManager.GetMotionData(), replayManager.GetLoadedFilePath()); // REMOVED: Managed by RemoveAnnotation
            
            AnnotationHelper.Instance.ReloadAfterAnnotationChange();
            replayUI.OnSelectionChanged.RemoveListener(DisableSelectionEffect);
            Destroy(gameObject);
        }
        
        private void OnSelectAnnotation() {
            if(GlobalStateMachine.Instance.IsInsertionLoaded)
                GlobalStateMachine.Instance.UserWantsToStopPlayingInsertion();
            replayManager.JumpToTime(normalizedTimestamp);
            Select();
            replayUI.timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
        }
        
        private void Select() {
            replayUI.Selection = gameObject;
            image.color = selectedColor;
        }
        
        private void DisableSelectionEffect() {
            if(replayUI.Selection != gameObject) image.color = regularColor;
        }
    }
}