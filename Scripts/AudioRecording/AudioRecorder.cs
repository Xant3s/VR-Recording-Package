using UnityEngine;
using Adrenak.UniMic;
using System.Collections.Generic;
using System.IO; // Required for file operations
using System;
using VRRecorder.Utils; // Required for Action

public class AudioRecorder : MonoBehaviour {
    public Mic.Device micDevice; // Assign the Mic device you want to use in the Inspector or via code

    // --- Configuration ---
    [Tooltip("Path relative to Application.persistentDataPath where the WAV file will be saved.")]
    public string saveFileName = "myRecording.wav";

    [Tooltip("Sampling frequency to record at. Check device capabilities.")]
    public int recordingFrequency = 44100; // Common frequency

    [Tooltip("Duration of each frame captured in milliseconds.")]
    public int frameDurationMS = Mic.Device.DEFAULT_FRAME_DURATION_MS; // Default is 20ms

    // --- Recording State ---
    private List<float> recordedSamples;
    private int currentFrequency;
    private int currentChannels;
    private bool isRecording;

    private void Start() {
        // Ensure UniMic is initialized
        Mic.Init();

        // Example: Auto-select the first available device if none is assigned
        if(micDevice == null && Mic.AvailableDevices.Count > 0) {
            micDevice = Mic.AvailableDevices[0];
            Debug.Log($"Auto-selected Mic Device: {micDevice.Name}");
        }
        else if(micDevice == null) {
            Debug.LogError("No microphone device found or assigned!");
            return;
        }

        // Validate chosen frequency if the device has limits
        if(!micDevice.SupportsAnyFrequency &&
           (recordingFrequency < micDevice.MinFrequency ||
            recordingFrequency > micDevice.MaxFrequency)) {
            Debug.LogWarning(
                $"Requested frequency {recordingFrequency}Hz is outside device limits ({micDevice.MinFrequency}-{micDevice.MaxFrequency}Hz). Using device max: {micDevice.MaxFrequency}Hz.");
            recordingFrequency = micDevice.MaxFrequency;
        }
        else if(micDevice.SupportsAnyFrequency && recordingFrequency <= 0) {
            Debug.LogWarning(
                $"Requested frequency {recordingFrequency}Hz is invalid for 'any frequency' device. Using default: {Mic.Device.DEFAULT_SAMPLING_FREQUENCY}Hz.");
            recordingFrequency = Mic.Device.DEFAULT_SAMPLING_FREQUENCY;
        }
    }

    /// <summary>
    /// Starts the recording process.
    /// </summary>
    public void StartRecording() {
        if(micDevice == null) {
            Debug.LogError("Cannot start recording: No Mic.Device selected.");
            return;
        }

        if(isRecording) {
            Debug.LogWarning("Already recording.");
            return;
        }

        recordedSamples = new List<float>();
        // Subscribe to the event BEFORE starting the recording
        micDevice.OnFrameCollected += HandleFrameData;
        micDevice.StartRecording(recordingFrequency, frameDurationMS);

        if(micDevice.IsRecording) {
            isRecording = true;
            // Initialize frequency and channels - might get updated in HandleFrameData
            currentFrequency = micDevice.SamplingFrequency;
            currentChannels =
                micDevice
                    .ChannelCount; // Note: ChannelCount might be 0 until first frame
            Debug.Log(
                $"Started recording from {micDevice.Name} at {currentFrequency} Hz.");
        }
        else {
            Debug.LogError($"Failed to start recording on {micDevice.Name}.");
            // Clean up subscription if start failed
            micDevice.OnFrameCollected -= HandleFrameData;
        }
    }

    /// <summary>
    /// Stops the recording and saves the audio to a WAV file.
    /// </summary>
    public void StopRecordingAndSave() {
        if(!isRecording) {
            Debug.LogWarning("Not recording, cannot stop.");
            return;
        }

        if(micDevice == null) {
            Debug.LogError("MicDevice became null during recording?");
            isRecording = false; // Reset state
            return;
        }

        micDevice.StopRecording();
        // Unsubscribe AFTER stopping recording to ensure all frames are captured
        micDevice.OnFrameCollected -= HandleFrameData;
        isRecording = false;
        Debug.Log("Stopped recording.");

        if(recordedSamples == null || recordedSamples.Count == 0) {
            Debug.LogWarning("No samples recorded.");
            return;
        }

        // --- Save the recorded data ---
        // string filePath = Path.Combine(Application.persistentDataPath, saveFileName);
        // string filePath = Path.Combine(Application.dataPath, saveFileName);
        var filePath = Path.Combine(FileUtils.GetRecordingsPath(), saveFileName);
        try {
            SaveWavFile(filePath, recordedSamples.ToArray(), currentFrequency,
                currentChannels);
            Debug.Log($"Successfully saved recording to: {filePath}");
        }
        catch(Exception e) {
            Debug.LogError(
                $"Failed to save WAV file: {e.Message}\n{e.StackTrace}");
        }

        // Clear the samples list for the next recording
        recordedSamples = null;
    }

