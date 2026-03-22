using System;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder.UI {
    public class FileOverwriteDialog : MonoBehaviour {
        [SerializeField] private GameObject dialog;
        [SerializeField] private GameObject[] elementsToHideWhenDialogVisible;
        [SerializeField] private Button keepExistingButton;
        [SerializeField] private Button deleteExistingButton;
        
        
        public enum OverwriteResolution {
            OverwriteExisting,
            KeepExisting
        }

        public Task<OverwriteResolution> ShowDialogAsync(string message = null) {
            if(!string.IsNullOrEmpty(message)) {
                var texts = dialog.GetComponentsInChildren<TMPro.TMP_Text>(true);
                foreach(var t in texts) {
                    if(t.transform.parent != keepExistingButton.transform && t.transform.parent != deleteExistingButton.transform && t.gameObject != keepExistingButton.gameObject && t.gameObject != deleteExistingButton.gameObject) {
                        t.text = message;
                        break;
                    }
                }
            }

            var tcs = new TaskCompletionSource<OverwriteResolution>();
            ShowDialog(resolution => tcs.TrySetResult(resolution));
            return tcs.Task;
        }
        
        private void ShowDialog(Action<OverwriteResolution> callback) {
            SetDialogVisibility(true);
            keepExistingButton.onClick.RemoveAllListeners();
            deleteExistingButton.onClick.RemoveAllListeners();
            keepExistingButton.onClick.AddListener(() => HandleDialogAnswer(callback, OverwriteResolution.KeepExisting));
            deleteExistingButton.onClick.AddListener(() => HandleDialogAnswer(callback, OverwriteResolution.OverwriteExisting));
        }

        private void HandleDialogAnswer(Action<OverwriteResolution> callback, OverwriteResolution answer) {
            SetDialogVisibility(false);
            callback(answer);
        }

        private void SetDialogVisibility(bool value) {
            dialog.SetActive(value);
            foreach(var obj in elementsToHideWhenDialogVisible) {
                obj.SetActive(!value);
            }
        }
    }
}