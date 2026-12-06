using System.Globalization;
using System.Numerics;
using System.Text;
using Invensys.Bmw.Contracts;

namespace Invensys.Bmw.Coding;

public static class CodingDecoder
{
    public static CodingDefinition SimulatorDefinition { get; } = new("SIM-CAFD", "1.0", "SIM-FEM",
        VehicleMode.Simulator, 5, "Invensys simulator fixture v1",
        [
            new("SIM_WELCOME_LIGHT", "Welcome light", "Lighting / Exterior", "Synthetic simulator switch.",
                0, 1, "unsigned-be", "01", Values: new() { ["0"] = "Disabled", ["1"] = "Enabled" }),
            new("SIM_LIGHT_DELAY", "Light delay (seconds)", "Lighting / Timing", "Synthetic timer.",
                1, 1, "unsigned-be"),
            new("SIM_TIMER", "Comfort timer (seconds)", "Comfort", "Synthetic timer with a tenth-second unit.",
                2, 2, "unsigned-be", Scale: 0.1m)
        ]);

    public static string[] Validate(CodingDefinition definition)
    {
        List<string> errors = [];
        if (!Valid(definition.Cafd, 80) || !Valid(definition.Version, 80) || !Valid(definition.Variant, 80) ||
            !Valid(definition.Source, 500) || definition.ByteLength is < 1 or > 65536)
            errors.Add("Definition identity, provenance and block length are required.");
        if (definition.Parameters is not { Length: > 0 and <= 1500 })
            return [.. errors, "Provide between 1 and 1500 parameter definitions."];

        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (var p in definition.Parameters)
        {
            if (p is null || !Valid(p.Id, 100) || !Valid(p.Name, 160) || !Valid(p.Group, 200) ||
                !ids.Add(p.Id) || p.Description is { Length: > 1500 } || p.Offset < 0 || p.Length is < 1 or > 128 ||
                (long)p.Offset + p.Length > definition.ByteLength || p.Shift < 0 || p.Shift >= p.Length * 8)
            {
                errors.Add("Each parameter requires a unique identifier and a valid byte range.");
                continue;
            }
            if (p.Encoding is not ("unsigned-be" or "unsigned-le" or "hex" or "ascii") ||
                (p.Encoding is "hex" or "ascii" && (p.Mask != null || p.Shift != 0 || p.Scale != 1 || p.Values != null)) ||
                (p.Mask != null && (p.Mask.Length != p.Length * 2 || !p.Mask.All(Uri.IsHexDigit))) ||
                (p.Values?.Any(pair => pair.Key.Length > 310 || !Valid(pair.Value, 160)) ?? false))
                errors.Add($"Invalid encoding, mask or value mapping for {p.Id}.");
        }
        return errors.ToArray();
    }

    public static CodingDecode Decode(CodingSnapshot snapshot, CodingDefinition? definition)
    {
        if (ReadHex(snapshot.RawHex) is not { } raw)
            return new(Outcome.Invalid, null, "Malformed hexadecimal snapshot.", [], []);

        if (definition is null || definition.Cafd != snapshot.Cafd || definition.Version != snapshot.Version ||
            definition.Variant != snapshot.Variant || definition.Mode != snapshot.Vehicle.Mode)
            return new(Outcome.Unsupported, null, "No exact coding definition is available.", [], Enumerable.Range(0, raw.Length).ToArray());

        if (raw.Length != definition.ByteLength || Validate(definition).Length > 0)
            return new(Outcome.Invalid, definition.Source, "Snapshot byte length or definition is malformed.", [], Enumerable.Range(0, raw.Length).ToArray());

        var known = new bool[raw.Length];
        var parameters = definition.Parameters.Select(p =>
        {
            Array.Fill(known, true, p.Offset, p.Length);
            return DecodeParameter(p, raw.AsSpan(p.Offset, p.Length));
        }).ToArray();
        return new(Outcome.Available, definition.Source, null, parameters, Enumerable.Range(0, known.Length).Where(index => !known[index]).ToArray());
    }

