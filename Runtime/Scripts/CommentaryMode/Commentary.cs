using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Commentary {
    public class Commentary : MonoBehaviour {
        [SerializeField] private Color regularColor;
        [SerializeField] private Color selectedColor;

        private ReplayManager replayManager;
        private ReplayUI replayUI;
        private Metadata originalMetadata;
        private Annotation commentaryData;
        private Action deleteAnnotationFunction;
        private Image image;
        private float normalizedTimestamp;


        private void Start() {
            image = GetComponent<Image>();
            replayManager = FindObjectOfType<ReplayManager>();
            replayUI = FindObjectOfType<ReplayUI>();
            image.color = regularColor;
            replayUI.onSelectionChanged.AddListener(DisableSelectionEffect);
            var pointerUpHandler = GetComponentInChildren<PointerUpHandler>();
            pointerUpHandler?.onPointerUp.AddListener(OnSelectAnnotation);
        }

        public void Init(Annotation commentaryData, Metadata originalMetadata) {
            this.commentaryData = commentaryData;
            this.originalMetadata = originalMetadata;
            var effectiveClipLength = MetadataUtils.GetEffectiveClipLength(originalMetadata);
            normalizedTimestamp = commentaryData.timestamp / effectiveClipLength;
        }

        public async Task DeleteAsync() {
            FileUtils.RemoveAnnotation(replayManager.GetMetadata(), commentaryData.streamId);
            await AnnotationHelper.Instance.ReloadAfterAnnotationChange();
            replayUI.onSelectionChanged.RemoveListener(DisableSelectionEffect);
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