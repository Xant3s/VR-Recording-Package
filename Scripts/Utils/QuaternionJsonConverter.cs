using System;
using Newtonsoft.Json;
using UnityEngine;

namespace VRRecorder.Utils {
    public class QuaternionJsonConverter : JsonConverter<Quaternion> {
        public override void WriteJson(JsonWriter writer, Quaternion value,
            JsonSerializer serializer) {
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

        public override Quaternion ReadJson(
            JsonReader reader,
            Type objectType,
            Quaternion existingValue,
            bool hasExistingValue,
            JsonSerializer serializer) {
            float x = 0f,
                  y = 0f,
                  z = 0f,
                  w = 1f;

            // Read the object
            while(reader.Read()) {
                if(reader.TokenType == JsonToken.PropertyName) {
                    string propName = (string)reader.Value;
                    if(!reader.Read()) break;

                    double d = reader.Value is double
                        ? (double)reader.Value
                        : 0.0;
                    float f = (float)d;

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