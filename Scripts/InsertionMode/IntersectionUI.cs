using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Intersection {
    public class IntersectionUI : MonoBehaviour {
        public GameObject testPositionIndicator;
        
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private GameObject annotationPrefab;
        [SerializeField] private GameObject verticalBarPrefab;
        [SerializeField] private Slider originalTimeSlider;
        private readonly List<Commentary.Commentary> commentaries = new();
        private readonly List<GameObject> diagonalBars = new();
        private float minX;
        private float maxX;
        
        
        private void Awake() {
            var timeSliderRectTransform = originalTimeSlider.GetComponent<RectTransform>();
            minX = timeSliderRectTransform.anchoredPosition.x - timeSliderRectTransform.rect.width / 2;
            maxX = timeSliderRectTransform.anchoredPosition.x + timeSliderRectTransform.rect.width / 2;
        }
        
        public void CreateAnnotations(MotionData motionData) {
            foreach(var intersectionData in motionData.intersections) {
                var normalizedStartTime = intersectionData.timestamp / motionData.clipLengthInSeconds;
                var normalizedEndTime = (intersectionData.timestamp + intersectionData.durationInSeconds) / motionData.clipLengthInSeconds;
                var annotationObject = Instantiate(annotationPrefab, transform);
                var minXPos = Mathf.Lerp(minX, maxX, normalizedStartTime);
                var maxXPos = Mathf.Lerp(minX, maxX, normalizedEndTime);
                var rectTransform = annotationObject.GetComponent<RectTransform>();
                var width = maxXPos - minXPos;
                var centerX = minXPos + (width / 2.0f);
                rectTransform.anchoredPosition = new Vector2(centerX, rectTransform.anchoredPosition.y);
                rectTransform.sizeDelta = new Vector2(width, rectTransform.sizeDelta.y);
                var commentary = annotationObject.GetComponent<Commentary.Commentary>();
                commentary.SetDeleteFunction(() => DeleteCommentary(motionData, intersectionData));
                commentaries.Add(commentary);

                var filePath = Path.Combine(FileUtils.GetRecordingsPath(), intersectionData.fileName);
                var clip = File.ReadAllText(filePath);
                var intersectionMotionData = JsonUtility.FromJson<MotionData>(clip);
                commentary.GetComponentInChildren<Intersection>().SetMotionData(intersectionMotionData);
                
                var verticalBarPrefabRectTransform = verticalBarPrefab.GetComponent<RectTransform>();
                var fromYPosition = verticalBarPrefabRectTransform.anchoredPosition.y;
                var toYPosition = fromYPosition - verticalBarPrefabRectTransform.rect.height;
                
                var startFromPosition = new Vector2(Mathf.Lerp(minX, maxX, normalizedStartTime), fromYPosition);
                var startToPosition = new Vector2(Mathf.Lerp(minX, maxX, normalizedStartTime), toYPosition);
                
                var endFromPosition = new Vector2(Mathf.Lerp(minX, maxX, normalizedEndTime), fromYPosition);
                var endToPosition = new Vector2(Mathf.Lerp(minX, maxX, normalizedStartTime), toYPosition);  // also normalizedStartTime, making this diagonal

                // CreateTestObj(startFromPosition);
                // CreateTestObj(startToPosition);
                // CreateTestObj(endFromPosition);
                // CreateTestObj(endToPosition);
                
                // CreateDiagonalLine(startFromPosition, endFromPosition);
                // CreateDiagonalLine(startToPosition, endToPosition);
            }
        }

        private void CreateTestObj(Vector2 position) {
            var go = Instantiate(testPositionIndicator, transform);
            var testRectTransform = go.GetComponent<RectTransform>();
            testRectTransform.anchoredPosition = position;
        }
        
        private void CreateDiagonalLine(Vector2 from, Vector2 to) {
            var barObject = Instantiate(verticalBarPrefab, transform);
            var barRectTransform = barObject.GetComponent<RectTransform>();

            var direction = to - from;
            var length = direction.magnitude;
            var angleInDegrees = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;

            barRectTransform.anchoredPosition = from;

            // Set the size (length and thickness)
            // Assumes the prefab is oriented vertically (width is thickness, height is length)
            // And pivot is (0, 0.5) -> left-center // TODO: ?
            barRectTransform.sizeDelta = new Vector2(barRectTransform.sizeDelta.x, length * angleInDegrees);
            barRectTransform.localEulerAngles = new Vector3(0, 0, angleInDegrees);

            diagonalBars.Add(barObject);
        }
        
        public void ClearAnnotations() {
            foreach(var commentary in commentaries) {
                Destroy(commentary.gameObject);
            }
            foreach(var verticalBar in diagonalBars) {
                Destroy(verticalBar);
            }
            commentaries.Clear();
            diagonalBars.Clear();
        }

        public void ToggleDeleteMode() {
            foreach(var commentary in commentaries) {
                commentary.ToggleDeleteButtonVisibility();
            }
        }

        private void DeleteCommentary(MotionData motionData, Core.Commentary commentaryData) {
            var commentaryToLoad = motionData.commentaries.FirstOrDefault(commentary => commentary.fileName == commentaryData.fileName);
            if(commentaryToLoad == null) return;
            
            // delete related audio recordings
            var recordingsPath = FileUtils.GetRecordingsPath();
            var clip = File.ReadAllText(Path.Combine(recordingsPath, commentaryToLoad.fileName));
            var commentaryMotionData = JsonUtility.FromJson<MotionData>(clip);
            foreach(var audioRecording in commentaryMotionData.audioRecordings) {
                var audioRecordingFilePath = Path.Combine(recordingsPath, audioRecording.fileName);
                if(File.Exists(audioRecordingFilePath)) {
                    File.Delete(audioRecordingFilePath);
                }
            }
            
            var commentaryFilePath = Path.Combine(recordingsPath, commentaryToLoad.fileName);
            if(File.Exists(commentaryFilePath)) {
                File.Delete(commentaryFilePath);
            }
            
            motionData.commentaries.Remove(commentaryToLoad);
            
            RecordManager.SaveRecording(motionData, replayManager.GetLoadedFilePath());
        }
    }
}