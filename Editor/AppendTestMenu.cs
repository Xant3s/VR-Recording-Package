using System.IO;
using UnityEditor;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.Core;
using VRRecorder.Utils;

namespace VRRecorder.Editor {
    public static class AppendTestMenu {
        [MenuItem("VRRecorder/Tests/Run Append Test")]
        public static void RunAppendTest() {
            string tempFolder = Path.Combine(Application.temporaryCachePath, "AppendTests");
            if(Directory.Exists(tempFolder)) Directory.Delete(tempFolder, true);
            Directory.CreateDirectory(tempFolder);
            string testFilePath = Path.Combine(tempFolder, "base_recording.binrec");

            try {
                // 1. Create Base Recording
                var baseData = new MotionData {
                    savegameId = "base_save",
                    framesPerSecond = 30,
                    totalFrameCount = 10,
                    clipLengthInSeconds = 1.0f,
                    firstFrameTimestamp = 0,
                    lastFrameTimestamp = 1.0f
                };
                for(int i=0; i<10; i++) {
                    baseData.frames.Add(new VRRecorder.Core.Frame { timestamp = i * 0.1f });
                }

                FileUtils.SaveToBinaryFile(baseData, testFilePath);
                long baseSize = new FileInfo(testFilePath).Length;
                
                if(!File.Exists(testFilePath)) {
                    Debug.LogError("Base file not created!");
                    return;
                }
                Debug.Log($"Base recording created. Size: {baseSize} bytes");

                // 2. Create Annotation Data
                var annotationData = new MotionData {
                    framesPerSecond = 30,
                    totalFrameCount = 5,
                    clipLengthInSeconds = 0.5f,
                    firstFrameTimestamp = 2.0f, 
                };
                for(int i=0; i<5; i++) {
                    annotationData.frames.Add(new VRRecorder.Core.Frame { timestamp = i * 0.1f });
                    annotationData.audioRecordings.Add(new VRRecorder.Core.AudioRecording { 
                        timestamp = i * 0.1f, 
                        durationInSeconds = 0.1f, 
                        fileName = "audio.opus", 
                        data = new byte[100] // Dummy audio data
                    });
                }

                // 3. Append Annotation
                string annotationName = "commentary_1";
                BinaryRecordingSerializer.AppendRecording(testFilePath, annotationData, BinaryRecordingSerializer.AnnotationType.Commentary, annotationName);

                long appendedSize = new FileInfo(testFilePath).Length;
                Debug.Log($"Recording appended. Size: {appendedSize} bytes (+{appendedSize - baseSize})");
                
                if(appendedSize <= baseSize) {
                    Debug.LogError("File size did not increase!");
                    return;
                }

                // 4. Verify Content
                var loadedData = FileUtils.LoadFromBinaryFile(testFilePath);
                if(loadedData.commentaries.Count != 1) {
                    Debug.LogError($"Expected 1 commentary, found {loadedData.commentaries.Count}");
                    return;
                }
                var comm = loadedData.commentaries[0];
                if(comm.fileName != annotationName) {
                    Debug.LogError($"Expected name {annotationName}, found {comm.fileName}");
                    return;
                }
                if(comm.chunkIds.Count == 0) {
                     Debug.LogError("Annotation has no chunk IDs!");
                     return;
                }
                Debug.Log($"Verification Successful: Annotation '{comm.fileName}' found with {comm.chunkIds.Count} chunks.");

                // 5. Remove Annotation
                BinaryRecordingSerializer.RemoveAnnotation(testFilePath, annotationName);

                long removedSize = new FileInfo(testFilePath).Length;
                Debug.Log($"Annotation removed. Size: {removedSize} bytes");
                
                if(removedSize < appendedSize) {
                     Debug.LogWarning("File size decreased? (Unexpected for append-only, but allowed if overwriting index)");
                }

                var loadedAfterRemove = FileUtils.LoadFromBinaryFile(testFilePath);
                if(loadedAfterRemove.commentaries.Count != 0) {
                    Debug.LogError($"Expected 0 commentaries, found {loadedAfterRemove.commentaries.Count}");
                    return;
                }
                
                Debug.Log("Test PASSED: Annotation removed successfully from metadata.");

            } catch (System.Exception e) {
                Debug.LogError($"Test Failed: {e.Message}\n{e.StackTrace}");
            } finally {
                // Cleanup
                // if (Directory.Exists(tempFolder)) Directory.Delete(tempFolder, true);
            }
        }
    }
}
