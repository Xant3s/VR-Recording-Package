using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Intersection {
    public class IntersectionUI : MonoBehaviour {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private GameObject annotationPrefab;
        [SerializeField] private GameObject verticalBarPrefab;
        [SerializeField] private Slider originalTimeSlider;
        public readonly List<Intersection> intersections = new();
        private readonly List<GameObject> diagonalBars = new();
        private float annotationHeight;
        private float originalTimeSliderHeight;
        private float minX;
        private float maxX;
        
        
        private void Awake() {
            var timeSliderRectTransform = originalTimeSlider.GetComponent<RectTransform>();
            originalTimeSliderHeight = timeSliderRectTransform.anchoredPosition.y + timeSliderRectTransform.rect.height / 4;
            minX = timeSliderRectTransform.anchoredPosition.x - timeSliderRectTransform.rect.width / 2;
            maxX = timeSliderRectTransform.anchoredPosition.x + timeSliderRectTransform.rect.width / 2;
            var annotationRectTransform = annotationPrefab.GetComponent<RectTransform>();
            annotationHeight = annotationRectTransform.anchoredPosition.y - annotationRectTransform.rect.height / 2;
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
                var intersection = annotationObject.GetComponent<Intersection>();
                intersection.SetDeleteFunction(() => DeleteCommentary(motionData, intersectionData));
                intersections.Add(intersection);

                var filePath = Path.Combine(FileUtils.GetRecordingsPath(), intersectionData.fileName);
                var clip = File.ReadAllText(filePath);
                var intersectionMotionData = JsonUtility.FromJson<MotionData>(clip);
                intersection.SetMotionData(intersectionMotionData);
                intersection.timestamp = intersectionData.timestamp;
                
                var annotationStartPosition = new Vector2(Mathf.Lerp(minX, maxX, normalizedStartTime), annotationHeight);
                var annotationEndPosition = new Vector2(Mathf.Lerp(minX, maxX, normalizedEndTime), annotationHeight);
                var originalAnnotationPosition = new Vector2(Mathf.Lerp(minX, maxX, normalizedStartTime), originalTimeSliderHeight);
                
                CreateDiagonalLine(annotationStartPosition, originalAnnotationPosition, annotationObject.transform);
                CreateDiagonalLine(annotationEndPosition, originalAnnotationPosition, annotationObject.transform);
            }
        }
        
        private void CreateDiagonalLine(Vector2 from, Vector2 to, Transform parent) {
            var barObject = Instantiate(verticalBarPrefab, transform);
            var barRectTransform = barObject.GetComponent<RectTransform>();

            var direction = to - from;
            var length = direction.magnitude;

            // Set the size (length and thickness)
            // Assumes the prefab is oriented vertically (width is thickness, height is length)
            barRectTransform.sizeDelta = new Vector2(barRectTransform.sizeDelta.x, length);
            barRectTransform.anchoredPosition = from + direction / 2.0f;
            
            var angleInDegrees = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            angleInDegrees += 90;
            barRectTransform.localEulerAngles = new Vector3(0, 0, angleInDegrees);

            diagonalBars.Add(barObject);
            barObject.transform.SetParent(parent);
        }
        
        public void ClearAnnotations() {
            foreach(var commentary in intersections) {
                Destroy(commentary.gameObject);
            }
            foreach(var verticalBar in diagonalBars) {
                Destroy(verticalBar);
            }
            intersections.Clear();
            diagonalBars.Clear();
        }

        public void ToggleDeleteMode() {
            foreach(var commentary in intersections) {
                commentary.ToggleDeleteButtonVisibility();
            }
        }

        private void DeleteCommentary(MotionData motionData, Core.Commentary commentaryData) {
            var intersectionToLoad = motionData.commentaries.FirstOrDefault(intersection => intersection.fileName == commentaryData.fileName);
            if(intersectionToLoad == null) return;
            
            // delete related audio recordings
            var recordingsPath = FileUtils.GetRecordingsPath();
            var clip = File.ReadAllText(Path.Combine(recordingsPath, intersectionToLoad.fileName));
            var commentaryMotionData = JsonUtility.FromJson<MotionData>(clip);
            foreach(var audioRecording in commentaryMotionData.audioRecordings) {
                var audioRecordingFilePath = Path.Combine(recordingsPath, audioRecording.fileName);
                if(File.Exists(audioRecordingFilePath)) {
                    File.Delete(audioRecordingFilePath);
                }
            }
            
            var commentaryFilePath = Path.Combine(recordingsPath, intersectionToLoad.fileName);
            if(File.Exists(commentaryFilePath)) {
                File.Delete(commentaryFilePath);
            }
            
            motionData.commentaries.Remove(intersectionToLoad);
            
            RecordManager.SaveRecording(motionData, replayManager.GetLoadedFilePath());
        }
    }
}