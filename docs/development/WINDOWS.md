# Windows development and verification

Set up the .NET 10 SDK, Node 26 and the locked npm dependencies from the repository root. On CI, the Windows workflow runs NUnit and Playwright, publishes both self-contained x64 executables and packages the NSIS installer.

```powershell
dotnet build Invensys.Bmw.slnx
npm --prefix src/Invensys.Bmw.Desktop run build
npm --prefix src/Invensys.Bmw.Desktop exec -- electron --version
npm --prefix src/Invensys.Bmw.Desktop test
```

For a packaging check, run the simulator workflow from the unpacked release build, then run the generated NSIS installer on a clean Windows x64 machine. Verify discovery, scan persistence across restarts and uninstall. Confirm the installed host starts without a preinstalled .NET runtime. The current validation environment and remaining checks are recorded in [implementation status](../../IMPLEMENTATION-STATUS.md).

## Local data

The diagnostic host creates `%LOCALAPPDATA%\Invensys\BMW Diagnostics\history.sqlite` and `reference.sqlite`. The Settings page displays the effective directory. Tests use separate temporary databases. The application theme remains in the Electron profile. Export records through the application's save dialog.

## Troubleshooting

- If startup reports an unavailable host in a source checkout, build the .NET solution in Debug and check for `src/Invensys.Bmw.Host/bin/Debug/net10.0/Invensys.Bmw.Host.exe`. Use **Restart diagnostic host** to retry the handshake after a failure.
- If loopback discovery returns nothing, stop the simulator from the Connection page and start another discovery. Diagnostic tests use ephemeral ports to avoid conflicts.
- For a physical ENET connection, select the Ethernet adapter that has a valid IPv4 link-local or appropriate subnet address. A discovery timeout differs from a TCP connection timeout. Use the [read-only validation procedure](../../VEHICLE-TESTING.md) for the initial F30 test.
- Run the host with `--protocol-log` to log HSFZ control words, direction and lengths to stderr. Scope the data directory with `INVENSYS_BMW_DATA_DIRECTORY` for isolated development and testing.
