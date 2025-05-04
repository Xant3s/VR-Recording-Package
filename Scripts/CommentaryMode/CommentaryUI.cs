using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Commentary {
    public class CommentaryUI : MonoBehaviour {
        [SerializeField] private ReplayManager replayManager;
        [SerializeField] private GameObject annotationPrefab;
        [SerializeField] private GameObject verticalBarPrefab;
        [SerializeField] private Slider timeSlider;
        private readonly List<Annotation> commentaries = new();
        private readonly List<GameObject> verticalBars = new();
        private float minX;
        private float maxX;
        
        
        private void Awake() {
            var timeSliderRectTransform = timeSlider.GetComponent<RectTransform>();
            minX = timeSliderRectTransform.anchoredPosition.x - timeSliderRectTransform.rect.width / 2;
            maxX = timeSliderRectTransform.anchoredPosition.x + timeSliderRectTransform.rect.width / 2;
        }
        
        public void CreateAnnotations(MotionData motionData) {
            foreach(var commentaryData in motionData.commentaries) {
                var normalizedStartTime = commentaryData.timestamp / motionData.clipLengthInSeconds;
                var normalizedEndTime = (commentaryData.timestamp + commentaryData.durationInSeconds) / motionData.clipLengthInSeconds;
                var annotationObject = Instantiate(annotationPrefab, transform);
                var minXPos = Mathf.Lerp(minX, maxX, normalizedStartTime);
                var maxXPos = Mathf.Lerp(minX, maxX, normalizedEndTime);
                var rectTransform = annotationObject.GetComponent<RectTransform>();
                var width = maxXPos - minXPos;
                var centerX = minXPos + (width / 2.0f);
                rectTransform.anchoredPosition = new Vector2(centerX, rectTransform.anchoredPosition.y);
                rectTransform.sizeDelta = new Vector2(width, rectTransform.sizeDelta.y);
                var commentary = annotationObject.GetComponent<Annotation>();
                commentary.SetDeleteFunction(() => DeleteCommentary(motionData, commentaryData));
                commentary.normalizedTimestamp = commentaryData.timestamp / motionData.clipLengthInSeconds;
                commentaries.Add(commentary);
                
                var startBarObject = Instantiate(verticalBarPrefab, transform);
                var endBarObject = Instantiate(verticalBarPrefab, transform);
                var startBarRectTransform = startBarObject.GetComponent<RectTransform>();
                var endBarRectTransform = endBarObject.GetComponent<RectTransform>();
                var startBarXPosition = Mathf.Lerp(minX, maxX, normalizedStartTime) + startBarRectTransform.rect.width / 2;
                startBarRectTransform.anchoredPosition = new Vector2(startBarXPosition, startBarRectTransform.anchoredPosition.y);
                var endBarXPosition = Mathf.Lerp(minX, maxX, normalizedEndTime) - endBarRectTransform.rect.width / 2;
                endBarRectTransform.anchoredPosition = new Vector2(endBarXPosition, endBarRectTransform.anchoredPosition.y);
                startBarObject.transform.SetParent(commentary.transform);
                endBarObject.transform.SetParent(commentary.transform);
                verticalBars.Add(startBarObject);
                verticalBars.Add(endBarObject);
            }
        }
        
        public void ClearAnnotations() {
            foreach(var commentary in commentaries) {
                Destroy(commentary.gameObject);
            }
            foreach(var verticalBar in verticalBars) {
                Destroy(verticalBar);
            }
            commentaries.Clear();
            verticalBars.Clear();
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
            
            // delete file
            var commentaryFilePath = Path.Combine(recordingsPath, commentaryToLoad.fileName);
            if(File.Exists(commentaryFilePath)) {
                File.Delete(commentaryFilePath);
            }
            
            // remove from motion data
            motionData.commentaries.Remove(commentaryToLoad);
            
            // save
            RecordManager.SaveRecording(motionData, replayManager.GetLoadedFilePath());
        }
    }
}