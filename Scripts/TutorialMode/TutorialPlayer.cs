using System.IO;
using UnityEngine;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Tutorial {
    public class TutorialPlayer : MonoBehaviour {
        public RecFileRef recFileRef;
        
        private ReplayManager replayManager;


        private void Awake() {
            replayManager = FindObjectOfType<ReplayManager>();
        }

        private void Update() {
            if(Input.GetKeyDown(KeyCode.R)) {
                StartTutorialReplay();
            }
        }

        private void StartTutorialReplay() {
            if(recFileRef == null) return;
            
            // TODO: handle if already in replay mode or recording
            
            LoadRecordingFile();

            // TODO: hide replay UI
            replayManager.ReplayModeEnabled = true;                
            replayManager.TogglePlayState();
            
            
            // TODO: cleanup extracted files if not extracting the the recordings folder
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
    }
}