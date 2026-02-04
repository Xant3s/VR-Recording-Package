using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Diagnostics;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using VRRecorder.Core;
using CompressionLevel = System.IO.Compression.CompressionLevel;
using Debug = UnityEngine.Debug;

namespace VRRecorder.Utils {
    public static class FileUtils {
        private struct JsonSaveMetrics {
            public long serializationTimeMs;
            public long fileWriteTimeMs;
            public long jsonSize;
        }

        private struct RecSaveMetrics {
            public long compressionTimeMs;
            public long fileSize;
            public long audioSize;
        }

        private struct FileLoadMetrics {
            public long readTimeMs;
            public long deserializationTimeMs;
            public long jsonSize;
        }

        private struct ExtractMetrics {
            public long extractionTimeMs;
            public long fileSize;
        }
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
        
        public static void SaveRecording(MotionData motionData, string fileName) {
            var metrics = InnerSaveRecording(motionData, fileName);
            Debug.Log($"[Metrics] {fileName}: JSON Save - Serialization: {metrics.serializationTimeMs}ms, Write: {metrics.fileWriteTimeMs}ms, Size: {FormatFileSize(metrics.jsonSize)}");
        }

        private static JsonSaveMetrics InnerSaveRecording(MotionData motionData, string fileName) {
            var metrics = new JsonSaveMetrics();
            var stopwatch = Stopwatch.StartNew();
            
            var json = JsonConvert.SerializeObject(motionData, new JsonSerializerSettings {
                Formatting = Formatting.Indented,
                ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
                Converters = new List<JsonConverter>{ new Vector3JsonConverter(), new QuaternionJsonConverter() }
            });
            stopwatch.Stop();
            metrics.serializationTimeMs = stopwatch.ElapsedMilliseconds;
            metrics.jsonSize = json.Length;

            stopwatch.Restart();
            var folderPath = GetRecordingsPath();
            Directory.CreateDirectory(folderPath);  // Ensure the directory exists
            var filePath = Path.Combine(folderPath, fileName);
            File.WriteAllText(filePath, json);
            stopwatch.Stop();
            metrics.fileWriteTimeMs = stopwatch.ElapsedMilliseconds;

            return metrics;
        }
        
        public static void SaveToRecFile(MotionData motionData, string fileName) {
            var metrics = InnerSaveToRecFile(motionData, fileName);
            Debug.Log($"[Metrics] {fileName}: .rec Save - Compression & Write: {metrics.compressionTimeMs}ms, .rec Size: {FormatFileSize(metrics.fileSize)}, Audio Size: {FormatFileSize(metrics.audioSize)}");
        }

        private static RecSaveMetrics InnerSaveToRecFile(MotionData motionData, string fileName) {
            var metrics = new RecSaveMetrics();
            var motionDataPath = Path.Combine(GetRecordingsPath(), fileName);
            var recDataPath = motionDataPath.AsRecPath();
            var filePaths = new List<string> { motionDataPath.AsJsonPath() };
            foreach(var audioRecording in motionData.audioRecordings) {
                filePaths.Add(Path.Combine(GetRecordingsPath(), audioRecording.fileName));
            }
            foreach(var commentary in motionData.commentaries) {
                var commentaryFilePath = Path.Combine(GetRecordingsPath(), commentary.fileName);
                filePaths.Add(commentaryFilePath);
                var commentaryMotionData = JsonUtility.FromJson<MotionData>(File.ReadAllText(commentaryFilePath));
                filePaths.Add(Path.Combine(GetRecordingsPath(), commentaryMotionData.audioRecordings[0].fileName));
            }
            foreach(var insertion in motionData.insertions) {
                var insertionFilePath = Path.Combine(GetRecordingsPath(), insertion.fileName);
                filePaths.Add(insertionFilePath);
                var insertionMotionData = JsonUtility.FromJson<MotionData>(File.ReadAllText(insertionFilePath));
                filePaths.Add(Path.Combine(GetRecordingsPath(), insertionMotionData.audioRecordings[0].fileName));
            }

            foreach (var path in filePaths) {
                if (path.EndsWith(".opus") && File.Exists(path)) {
                    metrics.audioSize += new FileInfo(path).Length;
                }
            }

            var stopwatch = Stopwatch.StartNew();
            using(var zipToOpen = new FileStream(recDataPath, FileMode.Create))
            using(var archive = new ZipArchive(zipToOpen, ZipArchiveMode.Create)) {
                foreach(var filePath in filePaths) {
                    if(!File.Exists(filePath)) continue;

                    var entryName = Path.GetFileName(filePath);
                    archive.CreateEntryFromFile(filePath, entryName, CompressionLevel.Optimal);
                }
            }
            stopwatch.Stop();
            
            metrics.compressionTimeMs = stopwatch.ElapsedMilliseconds;
            metrics.fileSize = new FileInfo(recDataPath).Length;
            return metrics;
        }
        
