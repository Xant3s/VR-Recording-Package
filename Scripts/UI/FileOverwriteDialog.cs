using System;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;

namespace VRRecorder.UI {
    public class FileOverwriteDialog : MonoBehaviour {
        [SerializeField] private GameObject dialog;
        [SerializeField] private Button keepExistingButton;
        [SerializeField] private Button deleteExistingButton;


        public void ShowDialog(Action<OverwriteResolution> callback) {
            keepExistingButton.onClick.RemoveAllListeners();
            deleteExistingButton.onClick.RemoveAllListeners();
            keepExistingButton.onClick.AddListener(() => callback(OverwriteResolution.KeepExisting));
            deleteExistingButton.onClick.AddListener(() => callback(OverwriteResolution.OverwriteExisting));
        }
    }
}