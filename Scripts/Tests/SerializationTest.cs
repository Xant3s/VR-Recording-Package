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

        [ContextMenu("Generate Orphan Test File")]
        public void GenerateTestFileWithOrphans() {
             string filePath = Path.Combine(Application.dataPath, "Recordings", "SerializationTest_Orphans.binrec");
             Directory.CreateDirectory(Path.GetDirectoryName(filePath));

             using var stream = new FileStream(filePath, FileMode.Create);
             
             // 1. Write First Session (header at 0)
             // This data will become ORPHANED because the final index won't point to it
             // (unless we manually merged indices, but here we simulate 'overwriting' or 'fresh append')
             {
                 using var writer = new VRRecordingWriter(stream);
                 // Add some data
                 var frame = new Core.Frame { timestamp = 0.1f, leftHand = new Core.HandData { position = Vector3.one } };
                 writer.AddFrame(frame);
                 // Add Metadata
                 writer.AddMetadata(new MotionData { savegameId = "Session1_Orphaned" });
                 // Dispose writes Index1 and patches Header1
             }
             
             long startOfSession2 = stream.Position;

             // 2. Write Second Session (appended)
             // VRRecordingWriter captures stream position as its "Header" start.
             {
                 // We intentionally don't close the stream, just the writer wrapper (which flushes)
                 // Note: VRRecordingWriter.Dispose does NOT close the stream provided in constructor IF we want to keep it?
                 // VRRecordingWriter uses BinaryWriter. 
                 // BinaryWriter closes stream on Dispose unless leaveOpen is true.
                 // VRRecordingWriter doesn't support leaveOpen.
                 // WORKAROUND: We can't reuse the stream easily if Writer closes it.
                 // Solution: Re-open file in Append mode? OR Modify VRRecordingWriter to allow leaveOpen.
                 // OR: Use MemoryStream and write to file at end.
                 // Let's use MemoryStream for safety.
             }
         }

         [ContextMenu("Generate Orphan Test File (Safe)")]
         public void GenerateOrphanFileSafe() {
             string fileName = $"SerializationTest_Orphans_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.binrec";
             string filePath = Path.Combine(Application.dataPath, "Recordings", fileName);
             Directory.CreateDirectory(Path.GetDirectoryName(filePath));
             
             Debug.Log($"[SerializationTest] Generating Orphan File: {filePath}");

             using (var ms = new MemoryStream()) {
                 // Session 1
                 // We need to prevent writer from closing the stream. 
                 // VRRecordingWriter: _writer = new BinaryWriter(_stream); -> Dispose closes stream.
                 // We can't change VRRecordingWriter code here. 
                 // Hack: Use a NonClosingStream wrapper? 
                 // Or just copy bytes.
                 
                 byte[] session1Bytes;
                 using (var ms1 = new MemoryStream()) {
                     using (var w1 = new VRRecordingWriter(ms1)) {
                         w1.AddMetadata(new MotionData { savegameId = "Orphaned_Session" });
                         w1.AddFrame(new Core.Frame { timestamp = 0.1f });
                     }
                     session1Bytes = ms1.ToArray();
                 }
                 
                 byte[] session2Bytes;
                 using (var ms2 = new MemoryStream()) {
                      // We need offsets to be correct! 
                      // VRRecordingWriter starts at stream 0.
                      // If we append this data to 'session1Bytes.Length', the internal offsets in Index2 
                      // will be relative to 0 (chunk offsets will be e.g. 16, 80...).
                      // When we paste this at offset 1000, those offsets break!
                      // The Inspector reads Index2, sees "Offset 16". It goes to file offset 16.
                      // It finds... Session1's data.
                      
                      // Wait. If we just concatenate two valid files.
                      // [File1] [File2]
                      // Point Header to Index2 (inside File2).
                      // Index2 says "My Chunk is at 16".
                      // Inspector looks at 16. It finds Chunk from File1.
                      // That chunk might be valid FlatBuffer, but type might mismatch or be what we expect.
                      // But effectively Index2 is pointing to Data inside File1.
                      // This is NOT an orphan scenario. This is "Index2 reusing space of File1".
                      // The chunks in File2 are NOT referenced.
                      
                      // Creating TRUE orphans requires chunks that exist but have NO pointer to them.
                      // To do that, we need an Index Table that does NOT point to them.
                      
                      // Scenario:
                      // [Header] [Chunk A] [Index 1 points to A] [Chunk B] [Index 2 points to B]
                      // Header points to Index 2.
                      // Index 2 says: "Chunk B is at offset X".
                      // Chunk A is technically orphaned.
                      
                      // To generate this validly:
                      // We need Index 2 to have correct absolute offset for B.
                      // If we generate Session 2 separately, it thinks B is at 16.
                      // In the final file, B is at (Len(Session1) + 16).
                      
                      // So we MUST calculate offsets correctly.
                      // We need `VRRecordingWriter` to start writing at a specific offset.
                      // But it takes a Stream.
                      // If we give it a MemoryStream that is pre-padded?
                      // yes!
                 }
                 
                 // Real Implementation with Padding
                 
                 // 1. Generate Session 1
                 ms.Write(session1Bytes, 0, session1Bytes.Length);
                 
                 // 2. Generate Session 2 (Padded)
                 long offset = ms.Position;
                 using (var ms2 = new MemoryStream()) {
                     // Pad with zeros so offsets are correct
                     ms2.Write(new byte[offset], 0, (int)offset);
                     
                     // Now write Session 2
                     using (var w2 = new VRRecordingWriter(ms2)) {
                         w2.AddMetadata(new MotionData { savegameId = "Active_Session" });
                         w2.AddFrame(new Core.Frame { timestamp = 99.9f });
                     }
                     
                     byte[] fullBytes = ms2.ToArray();
                     // We only want the *new* part (from offset onwards)
                     // Because the padding we wrote is just zeros, we don't want to overwrite Session 1 with zeros.
                     ms.Write(fullBytes, (int)offset, fullBytes.Length - (int)offset);
                 }
                 
                 // 3. Patch Header 1 to point to Index 2
                 // Index 2 location is in the last 8 bytes of the file? No.
                 // Header 2 is at 'offset'.
                 // Header 2 + 8 bytes = Index 2 location.
                 ms.Position = offset + 8;
                 var br = new BinaryReader(ms);
                 long index2Offset = br.ReadInt64();
                 
                 // Patch Header 1
                 ms.Position = 8;
                 var bw = new BinaryWriter(ms);
                 bw.Write(index2Offset);
                 
                 // Save
                 File.WriteAllBytes(filePath, ms.ToArray());
                 Debug.Log($"[SerializationTest] Created {filePath}");
             }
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
