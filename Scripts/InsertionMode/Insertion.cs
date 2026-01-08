using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Insertion {
    public class Insertion : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler {
        [SerializeField] private Slider timeSlider;
        [SerializeField] private Color regularColor;
        [SerializeField] private Color selectedColor;
        
        public float Timestamp { get; private set; }

        private ReplayManager replayManager;
        private ReplayUI replayUI;
        private InsertionUI insertionUI;
        private MotionData originalMotionData;
        private Core.Commentary insertionData;
        private CollapseAnimator collapseAnimator;
        private Image image;
        private string originalMotionDataFilePath;


        private void Awake() {
            image = GetComponentInChildren<Image>();
            image.color = regularColor;
            replayManager = FindObjectOfType<ReplayManager>();
            replayUI = FindObjectOfType<ReplayUI>();
            collapseAnimator = GetComponentInChildren<CollapseAnimator>();
            timeSlider.onValueChanged.AddListener(newValue => {
                if(replayUI.Selection != gameObject) {
                    Select();
                }
            });
            var pointerUpHandler = timeSlider?.GetComponent<PointerUpHandler>();
            pointerUpHandler?.onPointerUp.AddListener(OnSelectAnnotation);
            replayUI.OnSelectionChanged.AddListener(HandleSelectionChanged);
        }

        private void Update() {
            if(replayUI.Selection == gameObject) {
                timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
            }
            else {
                timeSlider.SetValueWithoutNotify(0);
            }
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

        public void Init(Core.Commentary insertionData, MotionData originalMotionData, InsertionUI insertionUI) {
            this.insertionData = insertionData;
            this.originalMotionData = originalMotionData;
            this.insertionUI = insertionUI;
            Timestamp = insertionData.timestamp;
        }
        
        public void Select() {
            replayUI.Selection = gameObject;
        }

        public void Delete() {
            FileUtils.RemoveAnnotation(originalMotionData, insertionData.fileName, false);
            FileUtils.SaveRecording(originalMotionData, replayManager.GetLoadedFilePath().AsJsonPath());
            FileUtils.SaveToRecFile(originalMotionData, replayManager.GetLoadedFilePath());
            replayUI.OnSelectionChanged.RemoveListener(HandleSelectionChanged);
            GlobalStateMachine.Instance.UserWantsToStopPlayingInsertion();
            Destroy(gameObject);
        }
        
        private void OnSelectAnnotation() {
            if(replayUI.Selection != gameObject) {
                Select();
            }
                
            GlobalStateMachine.Instance.UserWantsToPlayInsertion(insertionData);
            transform.SetAsLastSibling();
            transform.GetLastChild().localScale = Vector3.one;
        }
        
        private void HandleSelectionChanged() {
            var isSelected = replayUI.Selection == gameObject;
            if(isSelected) {
                Expand();
                image.color = selectedColor;
            }
            else {
                Collapse();
                image.color = regularColor;
                timeSlider.SetValueWithoutNotify(0);
            }
        }

        private void Collapse() {
            timeSlider.transform.GetLastChild().gameObject.SetActive(replayUI.Selection == gameObject);
            if(collapseAnimator.IsExpanded && replayUI.Selection != gameObject) {
                insertionUI.TryClearDiagonalLines(transform);
                collapseAnimator.Toggle(() => 
                    insertionUI.CreateDiagonalLines(transform, insertionData, originalMotionData, collapseAnimator.collapsedWidth));
            }
        }

        private void Expand() {
            if(!collapseAnimator.IsExpanded) {
                insertionUI.TryClearDiagonalLines(transform);
                collapseAnimator.Toggle(() => 
                    insertionUI.CreateDiagonalLines(transform, insertionData, originalMotionData));
            }
        }
    }
}