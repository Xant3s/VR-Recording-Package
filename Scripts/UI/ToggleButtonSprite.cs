using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder.Utils {
    [RequireComponent(typeof(Button), typeof(Image))]
    public class ToggleButtonSprite : MonoBehaviour {
        [SerializeField] private Sprite normalSprite;
        [SerializeField] private Sprite pressedSprite;
        private Image image;
        private bool isPressed;

        
        private void Awake() {
            image = GetComponent<Image>();
            GetComponent<Button>().onClick.AddListener(ToggleState);
            image.sprite = normalSprite;
        }

        private void ToggleState() {
            isPressed = !isPressed;
            image.sprite = isPressed ? pressedSprite : normalSprite;
        }
    }
}