using System;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;

namespace VRRecorder.UI {
    public class FileOverwriteDialog : MonoBehaviour {
        [SerializeField] private GameObject dialog;
        [SerializeField] private GameObject[] elementsToHideWhenDialogVisible;
        [SerializeField] private Button keepExistingButton;
        [SerializeField] private Button deleteExistingButton;


        public void ShowDialog(Action<OverwriteResolution> callback) {
            SetDialogVisibility(true);
            keepExistingButton.onClick.RemoveAllListeners();
            deleteExistingButton.onClick.RemoveAllListeners();
            keepExistingButton.onClick.AddListener(() =>
                HandleDialogAnswer(callback, OverwriteResolution.KeepExisting));
            deleteExistingButton.onClick.AddListener(() =>
                HandleDialogAnswer(callback, OverwriteResolution.OverwriteExisting));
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