using System;
using System.IO;
using System.Linq;
using VRRecorder.Bookmarks;
using VRRecorder.EventRecording;
using VRRecorder.ObjectRecording;
using UnityEngine;
using UnityEngine.InputSystem;
using VRRecorder.AudioRecording;
using VRRecorder.Utils;

namespace VRRecorder.Core {
    public class RecordManager: MonoBehaviour {
        [SerializeField] private GameObject recordingIndicator;
        [SerializeField] private Transform leftHand;
        [SerializeField] private Transform rightHand;
        [SerializeField] private ObjectRecorder objectRecorder;
        [SerializeField] private InputActionProperty recordButton;
        [SerializeField] private InputActionProperty leftPinchAction;
        [SerializeField] private InputActionProperty rightPinchAction;
        [SerializeField] private InputActionProperty leftFistAction;
        [SerializeField] private InputActionProperty rightFistAction;
        
        [Range(1, 144)] public int framesPerSecond = 30;
        
        public bool IsRecording { get; private set; }

        private FixedFrameTime fixedFrameTime;
        private EventRecorder eventRecorder;
        private BookmarkRecorder bookmarkRecorder;
        private AudioRecorder audioRecorder;
        private MotionData motionData = new();
        private float startTime;
        

        private void Awake() {
            eventRecorder = FindObjectOfType<EventRecorder>();
            bookmarkRecorder = FindObjectOfType<BookmarkRecorder>();
            audioRecorder = FindObjectOfType<AudioRecorder>();
            fixedFrameTime = new FixedFrameTime(framesPerSecond);
            fixedFrameTime.SetCallback(RecordFrame);
        }
        
        private void Start() {
            recordButton.action.Enable();
            recordButton.action.performed += _ => ToggleRecording();
            leftPinchAction.action.Enable();
            rightPinchAction.action.Enable();
            leftFistAction.action.Enable();
            rightFistAction.action.Enable();
        }
        
        private void Update() {
            if(!IsRecording) return;
            fixedFrameTime.Update();
        }
        
        private void ToggleRecording() {
            IsRecording = !IsRecording;
            if(IsRecording) StartRecording();
            else StopRecording();
        }

        public void StartRecording() {
            if(recordingIndicator) recordingIndicator.SetActive(true);
            startTime = Time.time;
            motionData = new MotionData();
            if(objectRecorder != null) objectRecorder.StartRecording(motionData);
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
            if(audioRecorder) {
                var availableTimestamps = GetEitherValidTrajectory().keyframes.Select(keyframe => keyframe.timestamp).ToList();
                audioRecorder.CollectAudioRecordings(motionData, availableTimestamps, startTime);
            }
            
            // TODO: for testing only
            var replayManager = FindObjectOfType<ReplayManager>();
            replayManager?.SetMotionData(motionData);
            replayManager?.TogglePlayState();
            
            SaveRecording();
        }

        public void RecordFrame() {
            var timestamp = Time.time - startTime;
            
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
            
            if(objectRecorder) objectRecorder.RecordFrame(motionData, timestamp);
            if(eventRecorder) eventRecorder.CollectEvents(motionData, timestamp);
            if(bookmarkRecorder) bookmarkRecorder.CollectBookmarks(motionData, timestamp);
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