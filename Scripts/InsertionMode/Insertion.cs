using System.IO;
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
        private InsertionReplay insertionReplay;
        private InsertionUI insertionUI;
        private MotionData insertionMotionData;
        private MotionData originalMotionData;
        private Core.Commentary insertionData;
        private CollapseAnimator collapseAnimator;
        private Image image;
        private string originalMotionDataFilePath;


        private void Awake() {
            image = GetComponentInChildren<Image>();
            image.color = regularColor;
            replayManager = FindObjectOfType<ReplayManager>();
            insertionReplay = FindObjectOfType<InsertionReplay>();
            replayUI = FindObjectOfType<ReplayUI>();
            collapseAnimator = GetComponentInChildren<CollapseAnimator>();
            timeSlider.onValueChanged.AddListener(newValue => {
                if(replayUI.Selection != gameObject) {
                    Select();
                    insertionReplay.SetMotionData(insertionMotionData);
                }
                
                insertionReplay.JumpToTime(newValue); 
            });
            var pointerUpHandler = timeSlider?.GetComponent<PointerUpHandler>();
            pointerUpHandler?.onPointerUp.AddListener(() => {
                if(replayUI.Selection != gameObject) {
                    Select();
                    insertionReplay.SetMotionData(insertionMotionData);
                }
                
                replayManager.SetInsertionAsActiveTrack(Timestamp);
                replayUI.timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
                transform.SetAsLastSibling();
                transform.GetLastChild().localScale = Vector3.one;
            });
            replayUI.OnSelectionChanged.AddListener(HandleSelectionChanged);
        }

        private void Update() {
            if(replayUI.Selection == gameObject) {
                Debug.Log("update");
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
            
            var filePath = Path.Combine(FileUtils.GetRecordingsPath(), insertionData.fileName);
            var clip = File.ReadAllText(filePath);
            insertionMotionData = JsonUtility.FromJson<MotionData>(clip);
        }
        
        public void Select() {
            replayUI.Selection = gameObject;
        }

        public void Delete() {
            var recordingsPath = FileUtils.GetRecordingsPath();
            foreach(var audioRecording in insertionMotionData.audioRecordings) {
                var audioRecordingFilePath = Path.Combine(recordingsPath, audioRecording.fileName);
                if(File.Exists(audioRecordingFilePath)) {
                    File.Delete(audioRecordingFilePath);
                }
            }
            
            var insertionFilePath = Path.Combine(recordingsPath, insertionData.fileName);
            if(File.Exists(insertionFilePath)) {
                File.Delete(insertionFilePath);
            }
            
            originalMotionData.insertions.Remove(insertionData);
            FileUtils.SaveRecording(originalMotionData, replayManager.GetLoadedFilePath());
            replayUI.OnSelectionChanged.RemoveListener(HandleSelectionChanged);
            Destroy(gameObject);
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
                if(insertionReplay.GetMotionData() != null) insertionReplay.JumpToTime(0);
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