    /// <summary>
    /// Handles the audio data frames received from the Mic.Device.
    /// </summary>
    private void HandleFrameData(int frequency, int channels, float[] samples) {
        if(!isRecording)
            return; // Should not happen if unsubscribed correctly, but safety check

        // Add the received samples to our list
        if(recordedSamples != null) {
            recordedSamples.AddRange(samples);
        }

        // Update frequency and channels if they change (UniMic design allows this)
        // For saving WAV, we usually assume these are constant for the whole file.
        // If they *do* change mid-recording, saving a standard WAV becomes problematic.
        // We'll use the values from the *start* or the *first frame* for the WAV header.
        if(currentChannels == 0 &&
           channels > 0) // Update channels if it wasn't set yet
        {
            currentChannels = channels;
        }

        if(currentFrequency == 0 &&
           frequency > 0) // Update frequency if it wasn't set yet
        {
            currentFrequency = frequency;
        }
        // Optional: Add logging or error handling if frequency/channels change unexpectedly mid-recording
        // if (frequency != currentFrequency || channels != currentChannels) {
        //     Debug.LogWarning($"Audio parameters changed mid-recording! WAV file might be based on initial parameters. New: {frequency}Hz, {channels}ch");
        // }
    }

    // --- WAV Saving Function ---
    // Based on: https://gist.github.com/darktable/2317063
    // And: http://soundfile.sapp.org/doc/WaveFormat/
    private void SaveWavFile(string path, float[] samples, int frequency,
        int channels) {
        if(channels <= 0) {
            throw new ArgumentException(
                "Number of channels must be greater than zero.",
                nameof(channels));
        }

        if(frequency <= 0) {
            throw new ArgumentException("Frequency must be greater than zero.",
                nameof(frequency));
        }

        using(FileStream fileStream = new FileStream(path, FileMode.Create))
        using(BinaryWriter writer = new BinaryWriter(fileStream)) {
            // --- RIFF Header ---
            writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(0); // Placeholder for file size (will be filled later)
            writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));

            // --- Format Chunk (fmt ) ---
            writer.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16); // Size of format chunk (16 bytes for PCM)
            writer.Write((ushort)1); // Audio format: 1 for PCM
            writer.Write((ushort)channels); // Number of channels
            writer.Write(frequency); // Sample rate
            int bitsPerSample = 16; // We'll save as 16-bit audio
            int byteRate = frequency * channels * (bitsPerSample / 8);
            writer.Write(byteRate); // Byte rate
            ushort blockAlign = (ushort)(channels * (bitsPerSample / 8));
            writer.Write(blockAlign); // Block align
            writer.Write((ushort)bitsPerSample); // Bits per sample

            // --- Data Chunk (data) ---
            writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            writer.Write(0); // Placeholder for data size (will be filled later)

            // --- Audio Data ---
            // Convert float samples (-1.0 to 1.0) to 16-bit signed integers (-32768 to 32767)
            foreach(float sampleFloat in samples) {
                // Clamp the float sample to the range [-1, 1] before conversion
                float clampedSample = Mathf.Clamp(sampleFloat, -1.0f, 1.0f);
                short sampleInt =
                    (short)(clampedSample *
                            short.MaxValue); // short.MaxValue is 32767
                writer.Write(sampleInt);
            }

            // --- Fill in Placeholders ---
            long fileSize = writer.BaseStream.Length;
            writer.Seek(4, SeekOrigin.Begin); // Seek to file size placeholder
            writer.Write((int)(fileSize -
                               8)); // File size - 8 bytes (excluding RIFF tag and file size field itself)

            writer.Seek(40, SeekOrigin.Begin); // Seek to data size placeholder
            writer.Write((int)(fileSize -
                               44)); // Data size = total size - header size (44 bytes)
        }
    }

    private void OnDestroy() {
        // Ensure recording is stopped and events are unsubscribed when the object is destroyed
        if(isRecording && micDevice != null) {
            Debug.LogWarning(
                "Recorder destroyed while recording. Stopping recording.");
            micDevice.StopRecording();
            micDevice.OnFrameCollected -= HandleFrameData;
        }
        // No need to call Mic.End() or similar - UniMic manages the underlying Microphone resources.
    }
}