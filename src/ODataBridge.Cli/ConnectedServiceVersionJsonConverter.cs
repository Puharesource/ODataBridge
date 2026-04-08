using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ODataBridge.Cli;

internal sealed class ConnectedServiceVersionJsonConverter : JsonConverter<Version?>
{
    public override Version? ReadJson(
        JsonReader reader,
        Type objectType,
        Version? existingValue,
        bool hasExistingValue,
        JsonSerializer serializer)
    {
        if (reader.TokenType == JsonToken.Null)
        {
            return null;
        }

        if (reader.TokenType == JsonToken.String)
        {
            var versionText = (string?)reader.Value;
            return string.IsNullOrWhiteSpace(versionText) ? null : Version.Parse(versionText);
        }

        if (reader.TokenType == JsonToken.StartObject)
        {
            var versionObject = JObject.Load(reader);
            var major = versionObject.Value<int?>("Major") ?? 0;
            var minor = versionObject.Value<int?>("Minor") ?? 0;
            var build = versionObject.Value<int?>("Build") ?? -1;
            var revision = versionObject.Value<int?>("Revision") ?? -1;

            return build < 0
                ? new Version(major, minor)
                : revision < 0
                    ? new Version(major, minor, build)
                    : new Version(major, minor, build, revision);
        }

        throw new JsonSerializationException(
            $"Unexpected token '{reader.TokenType}' when reading a connected service Version value.");
    }

    public override void WriteJson(JsonWriter writer, Version? value, JsonSerializer serializer)
    {
        if (value is null)
        {
            writer.WriteNull();
            return;
        }

        writer.WriteValue(value.ToString());
    }
}
