using System;
using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder.Commentary {
    public class Commentary: MonoBehaviour {
        [SerializeField] private Button deleteButton;

        private Action deleteCommentaryFunction;


        private void Start() {
            var commentaryRectTransform = GetComponent<RectTransform>();
            var deleteButtonRectTransform = deleteButton.GetComponent<RectTransform>();
            deleteButtonRectTransform.anchoredPosition = new Vector2(commentaryRectTransform.rect.width / 2, deleteButtonRectTransform.anchoredPosition.y);

            deleteButton.onClick.AddListener(() => {
                deleteCommentaryFunction?.Invoke();
                Destroy(gameObject);
            });
        }
        
        public void SetDeleteFunction(Action deleteFunction) {
            deleteCommentaryFunction = deleteFunction;
        }
        
        public void ToggleDeleteButtonVisibility() {
            deleteButton.gameObject.SetActive(!deleteButton.gameObject.activeSelf);
        }
    }
}