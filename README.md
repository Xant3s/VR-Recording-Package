# VR Runtime Recorder

Unity package for **runtime recording and replay of VR interactions**. Captures object transforms, hand gestures, custom events, and microphone audio into a streaming binary file, then replays them with frame-accurate playback controls from inside the headset.

## Features

**🎙 Recording**
- Per-frame capture of object transforms (position, rotation, scale)
- Hand and controller gesture recording
- Custom application event recording
- Microphone audio recording

**▶️ Replay**
- Frame-accurate playback with pause and seek
- Synchronized audio and visual replay
- Bookmarks for marking points of interest

**🌿 Branching & Annotation**
- **Branching recordings** — record an alternate take starting from any point in an existing recording
- **Voiceover mode** — add audio annotations to an existing recording without re-recording

**🖥 In-VR UI**
- Floating canvas with record and replay controls usable from inside the headset

**⚙️ Binary Format**
- Streaming FlatBuffers-based format — files are written incrementally and readable before recording finishes

## Installation

Add to your project via the Unity Package Manager using this Git URL:

```
https://gitlab2.informatik.uni-wuerzburg.de/samueltruman/phd/code/vr-recording-package.git?path=/Packages/com.samueltruman.vrrecorder
```

See the [Unity manual](https://docs.unity3d.com/2021.3/Documentation/Manual/upm-ui-giturl.html) for instructions on installing packages from a Git URL.

## Dependencies

- `com.unity.textmeshpro` ≥ 3.0.0
- `com.unity.inputsystem` ≥ 1.0.0
- `com.unity.nuget.newtonsoft-json` ≥ 3.0.2
