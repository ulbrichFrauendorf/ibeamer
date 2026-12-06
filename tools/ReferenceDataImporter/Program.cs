using System.Text.Json;
using Invensys.Bmw.Application;
using Invensys.Bmw.Coding;
using Invensys.Bmw.Contracts;
using Invensys.Bmw.Infrastructure;

bool import = args is [_, "--import", _];
if (args.Length != 1 && !import)
{
    Console.Error.WriteLine("Usage: ReferenceDataImporter <definition.json> [--import <data-directory>]");
    return 2;
}

using var stopping = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stopping.Cancel(); };
var ct = stopping.Token;
try
{
    await using var source = File.OpenRead(args[0]);
    if (source.Length is <= 0 or > CodingDefinitionJson.MaxBytes)
        throw new InvalidDataException("Definition must be 1 to 350,000 bytes.");
    using var reader = new StreamReader(source, new System.Text.UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false);
    var definition = CodingDefinitionJson.Parse(await reader.ReadToEndAsync(ct), WireJson.Options);
    var errors = CodingDecoder.Validate(definition);
    if (errors.Length != 0)
    {
        foreach (var error in errors)
            Console.Error.WriteLine(error);
        return 1;
    }
    if (import)
    {
        var store = new LocalStore(args[2]);
        await store.InitializeAsync(ct);
        await store.ImportDefinitionAsync(definition, ct);
    }
    Console.WriteLine(import ? "Coding definition imported." : "Coding definition is valid.");
    return 0;
}
catch (OperationCanceledException) { return 130; }
catch (Exception error) when (error is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or
    OperationRejectedException or System.Text.DecoderFallbackException)
{
    Console.Error.WriteLine("Coding definition could not be validated or imported: " + error.Message);
    return 1;
}
