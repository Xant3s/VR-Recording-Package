using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Bookmarks;
using EventRecording;
using UnityEngine;
using UnityEngine.InputSystem;
using VRRecorder.AudioRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class SimpleRecorder: MonoBehaviour {
        [SerializeField] private GameObject recordingIndicator;
        [SerializeField] private Transform leftHand;
        [SerializeField] private Transform rightHand;
        [SerializeField] private Transform[] recordTransforms;
        [SerializeField] private InputActionProperty leftPinchAction;
        [SerializeField] private InputActionProperty rightPinchAction;
        [SerializeField] private InputActionProperty leftFistAction;
        [SerializeField] private InputActionProperty rightFistAction;
        
        [HideInInspector] public int framesPerSecond;

        private EventRecorder eventRecorder;
        private BookmarkRecorder bookmarkRecorder;
        private AudioRecorder audioRecorder;
        private MotionData motionData = new();
        private float startTime;
        

        private void Awake() {
            eventRecorder = FindObjectOfType<EventRecorder>();
            bookmarkRecorder = FindObjectOfType<BookmarkRecorder>();
            audioRecorder = FindObjectOfType<AudioRecorder>();
        }
        
        private void Start() {
            leftPinchAction.action.Enable();
            rightPinchAction.action.Enable();
            leftFistAction.action.Enable();
            rightFistAction.action.Enable();
        }

        public void StartRecording() {
            if(recordingIndicator) recordingIndicator.SetActive(true);
            startTime = Time.time;
            motionData = new MotionData {   // Reset the motion data.
                recordedObjectTrajectories = new List<Trajectory>(recordTransforms.Length)
            };  
            for(var i = 0; i < recordTransforms.Length; i++) {
                motionData.recordedObjectTrajectories.Add(new Trajectory());
            }
            if(audioRecorder) audioRecorder.allowAudioRecording = true;
        }

        public void StopRecording() {
            if(recordingIndicator) recordingIndicator.SetActive(false);
            if(audioRecorder) {
                if(audioRecorder.IsRecording) audioRecorder.StopRecordingAndSave();
                audioRecorder.allowAudioRecording = false;
            }
            motionData.framesPerSecond = framesPerSecond;
            var eitherTrajectory = GetEitherValidTrajectory();
            motionData.clipLengthInSeconds = eitherTrajectory.keyframes.Count / ((float)framesPerSecond);
            FindObjectOfType<SimpleReplay>()?.SetMotionData(motionData);
            AddAudioRecordings();
            
            // TODO: for testing only
            FindObjectOfType<SimpleReplay>()?.TogglePlayState();
            
            SaveRecording();
        }

        public void RecordFrame() {
            if(leftHand) {
                motionData.leftHandTrajectory.keyframes.Add(new HandKeyframe {
                    timestamp = Time.time - startTime,
                    position = leftHand.position,
                    rotation = leftHand.rotation,
                    animationName = GetHandState(leftPinchAction, leftFistAction)
                });
            }     
            if(rightHand) {
                motionData.rightHandTrajectory.keyframes.Add(new HandKeyframe {
                    timestamp = Time.time - startTime,
                    position = rightHand.position,
                    rotation = rightHand.rotation,
                    animationName = GetHandState(rightPinchAction, rightFistAction)
                });
            }
            
            if(recordTransforms != null) {
                for(var i = 0; i < recordTransforms.Length; i++) {
                    var recordTransform = recordTransforms[i];
                    motionData.recordedObjectTrajectories[i].keyframes.Add(new Keyframe {
                        timestamp = Time.time - startTime,
                        position = recordTransform.position,
                        rotation = recordTransform.rotation
                    });
                }
            }

            if(eventRecorder != null) {
                var eventKeyframe = new EventKeyframe {
                    timestamp = Time.time - startTime
                };
                eventKeyframe.eventIds.AddRange(eventRecorder.GetCachedEventIds());
                motionData.eventList.eventKeyframes.Add(eventKeyframe);
                eventRecorder.ClearCachedEvents();
            }
            
            if(bookmarkRecorder != null) {
                var cachedTimestamps = bookmarkRecorder.GetCachedTimestamps();
                foreach(var _ in cachedTimestamps) {
                    var bookmark = new Bookmark {
                        timestamp = Time.time - startTime
                    };
                    motionData.bookmarks.Add(bookmark);
                }
                bookmarkRecorder.ClearCachedTimestamps();
            }
        }

        private void AddAudioRecordings() { 
            if(audioRecorder == null) return;
            var audioRecordings = audioRecorder.GetAudioRecordings();
            foreach(var audioRecording in audioRecordings) {
                var newAudioRecording = new AudioRecording {
                    timestamp = GetClosestTimestamp(audioRecording.timestamp - startTime),
                    durationInSeconds = audioRecording.durationInSeconds,
                    fileName = audioRecording.fileName
                };
                motionData.audioRecordings.Add(newAudioRecording);
            }
            audioRecorder.ClearAudioRecordings();
        }
        
        private float GetClosestTimestamp(float targetTimestamp) {
            var closestTimestamp = 0f;
            var timestamps = GetEitherValidTrajectory().keyframes.Select(keyframe => keyframe.timestamp);
            foreach(var timestamp in timestamps) {
                if(Mathf.Abs(timestamp - targetTimestamp) < Mathf.Abs(closestTimestamp - targetTimestamp)) {
                    closestTimestamp = timestamp;
                }
            }
            return closestTimestamp;
        }

        private string GetHandState(InputActionProperty pinchAction, InputActionProperty fistAction) {
            if(pinchAction.action.IsPressed())
                return "pinch";
            if(fistAction.action.IsPressed())
                return "fist";
            return "open";
        }

        public void SaveRecording() {
            var json = JsonUtility.ToJson(motionData, true);
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            var fileName = $"recording_{timestamp}.json";
            var folderPath = FileUtils.GetRecordingsPath();
            Directory.CreateDirectory(folderPath);  // Ensure the directory exists (CreateDirectory does nothing if it already exists)
            var filePath = Path.Combine(folderPath, fileName);
            File.WriteAllText(filePath, json);
        }
        
        // Return the trajectory that has more keyframes. They should either have the same number of keyframes or one of them should have 0.
        private HandTrajectory GetEitherValidTrajectory() {
            if(motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) return null;
            if(motionData.leftHandTrajectory?.keyframes.Count > motionData.rightHandTrajectory?.keyframes.Count) {
                return motionData.leftHandTrajectory;
            }
            return motionData.rightHandTrajectory;
        }
    }
}