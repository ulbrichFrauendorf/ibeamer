# Loopback simulator fixture protocol

The standalone C# simulator shares the TCP HSFZ frame codec with the host and serves HSFZ discovery over UDP. It binds to 127.0.0.1 only. The host rejects simulator targets outside that address and verifies the synthetic fixture VIN. Fixture addresses A0, A1 and A2 and the synthetic DIDs below have no defined meaning on physical BMW ECUs.

| Fixture DID | Target | Response data |
| --- | --- | --- |
| FD01 | A0 | ASCII CAFD identifier and version separated by a vertical bar |
| FD02 | 10 | Three bytes for motion, ignition and voltage in tenths of a volt |
| FD03 | 10 | UTF-8 JSON vehicle order |
| FD04 | 10 | UTF-8 JSON integration levels |
| FD05 | A0 | Exact synthetic coding bytes |
| FD06 | 10 | Byte list of the four fixture ECU addresses |
| FD07 | 10, A0, A1, A2 | Version byte 01 followed by zero or more records with one channel ID byte and a signed big-endian 16-bit value in tenths of a degree Celsius |

The temperature fixture has gateway and body module electronics, engine coolant and oil, intake air, engine control module electronics, gearbox fluid and gearbox control module electronics. The `TemperatureGaps` scenario omits one channel and returns an unsupported response for one module. FD07 is blocked in live mode.

The all-DTC clear group exercises the application workflow. A disconnect during clear can happen after the command took effect, and the scan/audit retains that uncertainty. Combine named scenarios with commas on the simulator command line. Invalid frame length and unexpected acknowledgement scenarios are intended for loopback parser tests.

The host's `--capture-simulator` switch writes bounded raw TCP frame captures under `captures` in the local data directory. The analyzer produces a shareable CSV with direction, control word and body length, omitting the raw bytes and identifiers:

```powershell
dotnet run --project tools/iBeamer.ProtocolCaptureAnalyzer -- <capture-path>
```
