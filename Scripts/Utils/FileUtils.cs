using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;
using VRRecorder.Core;
using CompressionLevel = System.IO.Compression.CompressionLevel;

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
        
        public static void SaveRecording(MotionData motionData, string fileName) {
            var json = JsonConvert.SerializeObject(motionData, new JsonSerializerSettings {
                Formatting = Formatting.Indented,
                ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
                Converters = new List<JsonConverter>{ new Vector3JsonConverter(), new QuaternionJsonConverter() }
            });
            var folderPath = GetRecordingsPath();
            Directory.CreateDirectory(folderPath);  // Ensure the directory exists (CreateDirectory does nothing if it already exists)
            var filePath = Path.Combine(folderPath, fileName);
            File.WriteAllText(filePath, json);
        }
        
        public static void SaveToRecFile(MotionData motionData, string fileName) {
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

            using(var zipToOpen = new FileStream(recDataPath, FileMode.Create))
            using(var archive = new ZipArchive(zipToOpen, ZipArchiveMode.Create)) {
                foreach(var filePath in filePaths) {
                    if(!File.Exists(filePath)) continue;

                    var entryName = Path.GetFileName(filePath);
                    archive.CreateEntryFromFile(filePath, entryName, CompressionLevel.Optimal);
                }
            }
        }
        
        public static MotionData LoadMotionDataFromRecFile(string filePath) {
            ClearAuxiliaryFiles();
            ExtractRecFile(filePath);
            return LoadMotionDataFromFile(filePath);
        }

        public static MotionData LoadMotionDataFromFile(string filePath) {
            if(filePath.EndsWith(".rec")) filePath = filePath.AsJsonPath();
            var clip = File.ReadAllText(filePath);
            return JsonConvert.DeserializeObject<MotionData>(clip);
        }
        
        public static void ExtractRecFile(string filePath) {
            if(filePath.EndsWith(".json")) filePath = filePath.AsRecPath();
            var directory = Path.GetDirectoryName(filePath);
            ZipFile.ExtractToDirectory(filePath, directory);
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
    }
}