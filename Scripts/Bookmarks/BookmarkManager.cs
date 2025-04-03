using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.SimpleRecording;

namespace Bookmarks {
    public class BookmarkManager : MonoBehaviour {
        [SerializeField] private GameObject bookmarkPrefab;
        [SerializeField] private Slider timeSlider;
        private readonly List<GameObject> bookmarks = new();
        private float minX;
        private float maxX;
                
        
        private void Awake() {
            var timeSliderRectTransform = timeSlider.GetComponent<RectTransform>();
            minX = timeSliderRectTransform.anchoredPosition.x - timeSliderRectTransform.rect.width / 2;
            maxX = timeSliderRectTransform.anchoredPosition.x + timeSliderRectTransform.rect.width / 2;
        }
        
        public void CreateBookmarks(MotionData motionData) {
            foreach(var bookmark in motionData.bookmarks) {
                var normalizedTargetTime = bookmark.timestamp / motionData.clipLengthInSeconds;
                var bookmarkObject = Instantiate(bookmarkPrefab, transform);
                bookmarkObject.GetComponent<Bookmark>().normalizedTargetTime = normalizedTargetTime;
                var xPos = Mathf.Lerp(minX, maxX, normalizedTargetTime);
                bookmarkObject.GetComponent<RectTransform>().anchoredPosition = new Vector2(xPos, 0);
                bookmarks.Add(bookmarkObject);
            }
        }

        public void ClearBookmarks() {
            foreach(var bookmarkObject in bookmarks) {
                Destroy(bookmarkObject);
            }
            bookmarks.Clear();
        }
    }
}