    private static DecodedParameter DecodeParameter(ParameterDefinition p, ReadOnlySpan<byte> bytes)
    {
        var raw = Convert.ToHexString(bytes);
        string? value;
        try
        {
            value = p.Encoding switch
            {
                "hex" => raw,
                "ascii" => DecodeAscii(bytes),
                _ => DecodeNumber(p, bytes)
            };
        }
        catch (OverflowException) { value = null; }
        return new DecodedParameter(p.Id, p.Name, p.Group, p.Description, raw, value,
            value is null ? Outcome.Unsupported : Outcome.Available);
    }

    private static string? DecodeAscii(ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
            if (value is < 32 or > 126)
                return null;
        return Encoding.ASCII.GetString(bytes);
    }

    private static string DecodeNumber(ParameterDefinition p, ReadOnlySpan<byte> bytes)
    {
        var bigEndian = p.Encoding == "unsigned-be";
        var number = new BigInteger(bytes, isUnsigned: true, isBigEndian: bigEndian);
        if (p.Mask is not null)
            number &= new BigInteger(Convert.FromHexString(p.Mask), isUnsigned: true, isBigEndian: bigEndian);
        number >>= p.Shift;
        var raw = number.ToString(CultureInfo.InvariantCulture);
        if (p.Values?.TryGetValue(raw, out var mapped) == true)
            return mapped;
        return p.Scale == 1 ? raw : ((decimal)number * p.Scale).ToString(CultureInfo.InvariantCulture);
    }

    public static CodingComparison Compare(CodingSnapshot before, CodingSnapshot after, CodingDecode oldDecode, CodingDecode newDecode)
    {
        var mismatch = before.Cafd != after.Cafd || before.Version != after.Version ||
            before.Variant != after.Variant || before.Software != after.Software;
        var left = ReadHex(before.RawHex);
        var right = ReadHex(after.RawHex);
        if (left is null || right is null)
            return new(mismatch, [], [], Outcome.Invalid, Outcome.Invalid, "A snapshot contains malformed hexadecimal data.");
        List<ByteDifference> bytes = [];
        for (var index = 0; index < Math.Max(left.Length, right.Length); index++)
        {
            var a = index < left.Length ? left[index].ToString("X2", CultureInfo.InvariantCulture) : null;
            var b = index < right.Length ? right[index].ToString("X2", CultureInfo.InvariantCulture) : null;
            if (a != b)
                bytes.Add(new ByteDifference(index, a, b));
        }

        if (oldDecode.Outcome != Outcome.Available || newDecode.Outcome != Outcome.Available)
            return new(mismatch, [], bytes.ToArray(),
                oldDecode.Outcome == Outcome.Invalid || newDecode.Outcome == Outcome.Invalid ? Outcome.Invalid : Outcome.Unsupported,
                Outcome.Available, "Parameter comparison requires two successfully decoded snapshots.");
        if (before.Cafd != after.Cafd || before.Variant != after.Variant)
            return new(mismatch, [], bytes.ToArray(), Outcome.Unsupported, Outcome.Available,
                "Parameter identifiers can only be compared within the same CAFD and ECU variant.");

        var oldValues = oldDecode.Parameters.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var newValues = newDecode.Parameters.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var hadUnknownValues = oldValues.Values.Concat(newValues.Values).Any(p => p.Outcome != Outcome.Available);
        var parameters = oldValues.Keys.Union(newValues.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Where(id => oldValues.GetValueOrDefault(id)?.Outcome is null or Outcome.Available &&
                newValues.GetValueOrDefault(id)?.Outcome is null or Outcome.Available)
            .Select(id => new ParameterDifference(id, oldValues.GetValueOrDefault(id)?.Value, newValues.GetValueOrDefault(id)?.Value))
            .Where(change => change.Before != change.After).ToArray();
        return new CodingComparison(mismatch, parameters, bytes.ToArray(), Outcome.Available, Outcome.Available,
            hadUnknownValues ? "Parameters with unknown values were excluded." : null);
    }

    private static byte[]? ReadHex(string? hex)
    {
        if (string.IsNullOrEmpty(hex))
            return null;
        try { return Convert.FromHexString(hex); }
        catch (FormatException) { return null; }
    }

    private static bool Valid(string? value, int max) => !string.IsNullOrWhiteSpace(value) && value.Length <= max;
}
