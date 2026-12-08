# iBeamer

An offline Windows desktop application with a native .NET 10 HSFZ/UDS engine, an Electron and Invensys NG desktop, local SQLite storage and a standalone loopback ECU simulator. The initial physical target is a 2014 BMW F30 320i. Physical coverage is tracked separately from the simulated workflow in [implementation status](IMPLEMENTATION-STATUS.md).

## Run from source

Install the .NET 10 SDK and Node.js 26 on Windows x64. Restore dependencies once to build from source. Normal application use is offline.

```powershell
dotnet test iBeamer.slnx --filter "TestCategory!=PhysicalVehicle"
npm --prefix src/iBeamer.Desktop ci
npm --prefix src/iBeamer.Desktop run build
npm --prefix src/iBeamer.Desktop start
```

For the hardware-free workflow, open **Connection**, select **Loopback simulator**, and use **Discover vehicles**. Connect to the returned gateway and open **Dashboard** to run a scan. The top bar and saved records identify simulator data. In **Fault codes**, expand an ECU to inspect its stored codes and raw record data. The simulator clear workflow shows an exact scope, preserves the original scan, and records the results in **Scan history**. Read and compare coding snapshots in **Coding explorer**.

The simulator can also run as a standalone program with TCP and UDP ports and a scenario as arguments. Port zero selects an ephemeral port. It listens only on IPv4 loopback.

```powershell
dotnet run --project tools/iBeamer.EcuSimulator -- 6801 6811 "Faults, Fragmented, Pending"
```

## Component temperatures

Open **Temperatures** from the dashboard or the Vehicle menu. The page reads the current temperatures on entry, shows the source ECU and availability for each channel, and offers manual or five-second automatic refresh. Values are in Celsius.

For a physical vehicle, select **BMW F30** on the Connection page. iBeamer checks which standard engine temperature channels the ECU advertises before reading them. Live gearbox and additional BMW-specific channels require verified definitions for their ECU variants. The loopback simulator supplies clearly labelled synthetic engine, gearbox and control-module readings.

## Windows packaging

```powershell
dotnet publish src/iBeamer.Host -c Release -r win-x64 --self-contained true -o out/ibeamer/host
dotnet publish tools/iBeamer.EcuSimulator -c Release -r win-x64 --self-contained true -o out/ibeamer/simulator
npm --prefix src/iBeamer.Desktop run package:win
```

The NSIS installer is written to `src/iBeamer.Desktop/release`. It includes both self-contained .NET programs. The development installer is unsigned. See [deployment and troubleshooting](docs/development/WINDOWS.md) for verification commands and data paths.

## Coverage and safety

- [Implementation status](IMPLEMENTATION-STATUS.md) and [known limitations](KNOWN-LIMITATIONS.md)
- [Architecture](ARCHITECTURE.md), [HSFZ](PROTOCOL-HSFZ.md), [UDS](PROTOCOL-UDS.md) and [F30 catalogue](BMW-F30-ECU-CATALOGUE.md)
- [Coding research](CODING-DATA-RESEARCH.md) and [reference-data format](REFERENCE-DATA.md)
- [Physical F30 test procedure](VEHICLE-TESTING.md), [clear safety](SAFETY.md) and [desktop security](SECURITY.md)
- [Third-party notices](THIRD-PARTY-NOTICES.md)
