using System;
using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder.Commentary {
    public class Commentary: MonoBehaviour {
        [SerializeField] private Button deleteButton;


        private void Start() {
            deleteButton.onClick.AddListener(() => {
                // TODO: delete commentary from motion data
                Destroy(gameObject);
            });
        }

        public void ToggleDeleteButtonVisibility() {
            deleteButton.gameObject.SetActive(!deleteButton.gameObject.activeSelf);
        }
    }
}