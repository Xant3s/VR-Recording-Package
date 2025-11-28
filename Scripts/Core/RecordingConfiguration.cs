using System;
using UnityEngine;
using VRRecorder.UI;
using VRRecorder.Utils;
using Object = UnityEngine.Object;

namespace VRRecorder.Core {
    public class RecordingConfiguration {
        public bool recordObjects = true;
        public bool recordGestures = true;
        public bool recordAudio = false;
        public bool recordEvents = true;
        public bool recordBookmarks = true;
        
        
        public Action<MotionData, float> saveStrategy = SaveAsNewRecording;
        

        public static RecordingConfiguration DefaultConfiguration => new();
        
        public static RecordingConfiguration CommentaryConfiguration => new() {
            recordObjects = false,
            recordGestures = true,
            recordAudio = true,
            recordEvents = false,
            recordBookmarks = false,
            saveStrategy = SaveAsCommentary
        };

        public static RecordingConfiguration InsertionConfiguration => new() {
            recordObjects = true,
            recordGestures = true,
            recordAudio = true,
            recordEvents = true,
            recordBookmarks = true,
            saveStrategy = SaveAsInsertion
        };

        private static void SaveAsNewRecording(MotionData motionData, float startTimeInReplayClip) {
            Debug.Log("save as a new recording");
            var fileName = FileUtils.GenerateFileName();
            FileUtils.SaveRecording(motionData, fileName);
            FileUtils.SaveToRecFile(motionData, fileName);
        }

        private static void SaveAsInsertion(MotionData motionData, float startTimeInReplayClip) {
            var replayManager = Object.FindObjectOfType<ReplayManager>();
            var fileName = FileUtils.GenerateFileName();
            
            Debug.Log("Save as insertion");
            var originalMotionData = replayManager.GetMotionData();
            originalMotionData.insertions.Add(new Commentary {
                timestamp = startTimeInReplayClip,
                durationInSeconds = motionData.clipLengthInSeconds,
                fileName = fileName
            });
                    
            SaveAnnotationAndOriginal(motionData, originalMotionData, fileName);
        }

        private static void SaveAsCommentary(MotionData motionData, float startTimeInReplayClip) {
            var replayManager = Object.FindObjectOfType<ReplayManager>();
            var fileOverwriteDialog = Object.FindObjectOfType<FileOverwriteDialog>();
            var fileName = FileUtils.GenerateFileName();

            Debug.Log("save as commentary");
            var originalMotionData = replayManager.GetMotionData();
            var newCommentary = new Commentary {
                timestamp = startTimeInReplayClip,
                durationInSeconds = motionData.clipLengthInSeconds,
                fileName = fileName
            };
                    
            var hasOverlap = MotionDataUtils.CheckHasOverlap(newCommentary, originalMotionData);
            if(hasOverlap) {
                fileOverwriteDialog.ShowDialog(answer => HandleCommentaryOverwrite(answer, originalMotionData, motionData, newCommentary, fileName));
            }
            else {
                originalMotionData.commentaries.Add(newCommentary);
                SaveAnnotationAndOriginal(motionData, originalMotionData, fileName);
            }
        }
        
        private static void HandleCommentaryOverwrite(OverwriteResolution resolution, MotionData originalMotionData,
            MotionData motionData, Commentary newCommentary, string fileName) {
            if(resolution == OverwriteResolution.OverwriteExisting) {
                OverwriteExistingCommentaries(newCommentary, fileName, motionData, originalMotionData);
            }
            else {
                FileUtils.RemoveCorrespondingAudioFiles(motionData);
            }
        }

        private static void OverwriteExistingCommentaries(Commentary newCommentary, string fileName, MotionData annotationData, MotionData originalMotionData) {
            var overlappingCommentaries = MotionDataUtils.GetOverlappingCommentaries(newCommentary, originalMotionData);
            
            foreach(var commentary in overlappingCommentaries) {
                FileUtils.RemoveCommentary(originalMotionData, commentary);
            }

            originalMotionData.commentaries.Add(newCommentary);
            SaveAnnotationAndOriginal(annotationData, originalMotionData, fileName);
        }
        
        private static void SaveAnnotationAndOriginal(MotionData annotationData, MotionData originalData, string fileName) {
            var replayManager = Object.FindObjectOfType<ReplayManager>();   // TODO: extract
            FileUtils.SaveRecording(annotationData, fileName);
            FileUtils.SaveRecording(originalData, replayManager.GetLoadedFilePath().AsJsonPath());
            FileUtils.SaveToRecFile(originalData, replayManager.GetLoadedFilePath().AsRecPath());
        }
    }


    public class ReplayConfiguration {
        public bool replayObjects = true;
        public bool replayGestures = true;
        public bool replayAudio = true;
        public bool replayEvents = true;
        public bool replayBookmarks = true;
        public bool replayAnnotationGestures = false;
        public bool replayAnnotationAudio = false;


        public static ReplayConfiguration DefaultConfiguration() => new();

        public static ReplayConfiguration CommentaryConfiguration() => new() {
            replayObjects = true,
            replayGestures = true,
            replayAudio = false,
            replayEvents = true,
            replayBookmarks = true,
            replayAnnotationGestures = true,
            replayAnnotationAudio = true
        };
    }
}