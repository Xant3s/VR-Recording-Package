using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Voiceover {
    public class Voiceover : MonoBehaviour {
        [SerializeField] private Color regularColor;
        [SerializeField] private Color selectedColor;

        private ReplayManager replayManager;
        private ReplayUI replayUI;
        private Metadata originalMetadata;
        private Annotation voiceoverData;
        private Action deleteAnnotationFunction;
        private Image image;
        private float normalizedTimestamp;


        public float Timestamp => voiceoverData.timestamp;

        private void Start() {
            image = GetComponent<Image>();
            replayManager = FindObjectOfType<ReplayManager>();
            replayUI = FindObjectOfType<ReplayUI>();
            image.color = regularColor;
            replayUI.onSelectionChanged.AddListener(DisableSelectionEffect);
            var pointerUpHandler = GetComponentInChildren<PointerUpHandler>();
            pointerUpHandler?.onPointerUp.AddListener(OnSelectAnnotation);
        }

        public void Init(Annotation voiceoverData, Metadata originalMetadata) {
            this.voiceoverData = voiceoverData;
            this.originalMetadata = originalMetadata;
            var effectiveClipLength = MetadataUtils.GetEffectiveClipLength(originalMetadata);
            normalizedTimestamp = voiceoverData.timestamp / effectiveClipLength;
        }

        public async Task DeleteAsync() {
            await FileUtils.RemoveAnnotation(replayManager.GetMetadata(), voiceoverData.streamId);
            await AnnotationHelper.Instance.ReloadAfterAnnotationChange();
            replayUI.onSelectionChanged.RemoveListener(DisableSelectionEffect);
            if(this) Destroy(gameObject);
        }

        private void OnSelectAnnotation() {
            if(GlobalStateMachine.Instance.IsBranchingRecordingLoaded)
                GlobalStateMachine.Instance.StopBranchingRecordingAndJumpTo(normalizedTimestamp);
            else
                replayManager.JumpToTime(normalizedTimestamp);
            Select();
            replayUI.timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
        }

        public void Select() {
            replayUI.Selection = gameObject;
            image.color = selectedColor;
        }

        private void DisableSelectionEffect() {
            if(replayUI.Selection != gameObject) image.color = regularColor;
        }
    }
}