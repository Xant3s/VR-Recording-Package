using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class TutorialPlayer : MonoBehaviour {
        [SerializeField] private DefaultAsset initialReplayClip;
        private ReplayManager replayManager;


        private void Awake() {
            replayManager = FindObjectOfType<ReplayManager>();
        }

        private void Start() {
            // TODO: "play on start" will cause issues when the scene is reset
            var filePath = GetPath();
            if(string.IsNullOrEmpty(filePath)) return;

            replayManager.LoadMotionDataFromRecFile(filePath);
            // TODO: for testing only
            if(!replayManager.IsPlaying) replayManager.TogglePlayState();
            
            // TODO: replay mode while replay is playing
            // TODO: cleanup extracted files if not extracting the the recordings folder
        }

        private string GetPath() {
#if UNITY_EDITOR
            return AssetDatabase.GetAssetPath(initialReplayClip);
#else
        return null;
#endif
        }
    }
}