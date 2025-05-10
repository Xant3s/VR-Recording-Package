using System.IO;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Insertion {
    public class Insertion : MonoBehaviour {
        [SerializeField] private Slider timeSlider;
        [SerializeField] private Outline outline;
        
        public float Timestamp { get; private set; }

        private static readonly int expandTrigger = Animator.StringToHash("Expand");
        private static readonly int collapseTrigger = Animator.StringToHash("Collapse");
        private ReplayManager replayManager;
        private InsertionReplay insertionReplay;
        private InsertionUI insertionUI;
        private MotionData insertionMotionData;
        private MotionData originalMotionData;
        private Core.Commentary insertionData;
        // private Animator animator;
        private CollapseAnimator collapseAnimator;
        private string originalMotionDataFilePath;
        // private bool isExpanded;


        private void Awake() {
            replayManager = FindObjectOfType<ReplayManager>();
            insertionReplay = FindObjectOfType<InsertionReplay>();
            var replayUI = FindObjectOfType<ReplayUI>();
            // animator = GetComponent<Animator>();
            collapseAnimator = GetComponent<CollapseAnimator>();
            timeSlider.onValueChanged.AddListener(newValue => {
                if(insertionReplay.GetMotionData() != insertionMotionData) insertionReplay.SetMotionData(insertionMotionData);
                insertionReplay.JumpToTime(newValue); 
            });
            timeSlider?.GetComponent<PointerUpHandler>()?.onPointerUp.AddListener(() => {
                if(insertionReplay.GetMotionData() != insertionMotionData) insertionReplay.SetMotionData(insertionMotionData);
                replayManager.SetInsertionAsActiveTrack(Timestamp);
                replayUI.timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
                transform.SetAsLastSibling();
                Expand();
            });
            replayManager.OnSelectionChanged.AddListener(() => {
                timeSlider.transform.GetLastChild().gameObject.SetActive(replayManager.Selection == gameObject);
                Collapse();
            });
        }
        
        private void Start() {
            replayManager.OnSelectionChanged.AddListener(DisableOutline);
            var pointerUpHandler = GetComponentInChildren<PointerUpHandler>();
            pointerUpHandler?.onPointerUp.AddListener(Select);
        }

        private void Update() {
            timeSlider.SetValueWithoutNotify(insertionReplay.NormalizedReplayTime);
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
            replayManager.Selection = gameObject;
            outline.enabled = true;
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
            RecordManager.SaveRecording(originalMotionData, replayManager.GetLoadedFilePath());
            replayManager.OnSelectionChanged.RemoveListener(DisableOutline);
            Destroy(gameObject);
        }
        
        private void DisableOutline() {
            if(replayManager.Selection != gameObject) outline.enabled = false;
        }

        private void Collapse() {
            if(collapseAnimator.IsExpanded && replayManager.Selection != gameObject) {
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