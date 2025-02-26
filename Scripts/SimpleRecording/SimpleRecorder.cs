using System;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;

namespace VRRecorder.SimpleRecording {
    public class SimpleRecorder : Recorder {
        [SerializeField] private Transform leftHand;
        [SerializeField] private Transform rightHand;
        [SerializeField] private InputActionProperty leftPinchAction;
        [SerializeField] private InputActionProperty rightPinchAction;
        [SerializeField] private InputActionProperty leftFistAction;
        [SerializeField] private InputActionProperty rightFistAction;
        private MotionData motionData = new();
        private float startTime;


        private void Start() {
            leftPinchAction.action.Enable();
            rightPinchAction.action.Enable();
            leftFistAction.action.Enable();
            rightFistAction.action.Enable();
        }

        public override void StartRecording() {
            startTime = Time.time;
            motionData = new MotionData();  // Reset the motion data.
        }

        public override void StopRecording() {
            motionData.framesPerSecond = framesPerSecond;
            var eitherTrajectory = GetEitherValidTrajectory();
            motionData.clipLengthInSeconds = eitherTrajectory.keyframes.Count / ((float)framesPerSecond);
            FindObjectOfType<SimpleReplay>()?.SetMotionData(motionData);
            SaveRecording();
        }

        public override void RecordFrame() {
            if(leftHand) {
                motionData.leftHandTrajectory.keyframes.Add(new Keyframe {
                    timestamp = Time.time - startTime,
                    position = leftHand.position,
                    rotation = leftHand.rotation,
                    animationName = GetHandState(leftPinchAction, leftFistAction)
                });
            }     
            if(rightHand) {
                motionData.rightHandTrajectory.keyframes.Add(new Keyframe {
                    timestamp = Time.time - startTime,
                    position = rightHand.position,
                    rotation = rightHand.rotation,
                    animationName = GetHandState(rightPinchAction, rightFistAction)
                });
            }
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
#if UNITY_EDITOR
            var folderPath = Path.Combine(Application.dataPath, "Recordings");
#elif UNITY_ANDROID    
            // Get the Downloads directory using Android's Environment API
            var environment = new AndroidJavaClass("android.os.Environment");
            var downloadsDir = environment.CallStatic<AndroidJavaObject>(
                "getExternalStoragePublicDirectory", 
                environment.GetStatic<string>("DIRECTORY_DOWNLOADS")
            );
            var downloadsPath = downloadsDir.Call<string>("getAbsolutePath");
            folderPath = Path.Combine(downloadsPath, "Recordings");
#else
            var folderPath = Path.Combine(Application.persistentDataPath, "Recordings");
#endif       
            
            Directory.CreateDirectory(folderPath);  // Ensure the directory exists (CreateDirectory does nothing if it already exists)
            var filePath = Path.Combine(folderPath, fileName);
            File.WriteAllText(filePath, json);
        }
        
        // Return the trajectory that has more keyframes. They should either have the same number of keyframes or one of them should have 0.
        private Trajectory GetEitherValidTrajectory() {
            if(motionData.leftHandTrajectory == null && motionData.rightHandTrajectory == null) return null;
            if(motionData.leftHandTrajectory?.keyframes.Count > motionData.rightHandTrajectory?.keyframes.Count) {
                return motionData.leftHandTrajectory;
            }
            return motionData.rightHandTrajectory;
        }
    }
}