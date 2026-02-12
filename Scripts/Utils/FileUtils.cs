using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using VRRecorder.Core;
using VRRecorder.Binary;
using Debug = UnityEngine.Debug;

namespace VRRecorder.Utils {
    public static class FileUtils {
        public static string GetRecordingsPath() {
            const string recordingFolderName = "Recordings";
#if UNITY_EDITOR
            return Path.Combine(Application.dataPath, recordingFolderName);
#elif UNITY_ANDROID    
            // Retrieve the root of external storage (e.g., /storage/emulated/0)
            var environment = new AndroidJavaClass("android.os.Environment");
            var externalStorageDir = environment.CallStatic<AndroidJavaObject>("getExternalStorageDirectory");
            var rootPath = externalStorageDir.Call<string>("getAbsolutePath");

            // Create custom folder (this will be alongside system folders like Downloads)
            return Path.Combine(rootPath, recordingFolderName);
#else
            return Path.Combine(Application.persistentDataPath, recordingFolderName);
#endif
        }
        
        #region Binary Format (.binrec)

        private struct BinarySaveMetrics {
            public long serializationTimeMs;
            public long fileWriteTimeMs;
            public long binarySize;
        }

        private struct BinaryLoadMetrics {
            public long readTimeMs;
            public long deserializationTimeMs;
            public long binarySize;
        }

        /// <summary>
        /// Save MotionData to binary format (.binrec file).
        /// This is the new default format replacing JSON+ZIP.
        /// </summary>
        public static void SaveToBinaryFile(MotionData motionData, string fileName) {
            var metrics = InnerSaveToBinaryFile(motionData, fileName);
            Debug.Log($"[Metrics] {fileName}: Binary Save - Serialization: {metrics.serializationTimeMs}ms, Write: {metrics.fileWriteTimeMs}ms, Size: {FormatFileSize(metrics.binarySize)}");
        }

        /// <summary>
        /// Creates a file path for a new streaming recording.
        /// Generates the file name and ensures the recordings directory exists.
        /// </summary>
        public static string CreateStreamingFilePath() {
            var fileName = GenerateFileName();
            var folderPath = GetRecordingsPath();
            Directory.CreateDirectory(folderPath);
            return Path.Combine(folderPath, fileName.AsBinaryPath());
        }

        private static BinarySaveMetrics InnerSaveToBinaryFile(MotionData motionData, string fileName) {
            var metrics = new BinarySaveMetrics();
            var stopwatch = Stopwatch.StartNew();

            var binaryData = BinaryRecordingSerializer.Serialize(motionData);
            stopwatch.Stop();
            metrics.serializationTimeMs = stopwatch.ElapsedMilliseconds;
            metrics.binarySize = binaryData.Length;

            stopwatch.Restart();
            var folderPath = GetRecordingsPath();
            Directory.CreateDirectory(folderPath);
            var filePath = Path.Combine(folderPath, fileName.AsBinaryPath());
            File.WriteAllBytes(filePath, binaryData);
            

            
            stopwatch.Stop();
            metrics.fileWriteTimeMs = stopwatch.ElapsedMilliseconds;

            return metrics;
        }

        /// <summary>
        /// Load MotionData from binary format (.binrec file).
        /// </summary>
        public static MotionData LoadFromBinaryFile(string filePath) {
            var (data, metrics) = InnerLoadFromBinaryFile(filePath);
            Debug.Log($"[Metrics] {Path.GetFileName(filePath)}: Binary Load - Read: {metrics.readTimeMs}ms, Deserialization: {metrics.deserializationTimeMs}ms, Size: {FormatFileSize(metrics.binarySize)}");
            return data;
        }

        private static (MotionData, BinaryLoadMetrics) InnerLoadFromBinaryFile(string filePath) {
            var metrics = new BinaryLoadMetrics();

            var stopwatch = Stopwatch.StartNew();
            var binaryData = File.ReadAllBytes(filePath);
            stopwatch.Stop();
            metrics.readTimeMs = stopwatch.ElapsedMilliseconds;
            metrics.binarySize = binaryData.Length;

            stopwatch.Restart();
            var data = BinaryRecordingSerializer.Deserialize(binaryData);
            stopwatch.Stop();
            metrics.deserializationTimeMs = stopwatch.ElapsedMilliseconds;

            // Populate legacy arrays for ObjectReplay and EventReplay
            data.BuildArraysFromFrames();

            return (data, metrics);
        }

        /// <summary>
        /// Extension method to get binary file path from base name
        /// </summary>
        public static string AsBinaryPath(this string path) {
            if (path.EndsWith(".binrec")) return path;
            var baseName = Path.GetFileNameWithoutExtension(path);
            var directory = Path.GetDirectoryName(path);
            return string.IsNullOrEmpty(directory) 
                ? $"{baseName}.binrec" 
                : Path.Combine(directory, $"{baseName}.binrec");
        }