        public static MotionData LoadMotionDataFromRecFile(string filePath) {
            ClearAuxiliaryFiles();
            var extractMetrics = InnerExtractRecFile(filePath);
            var (data, loadMetrics) = InnerLoadMotionDataFromFile(filePath);

            Debug.Log($"[Metrics] {Path.GetFileName(filePath)}: Load Complete - " +
                      $"Extraction: {extractMetrics.extractionTimeMs}ms, " +
                      $"Read: {loadMetrics.readTimeMs}ms, " +
                      $"Deserialization: {loadMetrics.deserializationTimeMs}ms, " +
                      $".rec Size: {FormatFileSize(extractMetrics.fileSize)}");

            return data;
        }

        public static MotionData LoadMotionDataFromFile(string filePath) {
            var (data, metrics) = InnerLoadMotionDataFromFile(filePath);
            Debug.Log($"[Metrics] {Path.GetFileName(filePath)}: JSON Load - Read: {metrics.readTimeMs}ms, Deserialization: {metrics.deserializationTimeMs}ms, Size: {FormatFileSize(metrics.jsonSize)}");
            return data;
        }

        private static (MotionData, FileLoadMetrics) InnerLoadMotionDataFromFile(string filePath) {
            if(filePath.EndsWith(".rec")) filePath = filePath.AsJsonPath();
            var metrics = new FileLoadMetrics();
            
            var stopwatch = Stopwatch.StartNew();
            var clip = File.ReadAllText(filePath);
            stopwatch.Stop();
            metrics.readTimeMs = stopwatch.ElapsedMilliseconds;
            metrics.jsonSize = clip.Length;
            
            stopwatch.Restart();
            var data = JsonConvert.DeserializeObject<MotionData>(clip);
            stopwatch.Stop();
            metrics.deserializationTimeMs = stopwatch.ElapsedMilliseconds;
            
            // Convert array-based data to frame-based for replay
            data.BuildFrameIndex();
            
            return (data, metrics);
        }
        
        public static void ExtractRecFile(string filePath) {
            var metrics = InnerExtractRecFile(filePath);
            Debug.Log($"[Metrics] {Path.GetFileName(filePath)}: Extraction - Time: {metrics.extractionTimeMs}ms, Size: {FormatFileSize(metrics.fileSize)}");
        }

        private static ExtractMetrics InnerExtractRecFile(string filePath) {
            if(filePath.EndsWith(".json")) filePath = filePath.AsRecPath();
            var directory = Path.GetDirectoryName(filePath);
            var metrics = new ExtractMetrics();
            
            var stopwatch = Stopwatch.StartNew();
            var fileInfo = new FileInfo(filePath);
            ZipFile.ExtractToDirectory(filePath, directory);
            stopwatch.Stop();
            metrics.extractionTimeMs = stopwatch.ElapsedMilliseconds;
            metrics.fileSize = fileInfo.Length;

            return metrics;
        }
        
        public static void ClearAuxiliaryFiles() {
            var path = GetRecordingsPath();
            if(!Directory.Exists(path)) return;
            var files = Directory.GetFiles(path);
            foreach(var file in files) {
                if(file.EndsWith(".rec")) continue;
                File.Delete(file);
            }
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

        public static string GenerateFileName() {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH.mm.ss");
            var lastLoadedScene = SceneManager.GetSceneAt(SceneManager.sceneCount - 1);
            var currentSceneName = lastLoadedScene.name.Replace(' ', '_');

            var name = GlobalStateMachine.Instance.State switch {
                GlobalState.Recording           => $"{currentSceneName}_{timestamp}.json",
                GlobalState.RecordingInsertion  => $"insertion_{timestamp}.json",
                GlobalState.RecordingCommentary => $"commentary_{timestamp}.json",
                _                               => throw new Exception("Cannot generate a filename for the current state: " + GlobalStateMachine.Instance.State)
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
            var annotations = isCommentary? originalMotionData.commentaries : originalMotionData.insertions;
            
            var commentaryPath = Path.Combine(GetRecordingsPath(), annotation);
            var commentaryMotionData = JsonUtility.FromJson<MotionData>(File.ReadAllText(commentaryPath));
            var commentaryData = annotations.First(c => c.fileName == annotation);
            RemoveCorrespondingAudioFiles(commentaryMotionData);
            annotations.Remove(commentaryData);
            if(File.Exists(commentaryPath)) File.Delete(commentaryPath);
        }

        public static List<string> GetReplayClipNames() {
            var recordingsPath = GetRecordingsPath();
            EnsureDirectoryExists(recordingsPath);
            var replayClipNames = new List<string>();
            
            foreach(var file in Directory.GetFiles(recordingsPath)) {
                if(Path.GetExtension(file) != ".rec") continue;
                replayClipNames.Add(Path.GetFileNameWithoutExtension(file));
            }
            
            return replayClipNames;
        }

        public static string AsJsonPath(this string path) {
            return $"{Path.GetDirectoryName(path)}/{Path.GetFileNameWithoutExtension(path)}.json";
        }
        
        public static string AsRecPath(this string path) {
            return $"{Path.GetDirectoryName(path)}/{Path.GetFileNameWithoutExtension(path)}.rec";
        }

        private static string FormatFileSize(long bytes) {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024f:F2} KB";
            return $"{bytes / 1024f / 1024f:F2} MB";
        }
    }
}