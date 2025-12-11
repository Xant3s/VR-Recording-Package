using System;
using System.IO;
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
        private MotionData commentaryMotionData;
        private MotionData originalMotionData;
        private Core.Commentary commentaryData;
        private Action deleteAnnotationFunction;
        private Image image;
        private float normalizedTimestamp;


        private void Awake() {
            image = GetComponent<Image>();
            replayManager = FindObjectOfType<ReplayManager>();
        }

        private void Start() {
            replayUI = FindObjectOfType<ReplayUI>();
            image.color = regularColor;
            replayUI.OnSelectionChanged.AddListener(DisableSelectionEffect);
            var pointerUpHandler = GetComponentInChildren<PointerUpHandler>();
            pointerUpHandler?.onPointerUp.AddListener(() => {
                if(GlobalStateMachine.Instance.IsInsertionLoaded)
                    GlobalStateMachine.Instance.UserWantsToStopPlayingInsertion();
                replayManager.JumpToTime(normalizedTimestamp);
                Select();
                replayUI.timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
            });
        }

        public void Init(Core.Commentary commentaryData, MotionData originalMotionData) {
            this.commentaryData = commentaryData;
            this.originalMotionData = originalMotionData;
            normalizedTimestamp = commentaryData.timestamp / originalMotionData.clipLengthInSeconds;

            
            var filePath = Path.Combine(FileUtils.GetRecordingsPath(), commentaryData.fileName);
            var clip = File.ReadAllText(filePath);
            commentaryMotionData = JsonUtility.FromJson<MotionData>(clip);
        }

        public void Select() {
            replayUI.Selection = gameObject;
            image.color = selectedColor;
        }

        public void Delete() {
            var recordingsPath = FileUtils.GetRecordingsPath();
            foreach(var audioRecording in commentaryMotionData.audioRecordings) {
                var audioRecordingFilePath = Path.Combine(recordingsPath, audioRecording.fileName);
                if(File.Exists(audioRecordingFilePath)) {
                    File.Delete(audioRecordingFilePath);
                }
            }
            
            var commentaryFilePath = Path.Combine(recordingsPath, commentaryData.fileName);
            if(File.Exists(commentaryFilePath)) {
                File.Delete(commentaryFilePath);
            }
            
            originalMotionData.commentaries.Remove(commentaryData);
            FileUtils.SaveRecording(originalMotionData, replayManager.GetLoadedFilePath());
            replayUI.OnSelectionChanged.RemoveListener(DisableSelectionEffect);
            Destroy(gameObject);
        }
        
        private void DisableSelectionEffect() {
            if(replayUI.Selection != gameObject) image.color = regularColor;
        }
    }
}