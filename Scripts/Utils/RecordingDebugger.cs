using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using VRRecorder.Binary;
using VRRecorder.Core;

namespace VRRecorder.Utils {
    public class RecordingDebugger : MonoBehaviour {
        [SerializeField] private string fileNameToCheck;
        
        [ContextMenu("Inspect File")]
        public void InspectFile() {
             var path = Path.Combine(Application.persistentDataPath, "Recordings", fileNameToCheck);
             if (!File.Exists(path)) {
                 Debug.LogError($"File not found: {path}");
                 return;
             }
             
             Debug.Log($"[RecordingDebugger] Inspecting {path}");
             
             try {
                long indexOffset;
                var indexEntries = BinaryRecordingSerializer.ReadIndexTable(path, out indexOffset);
                Debug.Log($"[RecordingDebugger] Index Entries: {indexEntries.Count}");
                
                var meta = BinaryRecordingSerializer.ReadMetadataOnly(path, indexEntries);
                Debug.Log($"[RecordingDebugger] Metadata read. Commentaries: {meta.commentaries.Count}");
                
                var audioChunks = indexEntries.Where(e => e.type == ChunkType.Audio).ToList();
                Debug.Log($"[RecordingDebugger] Total Audio Chunks in Index: {audioChunks.Count}");

                foreach(var c in meta.commentaries) {
                    Debug.Log($"--- Commentary: {c.fileName} ---");
                    Debug.Log($"Timestamp: {c.timestamp}, Duration: {c.durationInSeconds}");
                    Debug.Log($"ChunkIds: {c.chunkIds.Count}");
                    
                    var matchingAudio = audioChunks.Where(a => c.chunkIds.Contains(a.id)).ToList();
                    Debug.Log($"Matching Audio Chunks in Index: {matchingAudio.Count}");
                    
                    if (matchingAudio.Count > 0) {
                        // Inspect first audio chunk content
                        var first = matchingAudio[0];
                        using var fs = File.OpenRead(path);
                        fs.Seek((long)first.offset, SeekOrigin.Begin);
                        var bytes = new byte[first.size];
                        fs.Read(bytes, 0, (int)first.size);
                        
                        var buf = new Google.FlatBuffers.ByteBuffer(bytes);
                        var ac = AudioChunk.GetRootAsAudioChunk(buf);
                        Debug.Log($"First Audio Chunk: TS={ac.Timestamp}, Dur={ac.DurationSeconds}, File={ac.FileName}");
                    }
                }
             }
             catch(Exception e) {
                 Debug.LogError($"[RecordingDebugger] Error: {e}");
             }
        }
    }
}
