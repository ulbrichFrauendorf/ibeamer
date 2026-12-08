using iBeamer.EcuSimulator;

var tcp = args.Length > 0 ? int.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture) : 6801;
var udp = args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 6811;
var scenario = args.Length > 2 ? Enum.Parse<Scenario>(args[2], ignoreCase: true) : Scenario.Faults;
using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) => { eventArgs.Cancel = true; shutdown.Cancel(); };
await using var simulator = new Simulator(tcp, udp, scenario);
Console.WriteLine($"SIMULATOR {simulator.TcpPort} {simulator.UdpPort} {scenario}");
if (Console.IsInputRedirected)
    await Console.In.ReadLineAsync(shutdown.Token);
else
{
    try { await Task.Delay(Timeout.InfiniteTimeSpan, shutdown.Token); }
    catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
}
