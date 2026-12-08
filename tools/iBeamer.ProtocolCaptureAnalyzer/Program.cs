using System.Globalization;
using iBeamer.Protocol.Hsfz;

if (args is not [var path])
{
    Console.Error.WriteLine("Usage: iBeamer.ProtocolCaptureAnalyzer <HSFZ capture v1 file>");
    return 2;
}

try
{
    if (new FileInfo(path).Length > 32 * 1024 * 1024)
        throw new InvalidDataException("Capture exceeds the 32 MiB inspection limit.");
    using var file = File.OpenText(path);
    if (await file.ReadLineAsync() != "# Invensys BMW simulator HSFZ capture v1")
        throw new InvalidDataException("Unsupported capture format.");
    Console.WriteLine("line,direction,hsfz_control,body_length");
    var number = 1;
    var invalid = false;
    while (await file.ReadLineAsync() is { } line)
    {
        number++;
        if (line.StartsWith('#'))
            continue;
        var fields = line.Split(' ', 3);
        try
        {
            if (fields is not [_, "tx" or "rx", var data] || data.Length > (Frame.MaxBody + Frame.HeaderSize) * 2)
                throw new InvalidDataException("Bad capture row.");
            var frame = Frame.Decode(Convert.FromHexString(data));
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{number},{fields[1]},0x{(ushort)frame.Control:X4},{frame.Body.Length}"));
        }
        catch (Exception error) when (error is FormatException or InvalidDataException)
        {
            Console.Error.WriteLine($"Invalid frame at line {number}.");
            invalid = true;
        }
    }
    return invalid ? 1 : 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
{
    Console.Error.WriteLine("Capture could not be opened or has an invalid format.");
    return 1;
}
