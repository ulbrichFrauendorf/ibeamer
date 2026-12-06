using System.Text;
using System.Text.Json;
using Invensys.Bmw.Contracts;

namespace Invensys.Bmw.Coding;

public static class CodingDefinitionJson
{
    public const int MaxBytes = 350000;

    public static CodingDefinition Parse(string? json, JsonSerializerOptions options)
    {
        if (string.IsNullOrEmpty(json) || Encoding.UTF8.GetByteCount(json) > MaxBytes)
            throw new JsonException("Provide a JSON definition up to 350,000 UTF-8 bytes.");
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        CheckDuplicateFields(root);
        Require(root, "cafd", "version", "variant", "mode", "byteLength", "source", "parameters");
        if (root.GetProperty("parameters").ValueKind != JsonValueKind.Array)
            throw new JsonException("Parameters must be an array.");
        foreach (var parameter in root.GetProperty("parameters").EnumerateArray())
            Require(parameter, "id", "name", "group", "offset", "length", "encoding");
        var definition = root.Deserialize<CodingDefinition>(options) ?? throw new JsonException("Missing coding definition.");
        // Reserve room for the JSON-RPC envelope and request ID.
        if (JsonSerializer.SerializeToUtf8Bytes(definition, options).Length > WireLimits.MaxFrameBytes - 1024)
            throw new JsonException("The normalized definition is too large to retrieve through the desktop API.");
        return definition;
    }

    private static void Require(JsonElement element, params string[] fields)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new JsonException("The definition and each parameter must be objects.");
        foreach (var field in fields)
            if (!element.TryGetProperty(field, out var value) || value.ValueKind == JsonValueKind.Null)
                throw new JsonException($"An explicit '{field}' field is required.");
    }

    private static void CheckDuplicateFields(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in element.EnumerateObject())
            {
                if (!names.Add(field.Name))
                    throw new JsonException("Duplicate JSON property names are not allowed.");
                CheckDuplicateFields(field.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CheckDuplicateFields(item);
        }
    }
}
