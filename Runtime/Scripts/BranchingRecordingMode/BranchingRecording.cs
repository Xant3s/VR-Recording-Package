using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.BranchingRecording {
    public class BranchingRecording : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler {
        [SerializeField] private Slider timeSlider;
        [SerializeField] private Color regularColor;
        [SerializeField] private Color selectedColor;

        public float Timestamp { get; private set; }
        public Color RegularColor => regularColor;

        private ReplayManager replayManager;
        private ReplayUI replayUI;
        private BranchingRecordingUI branchingRecordingUI;
        private Metadata originalMetadata;
        private Annotation branchingRecordingData;
        private CollapseAnimator collapseAnimator;
        private Image image;


        private void Awake() {
            image = GetComponentInChildren<Image>();
            image.color = regularColor;
            replayManager = FindObjectOfType<ReplayManager>();
            replayUI = FindObjectOfType<ReplayUI>();
            collapseAnimator = GetComponentInChildren<CollapseAnimator>();
            timeSlider.onValueChanged.AddListener(newValue => {
                if(GlobalStateMachine.Instance.IsBranchingRecordingLoaded && replayUI.Selection == gameObject) {
                    replayManager.JumpToTime(newValue);
                    return;
                }
                if(replayUI.Selection != gameObject) {
                    Select();
                }
            });
            var pointerUpHandler = timeSlider?.GetComponent<PointerUpHandler>();
            pointerUpHandler?.onPointerUp.AddListener(OnSelectAnnotation);
            replayUI.onSelectionChanged.AddListener(HandleSelectionChanged);
            timeSlider.transform.GetLastChild().gameObject.SetActive(false);
        }

        private void Update() {
            if(replayUI.Selection != gameObject) return;

            timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
        }

        public void OnPointerEnter(PointerEventData eventData) {
            if(replayUI.Selection == gameObject) return;
            transform.SetAsLastSibling();
            const float increasePercent = 1.5f;
            transform.GetLastChild().localScale = Vector3.one * increasePercent;
        }

        public void OnPointerExit(PointerEventData eventData) {
            transform.GetLastChild().localScale = Vector3.one;
        }

        public void Init(Annotation branchingRecordingData, Metadata originalMetadata, BranchingRecordingUI branchingRecordingUI) {
            this.branchingRecordingData = branchingRecordingData;
            this.originalMetadata = originalMetadata;
            this.branchingRecordingUI = branchingRecordingUI;
            Timestamp = branchingRecordingData.timestamp;
        }

        public void Select() {
            replayUI.Selection = gameObject;
        }

        public async Task DeleteAsync() {
            replayUI.onSelectionChanged.RemoveListener(HandleSelectionChanged);
            if(GlobalStateMachine.Instance.IsBranchingRecordingLoaded)
                GlobalStateMachine.Instance.UserWantsToStopPlayingBranchingRecording();
            await FileUtils.RemoveAnnotation(replayManager.GetMetadata(), branchingRecordingData.streamId, false);
            await AnnotationHelper.Instance.ReloadAfterAnnotationChange();
            if(this) Destroy(gameObject);
        }

        private void OnSelectAnnotation() {
            if(replayUI.Selection == gameObject) return;

            Select();
            GlobalStateMachine.Instance.UserWantsToPlayBranchingRecording(branchingRecordingData);
            transform.SetAsLastSibling();
            transform.GetLastChild().localScale = Vector3.one;
        }

        private void HandleSelectionChanged() {
            var isSelected = replayUI.Selection == gameObject;
            timeSlider.transform.GetLastChild().gameObject.SetActive(isSelected);
            if(isSelected) {
                Expand();
                image.color = selectedColor;
                image.rectTransform.sizeDelta = new Vector2(image.rectTransform.sizeDelta.x, 24);
            }
            else {
                Collapse();
                image.color = regularColor;
                image.rectTransform.sizeDelta = new Vector2(image.rectTransform.sizeDelta.x, 16);
                timeSlider.SetValueWithoutNotify(0);
            }
        }

        private void Collapse() {
            if(collapseAnimator.IsExpanded) {
                BranchingRecordingUI.TryClearConnectionLine(transform);
                collapseAnimator.Toggle(() =>
                    branchingRecordingUI.CreateConnectionLine(transform, branchingRecordingData, originalMetadata, Color.white));
            }
        }

        private void Expand() {
            if(!collapseAnimator.IsExpanded) {
                BranchingRecordingUI.TryClearConnectionLine(transform);
                collapseAnimator.Toggle(() =>
                    branchingRecordingUI.CreateConnectionLine(transform, branchingRecordingData, originalMetadata, selectedColor));
            }
        }
    }
}