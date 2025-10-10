using System.IO;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Tutorial {
    public class TutorialPlayer : MonoBehaviour {
        [SerializeField] private SavegameManagerAdapter savegameManager;
        public RecFileRef recFileRef;
        
        private ReplayManager replayManager;
        private string preTutorialSaveId;
        private bool playingTutorial;


        private void Awake() {
            replayManager = FindObjectOfType<ReplayManager>();
        }

        private void OnEnable() {
            replayManager.OnReplayFinished.AddListener(OnTutorialFinished);
        }

        private void OnDisable() {
            replayManager.OnReplayFinished.RemoveListener(OnTutorialFinished);
        }

        private void Update() {
            if(Input.GetKeyDown(KeyCode.R)) {
                StartTutorialReplay(recFileRef);
            }
        }

        private void StartTutorialReplay(RecFileRef recordingFile) {
            if(recordingFile == null) return;
            
            playingTutorial = true;
            preTutorialSaveId = savegameManager.CreateSavegame(() => {
                LoadRecordingFile();
                replayManager.StartTutorial();
            });
        }

        private void LoadRecordingFile() {
            var recordingsPath = FileUtils.GetRecordingsPath();
            FileUtils.EnsureDirectoryExists(recordingsPath);
            var fileName = Path.GetFileName(recFileRef.FullPath);
            var tempRecFilePath = Path.Combine(recordingsPath, fileName);
            File.Copy(recFileRef.FullPath, tempRecFilePath, true);
            replayManager.LoadMotionDataFromRecFile(tempRecFilePath);
            File.Delete(tempRecFilePath);
        }

        private void OnTutorialFinished() {
            if(!playingTutorial) return;
            playingTutorial = false;
            savegameManager.LoadSave(preTutorialSaveId);
        }
    }
}