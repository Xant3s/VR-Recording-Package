using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using VRRecorder.Core;
using VRRecorder.Binary;
using Debug = UnityEngine.Debug;
using Metadata = VRRecorder.Core.Metadata;

namespace VRRecorder.Utils {
    public static class FileUtils {
        public static string GetRecordingsPath() {
            const string recordingFolderName = "Recordings";
#if UNITY_EDITOR
            return Path.Combine(Application.dataPath, recordingFolderName);
#elif UNITY_ANDROID
            var environment = new AndroidJavaClass("android.os.Environment");
            var externalStorageDir = environment.CallStatic<AndroidJavaObject>("getExternalStorageDirectory");
            var rootPath = externalStorageDir.Call<string>("getAbsolutePath");

            return Path.Combine(rootPath, recordingFolderName);
#else
            return Path.Combine(Application.persistentDataPath, recordingFolderName);
#endif
        }

        public static string GetPerfLogPath() {
#if UNITY_EDITOR
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(projectRoot, "Logs");
#elif UNITY_ANDROID
            var environment = new AndroidJavaClass("android.os.Environment");
            var externalStorageDir = environment.CallStatic<AndroidJavaObject>("getExternalStorageDirectory");
            var rootPath = externalStorageDir.Call<string>("getAbsolutePath");
            return Path.Combine(rootPath, "Logs");
#else
            return Path.Combine(Application.persistentDataPath, "Logs");
#endif
        }

        #region Binary Format (.rec)

        /// <summary>
        /// Creates a file path for a new streaming recording.
        /// Generates the file name and ensures the recordings directory exists.
        /// </summary>
        public static string CreateStreamingFilePath() {
            var fileName = GenerateFileName();
            var folderPath = GetRecordingsPath();
            Directory.CreateDirectory(folderPath);
            return Path.Combine(folderPath, fileName);
        }

        /// <summary>
        /// Load metadata from binary format (.rec file) using streaming reader.
        /// Returns both the metadata and the reader (which must be kept alive for streaming).
        /// </summary>
        public static async Task<(Metadata, StreamingRecordingReader)> LoadFromBinaryFile(string filePath) {
            var reader = new StreamingRecordingReader(filePath);
            var data = await reader.Open();
            return (data, reader);
        }

        #endregion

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

            if(request.result != UnityWebRequest.Result.Success) {
                Debug.LogError($"Failed to read file: {request.error}");
            }
            else {
                File.WriteAllBytes(destinationPath, request.downloadHandler.data);
            }
        }

        private static string GenerateFileName() {
            var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
            var lastLoadedScene = SceneManager.GetSceneAt(SceneManager.sceneCount - 1);
            var currentSceneName = lastLoadedScene.name.Replace(' ', '_');
            return $"{currentSceneName}_{timestamp}.rec";
        }

        public static async Task RemoveAnnotation(Metadata originalMetadata, string streamId, bool isVoiceover = true) {
            var replayManager = UnityEngine.Object.FindObjectOfType<ReplayManager>();
            var targetFile = replayManager.GetLoadedFilePath();

            // 1. Update In-Memory Data (so UI reacts immediately if we didn't reload, but we usually reload)
            var annotations = isVoiceover ? originalMetadata.Voiceovers : originalMetadata.BranchingRecordings;
            var voiceoverData = annotations.FirstOrDefault(c => c.streamId == streamId);
            if(voiceoverData != null) {
                annotations.Remove(voiceoverData);
            }

            // 2. Update Disk File (Append-Only Removal)
            await AnnotationRemover.RemoveAnnotation(targetFile, streamId);
        }

        /// <summary>
        /// Loads a recording by name or path.
        /// Returns metadata, file path, and the StreamingRecordingReader for lazy audio loading.
        /// </summary>
        public static async Task<(Metadata, string, StreamingRecordingReader)> LoadRecording(string clipNameOrPath) {
            var recordingsPath = GetRecordingsPath();
            string binPath;

            if(clipNameOrPath.EndsWith(".rec")) {
                // If it's a full path or just a filename with extension
                binPath = Path.IsPathRooted(clipNameOrPath)
                    ? clipNameOrPath
                    : Path.Combine(recordingsPath, clipNameOrPath);
            }
            else {
                // It's likely a clip name from the UI (no extension), just append .rec
                // We avoid Path.ChangeExtension or AsBinaryPath logic because filenames may contain dots (e.g. timestamps)
                binPath = Path.Combine(recordingsPath, $"{clipNameOrPath}.rec");
            }

            if(File.Exists(binPath)) {
                var (data, reader) = await LoadFromBinaryFile(binPath);
                return (data, binPath, reader);
            }

            Debug.LogError($"Could not find recording '{clipNameOrPath}' at path: {binPath}");
            return (null, null, null);
        }

        public static List<string> GetReplayClipNames(string sceneFilter = null) {
            var recordingsPath = GetRecordingsPath();
            EnsureDirectoryExists(recordingsPath);
            var replayClipNames = new List<string>();

            foreach(var file in Directory.GetFiles(recordingsPath)) {
                if(!file.EndsWith(".rec")) continue;
                if(!BinaryFileIO.IsValidRecording(file)) {
                    MarkFileAsCorrupted(file);
                    continue;
                }
                var fileName = Path.GetFileNameWithoutExtension(file);
                if(sceneFilter != null && !fileName.StartsWith(sceneFilter + "_")) continue;
                replayClipNames.Add(fileName);
            }

            return replayClipNames;
        }

        private static void MarkFileAsCorrupted(string filePath) {
            var corruptedPath = filePath + ".corrupted";
            try {
                File.Move(filePath, corruptedPath);
            }
            catch {
                /* ignore if rename fails */
            }
        }
    }
}