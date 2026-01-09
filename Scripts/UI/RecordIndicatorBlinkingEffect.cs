using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder.Core {
    public class RecordIndicatorBlinkingEffect : MonoBehaviour {
        [SerializeField] private Image image;
        
        
        private void Start() {
            InvokeRepeating(nameof(Blink), 0, 0.5f);
        }
        
        private void Blink() {
            image.enabled = !image.enabled;
        }
    }
}