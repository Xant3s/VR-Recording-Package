using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder.UI {
    public class DeleteConfirmationDialog : MonoBehaviour {
        [SerializeField] private GameObject dialog;
        [SerializeField] private TMP_Text messageText;
        [SerializeField] private Button confirmButton;
        [SerializeField] private Button cancelButton;

        public void SetMessage(string message) {
            messageText.text = message;
        }
    }
}
