using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;

namespace VRRecorder.Bookmarks {
    public class BookmarkReplay : MonoBehaviour {
        [SerializeField] private GameObject bookmarkPrefab;
        [SerializeField] private GameObject label;
        [SerializeField] private Slider timeSlider;
        private readonly List<GameObject> bookmarks = new();
        private ReplayManager replayManager;
        private ReplayUI replayUI;
        private float minX;
        private float maxX;


        private void Awake() {
            replayManager = FindObjectOfType<ReplayManager>();
            replayUI = FindObjectOfType<ReplayUI>();
            var timeSliderRectTransform = timeSlider.GetComponent<RectTransform>();
            minX = timeSliderRectTransform.anchoredPosition.x - timeSliderRectTransform.rect.width / 2;
            maxX = timeSliderRectTransform.anchoredPosition.x + timeSliderRectTransform.rect.width / 2;
        }

        public void CreateBookmarks(Metadata metadata) {
            foreach(var bookmark in metadata.bookmarks) {
                var normalizedTargetTime = bookmark.timestamp / metadata.clipLengthInSeconds;
                var bookmarkObject = Instantiate(bookmarkPrefab, transform);
                bookmarkObject.GetComponent<Button>().onClick.AddListener(() => {
                    replayUI.Selection = null;
                    if(GlobalStateMachine.Instance.IsBranchingRecordingLoaded)
                        GlobalStateMachine.Instance.StopBranchingRecordingAndJumpTo(normalizedTargetTime);
                    else
                        replayManager.JumpToTime(normalizedTargetTime);
                    replayUI.timeSlider.SetValueWithoutNotify(replayManager.NormalizedReplayTime);
                });
                var xPos = Mathf.Lerp(minX, maxX, normalizedTargetTime);
                var rectTransform = bookmarkObject.GetComponent<RectTransform>();
                rectTransform.anchoredPosition = new Vector2(xPos, rectTransform.anchoredPosition.y);
                bookmarks.Add(bookmarkObject);
            }

            label.SetActive(metadata.bookmarks.Count > 0);
        }

        public void ClearBookmarks() {
            foreach(var bookmarkObject in bookmarks) {
                Destroy(bookmarkObject);
            }

            bookmarks.Clear();
        }
    }
}