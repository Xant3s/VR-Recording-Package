using System;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Commentary {
    public class Commentary: MonoBehaviour {
        [SerializeField] private Outline outline;
        
        private ReplayManager replayManager;
        private MotionData commentaryMotionData;
        private MotionData originalMotionData;
        private Core.Commentary commentaryData;
        private Action deleteAnnotationFunction;
        private float normalizedTimestamp;


        private void Start() {
            replayManager = FindObjectOfType<ReplayManager>();
            replayManager.OnSelectionChanged.AddListener(DisableOutline);
            var pointerUpHandler = GetComponentInChildren<PointerUpHandler>();
            var replayUI = FindObjectOfType<ReplayUI>();
            pointerUpHandler?.onPointerUp.AddListener(() => {
                Select();
                replayManager.SetOriginalAsActiveTrack();
                replayManager.JumpToTime(normalizedTimestamp);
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
            replayManager.Selection = gameObject;
            outline.enabled = true;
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
            RecordManager.SaveRecording(originalMotionData, replayManager.GetLoadedFilePath());
            replayManager.OnSelectionChanged.RemoveListener(DisableOutline);
            Destroy(gameObject);
        }
        
        private void DisableOutline() {
            if(replayManager.Selection != gameObject) outline.enabled = false;
        }
    }
}