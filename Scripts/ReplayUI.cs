using TMPro;
using UnityEngine;

namespace VRRecorder {
    public class ReplayUI: MonoBehaviour {
        [SerializeField] private TMP_Text playButtonText;
        private bool playing;


        private void Start() {
            playButtonText.text = playing ? "Pause" : "Play";
        }
        
        public void TogglePlayState() {
            playing = !playing;
            playButtonText.text = playing ? "Pause" : "Play";
        }
    }
}