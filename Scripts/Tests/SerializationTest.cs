using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.Core;

namespace VRRecorder.Tests {
    public class SerializationTest : MonoBehaviour {
        public bool runOnStart = true;

        private void Start() {
            if (runOnStart) {
                RunTest();
            }
        }

        [ContextMenu("Run Test")]
        public void RunTest() {
            Debug.Log("[SerializationTest] Starting Test...");
            
            // 1. Create Mock Data
            var originalData = CreateMockData();
            
            // 2. Serialize
            byte[] bytes = null;
            try {
                bytes = BinaryRecordingSerializer.Serialize(originalData);
                Debug.Log($"[SerializationTest] Serialized {bytes.Length} bytes.");
            }
            catch (Exception e) {
                Debug.LogError($"[SerializationTest] Serialization Failed: {e}");
                return;
            }

            // 3. Deserialize
            MotionData loadedData = null;
            try {
                loadedData = BinaryRecordingSerializer.Deserialize(bytes);
                Debug.Log("[SerializationTest] Deserialized data.");
            }
            catch (Exception e) {
                Debug.LogError($"[SerializationTest] Deserialization Failed: {e}");
                return;
            }

            // 4. Verify
            VerifyData(originalData, loadedData);
        }

        private MotionData CreateMockData() {
            var data = new MotionData();
            data.savegameId = "test_save_1";
            data.framesPerSecond = 30;
            data.firstFrameTimestamp = 0;
            
            // Add frames
            for (int i = 0; i < 150; i++) { // Enough for 2 batches (100 is limit)
                float time = i * (1f / 30f);
                var frame = new Core.Frame { timestamp = time };
                
                // Add Hand Data
                frame.leftHand = new Core.HandData {
                    position = new Vector3(Mathf.Sin(time), 1, 0),
                    rotation = Quaternion.identity,
                    animationName = "open"
                };
                
                data.frames.Add(frame);
                data.lastFrameTimestamp = time;
            }
            data.totalFrameCount = data.frames.Count;

            // Add Audio
            data.audioRecordings.Add(new Core.AudioRecording {
                fileName = "test_audio.opus",
                timestamp = 0.5f,
                durationInSeconds = 1.0f,
                data = new byte[128] // Mock audio data
            });

            return data;
        }

        private void VerifyData(MotionData original, MotionData loaded) {
            bool passed = true;

            if (original.savegameId != loaded.savegameId) {
                Debug.LogError($"SavegameID mismatch: {original.savegameId} vs {loaded.savegameId}");
                passed = false;
            }
            
            if (original.frames.Count != loaded.frames.Count) {
                Debug.LogError($"Frame count mismatch: {original.frames.Count} vs {loaded.frames.Count}");
                passed = false;
            } else {
                // Check sample frame
                var f1 = original.frames[10];
                var f2 = loaded.frames[10];
                if (!Mathf.Approximately(f1.timestamp, f2.timestamp)) {
                     Debug.LogError($"Frame timestamp mismatch: {f1.timestamp} vs {f2.timestamp}");
                     passed = false;
                }
                if (f1.leftHand.position != f2.leftHand.position) {
                    Debug.LogError($"Left Hand Pos mismatch: {f1.leftHand.position} vs {f2.leftHand.position}");
                    passed = false;
                }
            }

            if (original.audioRecordings.Count != loaded.audioRecordings.Count) {
                Debug.LogError($"Audio count mismatch: {original.audioRecordings.Count} vs {loaded.audioRecordings.Count}");
                passed = false;
            }

            if (passed) {
                Debug.Log("<color=green>[SerializationTest] TEST PASSED!</color>");
            } else {
                Debug.LogError("[SerializationTest] TEST FAILED!");
            }
        }
    }
}
