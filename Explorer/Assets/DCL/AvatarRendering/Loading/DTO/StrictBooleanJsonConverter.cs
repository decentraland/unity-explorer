using Newtonsoft.Json;
using System;

namespace DCL.AvatarRendering.Loading.DTO
{
    /// <summary>
    ///     Newtonsoft coerces strings and numbers to bool and fails the whole document on an array or an object.
    /// </summary>
    public class StrictBooleanJsonConverter : JsonConverter<bool>
    {
        public override void WriteJson(JsonWriter writer, bool value, JsonSerializer serializer) =>
            writer.WriteValue(value);

        public override bool ReadJson(JsonReader reader, Type objectType, bool existingValue, bool hasExistingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Boolean)
                return reader.Value is true;

            reader.Skip();
            return false;
        }
    }
}
