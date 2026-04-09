# VR Recording Package

Unity package for spatial recording and replay of VR interactions. It captures object transforms, hand gestures, audio, and custom events into a streaming binary file. Replay is done from inside the headset with playback controls, annotations, and seek controls.

The package can be used to record and re-experience VR sessions. Use cases include:

- training and education, e.g. to evaluate the trainee's performance and provide feedback through annotations
- software testing, e.g. replicate software faults or simulate interactions

## Features

**🎙 Recording**

- Per-frame capture of object transforms (position and rotation)
- Gesture recording (position, rotation, animation state)
- Custom application event recording
- Microphone audio recording
- Bookmarks for marking points of interest during capture
- Low performance overhead during recording and replay

**▶️ Replay**

- Spatial playback in VR with pause, seek, and loop
- **Guidance replay** — play back a recording automatically without any UI, suitable for tutorials and demonstrations where the viewer should not need to interact with playback controls

**🌿 Annotations**

Annotations allow feedback to be recorded on top of an existing recording. Two types are supported:

- **Voice-overs** — add an audio + gesture overlay to comment on the original recording. Start recording while the original plays; the voice-over is shown as an additional track on the replay timeline.
- **Branching recordings** — an alternative "what-if" path that branches off from the main recording at a chosen branching point. Records full VR data (movements + object interactions). A timeline marker lets viewers step into the branch during playback.

**🖥 In-VR UI**

- Floating canvas with record and replay controls, usable from inside the headset
- Recording HUD: live indicators for recording state, microphone activity, and whether object interactions are enabled
- Replay UI: recording selector, timeline scrubber, play/pause, annotation navigation, loop toggle, and annotation deletion. Can be repositioned using always-on-top or follow mode.

**⚙️ Binary Format**

- Streaming FlatBuffers-based `.rec` format with a compact binary layout, requiring little storage

## Requirements

**Hardware**

- Any XR headset compatible with Unity's XR Plugin Management (tested with Pico Neo 3)

**Software**

- Unity 2020.1 or later
- Android Build Support (for standalone headset builds)

## Installation

Add to your project via the Unity Package Manager using this Git URL:

```
<git URL>?path=/Packages/com.samueltruman.vrrecorder
```

See the [Unity manual](https://docs.unity3d.com/2021.3/Documentation/Manual/upm-ui-giturl.html) for instructions on installing packages from a Git URL.
