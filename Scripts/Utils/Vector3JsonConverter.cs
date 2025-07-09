using System;
using Newtonsoft.Json;
using Vector3 = UnityEngine.Vector3;

namespace VRRecorder.Utils {
    public class Vector3JsonConverter : JsonConverter<Vector3> {
        public override void WriteJson(JsonWriter writer, Vector3 v,
            JsonSerializer serializer) {
            writer.WriteStartObject();
            writer.WritePropertyName("x");
            writer.WriteValue(v.x);
            writer.WritePropertyName("y");
            writer.WriteValue(v.y);
            writer.WritePropertyName("z");
            writer.WriteValue(v.z);
            writer.WriteEndObject();
        }

        public override Vector3 ReadJson(
            JsonReader reader, Type objectType, Vector3 existingValue,
            bool hasExistingValue, JsonSerializer serializer) {
            float x = 0,
                  y = 0,
                  z = 0;
            while(reader.Read()) {
                if(reader.TokenType == JsonToken.PropertyName) {
                    var prop = (string)reader.Value;
                    reader.Read();
                    switch(prop) {
                        case "x": x = (float)(double)reader.Value; break;
                        case "y": y = (float)(double)reader.Value; break;
                        case "z": z = (float)(double)reader.Value; break;
                    }
                }
                else if(reader.TokenType == JsonToken.EndObject)
                    break;
            }

            return new Vector3(x, y, z);
        }
    }
}