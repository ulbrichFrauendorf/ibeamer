using System.Diagnostics;
using System.Text.Json;
using iBeamer.EcuSimulator;
using iBeamer.Application;
using NUnit.Framework;

namespace iBeamer.Tests.Functional;

public sealed class HostTests
{
    [Test]
    public async Task JsonRpcHostRunsDiagnosticAndCodingPipelineOverStdio()
    {
        using var testDeadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CurrentContext.CancellationToken);
        testDeadline.CancelAfter(TimeSpan.FromSeconds(30));
        var ct = testDeadline.Token;
        var storage = Directory.CreateTempSubdirectory("invensys-bmw-rpc-");
        await using var simulator = new Simulator(scenario: Scenario.Faults);
        using var process = new Process { StartInfo = CreateStartInfo(storage.FullName) };
        try
        {
            Assert.That(process.Start(), Is.True);
            var stderr = process.StandardError.ReadToEndAsync(ct);
            var version = await CallAsync("application.getVersion", new { });
            Assert.That(version.GetProperty("protocolVersion").GetInt32(), Is.EqualTo(3));
            Assert.That(version.GetProperty("product").GetString(), Is.EqualTo("iBeamer"));
            var connection = await CallAsync("connection.connect", new
                { mode = "simulator", address = "127.0.0.1", port = simulator.TcpPort, expectedVin = Simulator.Vin });
            Assert.That(connection.GetProperty("connected").GetBoolean(), Is.True);
            var temperatures = await CallAsync("vehicle.readTemperatures", new { });
            Assert.That(temperatures.GetProperty("mode").GetString(), Is.EqualTo("simulator"));
            Assert.That(temperatures.GetProperty("readings").EnumerateArray().Single(row => row.GetProperty("id").GetString() == "gearbox-fluid")
                .GetProperty("celsius").GetDecimal(), Is.EqualTo(73.8m));
            var scan = await CallAsync("diagnostics.readAll", new { });
            Assert.That(scan.GetProperty("complete").GetBoolean(), Is.True);
            var saved = await CallAsync("history.get", new { id = scan.GetProperty("id").GetGuid() });
            Assert.That(saved.GetProperty("faultCount").GetInt32(), Is.EqualTo(3));
            var snapshot = await CallAsync("coding.read", new { address = 0xa0 });
            var snapshotId = snapshot.GetProperty("value").GetProperty("id").GetGuid();
            var decoded = await CallAsync("coding.decode", new { id = snapshotId });
            Assert.That(decoded.GetProperty("parameters").GetArrayLength(), Is.EqualTo(3));
            var export = await CallAsync("coding.export", new { id = snapshotId, format = "raw" });
            Assert.That(Convert.ToHexString(Convert.FromBase64String(export.GetProperty("base64").GetString()!)), Is.EqualTo("012A0064FF"));

            var preview = await CallAsync("diagnostics.previewClear", new { address = 0xa0 });
            var audit = await CallAsync("diagnostics.clear", new { token = preview.GetProperty("token").GetGuid(), confirmed = true });
            Assert.That(audit.GetProperty("results")[0].GetProperty("status").GetString(), Is.EqualTo("cleared"));
            var forbidden = await CallAsync("executeDiagnosticCommand", new { }, expectError: true);
            Assert.That(forbidden.GetProperty("code").GetInt32(), Is.EqualTo(-32601));
            var malformed = await CallAsync("diagnostics.clear", new { confirmed = true }, expectError: true);
            Assert.That(malformed.GetProperty("code").GetInt32(), Is.EqualTo(-32602));

            const string definition = """
                {"cafd":"SIM-REVIEW","version":"1","variant":"SIM-FEM","mode":"simulator","source":"Synthetic test",
                 "byteLength":5,"parameters":[{"id":"A","name":"A","group":"A","length":1,"encoding":"hex"OFFSET}]}
                """;
            foreach (var offset in new[] { "", ",\"offset\":null", ",\"offset\":-1", ",\"offset\":5", ",\"offset\":0,\"OFFset\":1" })
            {
                var json = definition.Replace("OFFSET", offset, StringComparison.Ordinal);
                Assert.That((await CallAsync("catalogue.validate", new { json })).GetArrayLength(), Is.GreaterThan(0));
                await CallAsync("catalogue.import", new { json }, expectError: true);
            }
            Assert.That((await CallAsync("catalogue.list", new { })).GetProperty("items").GetArrayLength(), Is.EqualTo(1));
            foreach (var offset in new[] { 0, 2 })
            {
                var json = definition.Replace("SIM-REVIEW", $"SIM-REVIEW-{offset}", StringComparison.Ordinal)
                    .Replace("OFFSET", $",\"offset\":{offset}", StringComparison.Ordinal);
                var imported = await CallAsync("catalogue.import", new { json });
                Assert.That(imported.GetProperty("parameters")[0].GetProperty("offset").GetInt32(), Is.EqualTo(offset));
            }
            for (var index = 0; index < 24; index++)
            {
                var json = JsonSerializer.Serialize(new
                {
                    cafd = $"SIM-LARGE-{index:D2}", version = "1", variant = "SIM-FEM", mode = "simulator", source = "Synthetic test",
                    byteLength = 5,
                    parameters = Enumerable.Range(0, index < 4 ? 200 : 1).Select(n => new { id = n.ToString(), name = "Test",
                        group = "Test", description = new string('x', 1400), offset = 0, length = 1, encoding = "hex" })
                });
                await CallAsync("catalogue.import", new { json });
            }
            var first = await CallAsync("catalogue.list", new { });
            Assert.That(first.GetProperty("items").GetArrayLength(), Is.EqualTo(25));
            var second = await CallAsync("catalogue.list", new { after = first.GetProperty("next") });
            Assert.That(second.GetProperty("items").GetArrayLength(), Is.EqualTo(2));
            var full = await CallAsync("catalogue.get", new { cafd = "SIM-LARGE-00", version = "1", variant = "SIM-FEM", mode = "simulator" });
            Assert.That(full.GetProperty("parameters").GetArrayLength(), Is.EqualTo(200));
            process.StandardInput.Close();
            await process.WaitForExitAsync(ct);
            Assert.That(process.ExitCode, Is.Zero, await stderr);

            async Task<JsonElement> CallAsync(string method, object parameters, bool expectError = false)
            {
                var id = Guid.NewGuid().ToString();
                var message = JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = parameters }, WireJson.Options);
                await process.StandardInput.WriteLineAsync(message.AsMemory(), ct);
                while (await process.StandardOutput.ReadLineAsync(ct) is { } line)
                {
                    using var document = JsonDocument.Parse(line);
                    var root = document.RootElement;
                    if (root.TryGetProperty("id", out var responseId) && responseId.GetString() == id)
                    {
                        var key = expectError ? "error" : "result";
                        if (!root.TryGetProperty(key, out var value))
                            Assert.Fail(line);
                        return value.Clone();
                    }
                }
                throw new InvalidOperationException("Host stopped before replying. " + await stderr);
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
            storage.Delete(recursive: true);
        }
    }

    private static ProcessStartInfo CreateStartInfo(string storage)
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var configuration = output.Parent!.Name;
        var root = output;
        while (root.Parent is { } parent && !File.Exists(Path.Combine(root.FullName, "iBeamer.slnx")))
            root = parent;
        var executable = Path.Combine(root.FullName, "src", "iBeamer.Host", "bin", configuration, "net10.0",
            OperatingSystem.IsWindows() ? "iBeamer.Host.exe" : "iBeamer.Host");
        return new ProcessStartInfo(executable)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            Environment = { ["INVENSYS_BMW_DATA_DIRECTORY"] = storage }
        };
    }
}
