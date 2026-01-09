using System;
using Newtonsoft.Json;
using UnityEngine;

namespace VRRecorder.Utils {
    public class QuaternionJsonConverter : JsonConverter<Quaternion> {
        public override void WriteJson(JsonWriter writer, Quaternion value, JsonSerializer serializer) {
            writer.WriteStartObject();
            writer.WritePropertyName("x");
            writer.WriteValue(value.x);
            writer.WritePropertyName("y");
            writer.WriteValue(value.y);
            writer.WritePropertyName("z");
            writer.WriteValue(value.z);
            writer.WritePropertyName("w");
            writer.WriteValue(value.w);
            writer.WriteEndObject();
        }

        public override Quaternion ReadJson(JsonReader reader, Type objectType, Quaternion existingValue, bool hasExistingValue, JsonSerializer serializer) {
            var x = 0f;
            var y = 0f;
            var z = 0f;
            var w = 1f;

            // Read the object
            while(reader.Read()) {
                if(reader.TokenType == JsonToken.PropertyName) {
                    var propName = (string)reader.Value;
                    if(!reader.Read()) break;

                    var d = reader.Value is double value
                        ? value
                        : 0.0;
                    var f = (float)d;

                    switch(propName) {
                        case "x": x = f; break;
                        case "y": y = f; break;
                        case "z": z = f; break;
                        case "w": w = f; break;
                    }
                }
                else if(reader.TokenType == JsonToken.EndObject) {
                    break;
                }
            }

            return new Quaternion(x, y, z, w);
        }
    }
}