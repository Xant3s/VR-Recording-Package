using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;

namespace VRRecorder.Bookmarks {
    public class BookmarkReplay : MonoBehaviour {
        [SerializeField] private GameObject bookmarkPrefab;
        [SerializeField] private Slider timeSlider;
        private readonly List<GameObject> bookmarks = new();
        private ReplayManager replayManager;
        private float minX;
        private float maxX;


        private void Awake() {
            replayManager = FindObjectOfType<ReplayManager>();
            var timeSliderRectTransform = timeSlider.GetComponent<RectTransform>();
            minX = timeSliderRectTransform.anchoredPosition.x - timeSliderRectTransform.rect.width / 2;
            maxX = timeSliderRectTransform.anchoredPosition.x + timeSliderRectTransform.rect.width / 2;
        }
        
        public void CreateBookmarks(MotionData motionData) {
            foreach(var bookmark in motionData.bookmarks) {
                var normalizedTargetTime = bookmark.timestamp / motionData.clipLengthInSeconds;
                var bookmarkObject = Instantiate(bookmarkPrefab, transform);
                bookmarkObject.GetComponent<Button>().onClick.AddListener(() => replayManager.JumpToTime(normalizedTargetTime));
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