        #endregion
        
        public static void ClearAuxiliaryFiles() {
            // OBSOLETE: Binary format does not create temporary files.
            // Keeping method signature to satisfy existing calls, but implementation is removed
            // to prevent accidental deletion of valid files (like .opus audio).
        }

        public static void EnsureDirectoryExists(string path) {
            if(!Directory.Exists(path)) {
                Directory.CreateDirectory(path);
            }
        }
        
        public static IEnumerator CopyFileFromStreamingAssets(string relativePath, string targetDirectoryAbsolutePath) {
            var sourcePath = Path.Combine(Application.streamingAssetsPath, relativePath);
            var fileName = Path.GetFileName(sourcePath);
            var destinationPath = Path.Combine(targetDirectoryAbsolutePath, fileName);

            EnsureDirectoryExists(Path.GetDirectoryName(destinationPath));

            var request = UnityWebRequest.Get(sourcePath);
            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success) {
                Debug.LogError($"Failed to read file: {request.error}");
            }
            else {
                File.WriteAllBytes(destinationPath, request.downloadHandler.data);
            }
        }

        public static string GenerateFileName(GlobalState? stateOverride = null) {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
            var lastLoadedScene = SceneManager.GetSceneAt(SceneManager.sceneCount - 1);
            var currentSceneName = lastLoadedScene.name.Replace(' ', '_');

            var state = stateOverride ?? GlobalStateMachine.Instance.State;

            var name = state switch {
                GlobalState.Recording           => $"{currentSceneName}_{timestamp}.binrec",
                GlobalState.RecordingInsertion  => $"insertion_{timestamp}.binrec",
                GlobalState.RecordingCommentary => $"commentary_{timestamp}.binrec",
                _                               => throw new Exception("Cannot generate a filename for the current state: " + state)
            };

            return name;
        }

        public static void RemoveCorrespondingAudioFiles(MotionData motionData) {
            foreach(var audioRecording in motionData.audioRecordings) {
                var audioPath = Path.Combine(GetRecordingsPath(), audioRecording.fileName);
                if(File.Exists(audioPath)) File.Delete(audioPath);
            }
        }

        public static void RemoveAnnotation(MotionData originalMotionData, string annotation, bool isCommentary = true) {
            var replayManager = UnityEngine.Object.FindObjectOfType<ReplayManager>();
            var targetFile = replayManager.GetLoadedFilePath();

            // 1. Update In-Memory Data (so UI reacts immediately if we didn't reload, but we usually reload)
            var annotations = isCommentary? originalMotionData.commentaries : originalMotionData.insertions;
            var commentaryData = annotations.FirstOrDefault(c => c.fileName == annotation);
            if (commentaryData != null) {
                annotations.Remove(commentaryData);
            }

            // 2. Update Disk File (Append-Only Removal)
            BinaryRecordingSerializer.RemoveAnnotation(targetFile, annotation);
        }

        /// <summary>
        /// Loads a recording by name or path, trying .binrec first, then legacy .rec/.json.
        /// </summary>
        /// <summary>
        /// Loads a recording by name or path.
        /// </summary>
        public static (MotionData, string) LoadRecording(string clipNameOrPath) {
            var recordingsPath = GetRecordingsPath();
            string binPath;
            
            if(clipNameOrPath.EndsWith(".binrec")) {
                // If it's a full path or just a filename with extension
                binPath = Path.IsPathRooted(clipNameOrPath) 
                    ? clipNameOrPath 
                    : Path.Combine(recordingsPath, clipNameOrPath);
            } else {
                // It's likely a clip name from the UI (no extension), just append .binrec
                // We avoid Path.ChangeExtension or AsBinaryPath logic because filenames may contain dots (e.g. timestamps)
                binPath = Path.Combine(recordingsPath, $"{clipNameOrPath}.binrec");
            }

            if(File.Exists(binPath)) {
                return (LoadFromBinaryFile(binPath), binPath);
            }

            Debug.LogError($"Could not find recording '{clipNameOrPath}' at path: {binPath}");
            return (null, null);
        }

        public static List<string> GetReplayClipNames() {
            var recordingsPath = GetRecordingsPath();
            EnsureDirectoryExists(recordingsPath);
            var replayClipNames = new List<string>();
            
            foreach(var file in Directory.GetFiles(recordingsPath)) {
                if(file.EndsWith(".binrec")) {
                    replayClipNames.Add(Path.GetFileNameWithoutExtension(file));
                }
            }
            
            return replayClipNames;
        }

        private static string FormatFileSize(long bytes) {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024f:F2} KB";
            return $"{bytes / 1024f / 1024f:F2} MB";
        }
    }
}