using System;
using UnityEngine;
using UnityEngine.UI;

namespace VRRecorder.Commentary {
    public class Annotation: MonoBehaviour {
        [SerializeField] private Button deleteButton;

        private Action deleteAnnotationFunction;


        private void Start() {
            var rectTransform = GetComponent<RectTransform>();
            var deleteButtonRectTransform = deleteButton.GetComponent<RectTransform>();
            deleteButtonRectTransform.anchoredPosition = new Vector2(rectTransform.rect.width / 2, deleteButtonRectTransform.anchoredPosition.y);

            deleteButton.onClick.AddListener(() => {
                deleteAnnotationFunction?.Invoke();
                Destroy(gameObject);
            });
        }
        
        public void SetDeleteFunction(Action deleteFunction) {
            deleteAnnotationFunction = deleteFunction;
        }
        
        public void ToggleDeleteButtonVisibility() {
            deleteButton.gameObject.SetActive(!deleteButton.gameObject.activeSelf);
        }
    }
}