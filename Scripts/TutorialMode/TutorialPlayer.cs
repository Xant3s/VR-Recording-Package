using UnityEngine;
using VRRecorder.Core;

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
            // TODO: tutorial clip is in StreamingAssets folder -> extract to temp folder
            
            replayManager.LoadMotionDataFromRecFile(recFileRef.FullPath);
            if(!replayManager.IsPlaying) replayManager.TogglePlayState();
            
            // TODO: replay mode while replay is playing
            
            // TODO: cleanup extracted files if not extracting the the recordings folder
        }
    }
}