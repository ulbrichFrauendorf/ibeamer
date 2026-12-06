using Invensys.Bmw.Application;
using Invensys.Bmw.Coding;
using Invensys.Bmw.Diagnostics;
using Invensys.Bmw.Host;
using Invensys.Bmw.Infrastructure;
using Invensys.Bmw.Protocol.Hsfz;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Events;

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Is(args.Contains("--protocol-log", StringComparer.Ordinal) ? LogEventLevel.Debug : LogEventLevel.Information)
    .WriteTo.Console(standardErrorFromLevel: LogEventLevel.Verbose)
    .CreateLogger();

var location = Environment.GetEnvironmentVariable("INVENSYS_BMW_DATA_DIRECTORY") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Invensys", "BMW Diagnostics");
using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) => { eventArgs.Cancel = true; shutdown.Cancel(); };

try
{
    var store = new LocalStore(location);
    await store.InitializeAsync(shutdown.Token);
    await store.ImportDefinitionAsync(CodingDecoder.SimulatorDefinition, shutdown.Token);
    await using var output = Console.OpenStandardOutput();
    await using var input = Console.OpenStandardInput();
    var writer = new RpcWriter(output);
    await using var capture = args.Contains("--capture-simulator", StringComparer.Ordinal) ? new SimulatorCapture(store.Location) : null;
    Action<bool, Frame>? captureFrame = capture is null ? null : capture.Record;
    var services = new ServiceCollection()
        .AddSingleton<ILocalStore>(store)
        .AddSingleton<INotifications>(writer)
        .AddSingleton(writer)
        .AddSingleton<IVehicleDiagnostics>(_ => new VehicleDiagnostics(packet =>
            Log.Debug("HSFZ frame outgoing={Outgoing} control={Control} length={Length}", packet.Outgoing, packet.Control, packet.Length),
            captureFrame))
        .AddSingleton<DiagnosticOperations>()
        .AddSingleton<Operations>()
        .AddSingleton<RpcServer>();
    await using var provider = services.BuildServiceProvider();
    await provider.GetRequiredService<RpcServer>().RunAsync(input, shutdown.Token);
    return 0;
}
catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
{
    return 0;
}
catch (Exception error)
{
    if (Environment.GetEnvironmentVariable("INVENSYS_BMW_DEVELOPMENT_ERRORS") == "1")
        Log.Error(error, "Host startup or shutdown failed");
    else
        Log.Error("Host startup or shutdown failed with {FailureType}", error.GetType().Name);
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}
