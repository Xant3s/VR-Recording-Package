using System.Collections.Generic;
using UnityEngine;

namespace VRRecorder.Binary {
    /// <summary>
    /// Converts FlatBuffers tables to Core domain objects.
    /// </summary>
    internal static class FlatBufferDeserializer {
        internal static void ReadFrameInto(Frame fbFrame, ref Core.Frame target) {
            target.Clear();

            target.timestamp = fbFrame.Timestamp;
            target.isKeyframe = fbFrame.IsKeyframe;

            // Left hand
            if(fbFrame.LeftHand.HasValue) {
                target.leftHand = ReadHandData(fbFrame.LeftHand.Value);
            }
            else {
                target.leftHand = null;
            }

            // Right hand
            if(fbFrame.RightHand.HasValue) {
                target.rightHand = ReadHandData(fbFrame.RightHand.Value);
            }
            else {
                target.rightHand = null;
            }

            // Objects
            if(fbFrame.ObjectsLength > 0) {
                if(target.objects == null) target.objects = new List<Core.ObjectKeyframe>(fbFrame.ObjectsLength);

                for(var i = 0; i < fbFrame.ObjectsLength; i++) {
                    var obj = fbFrame.Objects(i);
                    if(obj.HasValue) {
                        target.objects.Add(ReadObjectData(obj.Value));
                    }
                }
            }

            // Events
            if(fbFrame.EventsLength > 0) {
                if(target.events == null) target.events = new List<Core.Event>(fbFrame.EventsLength);

                for(var i = 0; i < fbFrame.EventsLength; i++) {
                    var evt = fbFrame.Events(i);
                    if(evt.HasValue) {
                        target.events.Add(ReadEventData(evt.Value));
                    }
                }
            }
        }

        internal static Core.HandData ReadHandData(HandData fbHand) {
            var pos = fbHand.Position ?? default(Vec3);
            var rot = fbHand.Rotation ?? default(Quat);

            return new Core.HandData {
                position = new Vector3(pos.X, pos.Y, pos.Z),
                rotation = new Quaternion(rot.X, rot.Y, rot.Z, rot.W),
                animationName = AnimationTypeToString(fbHand.Animation)
            };
        }

        internal static Core.ObjectKeyframe ReadObjectData(ObjectData obj) {
            var pos = obj.Position ?? default(Vec3);
            var rot = obj.Rotation ?? default(Quat);
            return new Core.ObjectKeyframe {
                transformId = obj.TransformId,
                position = new Vector3(pos.X, pos.Y, pos.Z),
                rotation = new Quaternion(rot.X, rot.Y, rot.Z, rot.W)
            };
        }

        internal static Core.Event ReadEventData(EventData evt) {
            var result = new Core.Event {
                eventID = evt.EventId,
                parameters = new List<object>()
            };

            for(var i = 0; i < evt.ParametersLength; i++) {
                result.parameters.Add(evt.Parameters(i));
            }

            return result;
        }

        internal static string AnimationTypeToString(AnimationType type) {
            return type switch {
                AnimationType.Fist  => "fist",
                AnimationType.Pinch => "pinch",
                _                   => "open"
            };
        }
    }
}
