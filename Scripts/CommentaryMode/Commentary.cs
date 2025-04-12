using System;
using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder.Commentary {
    public class Commentary: MonoBehaviour {
        [SerializeField] private Button deleteButton;


        private void Start() {
            var commentaryRectTransform = GetComponent<RectTransform>();
            var deleteButtonRectTransform = deleteButton.GetComponent<RectTransform>();
            deleteButtonRectTransform.anchoredPosition = new Vector2(commentaryRectTransform.rect.width / 2, deleteButtonRectTransform.anchoredPosition.y);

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