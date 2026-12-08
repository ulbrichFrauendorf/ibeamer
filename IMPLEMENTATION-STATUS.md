# Implementation status

The project is a simulator-validated development release. No physical BMW was contacted. The live F30 release remains partial.

| Milestone | Implemented | Unit / simulator verification | Physical or release status |
| --- | --- | --- | --- |
| 1. Foundation | .NET 10 solution, typed NDJSON JSON-RPC, Electron lifecycle, standalone Angular, Invensys NG, light/dark theme, EF Core migrations and Windows CI workflow | Host handshake and isolated SQLite database exercised in NUnit and Electron | Windows CI is configured. Hosted CI execution is pending. |
| 2. Protocol engine | Bound-interface TCP/UDP HSFZ, discovery, VIN, response correlation, timing, cancellation, metadata logging, loopback capture and C# simulator | Framing, fragmentation, coalescing, pending responses, corruption, cancellation and reconnect exercised | Real vehicle tested: no. Read-only procedure is documented. |
| 3. Diagnostics | Versioned gateway candidate catalogue, simulated ECU inventory, fault history, status flags, audited simulator clearing, uncertain-outcome handling | Simulator covers complete and partial scans, incorrect clear authorization, unsafe conditions and returned or indeterminate faults | Live inventory remains partial. Live clear is unsupported pending verified safety signals. |
| 4. Desktop | Connection wizard, dashboard, temperatures, grouped faults, ECU details, reports, settings and scan history | All five Playwright scenarios passed in both builds, including eight simulated temperature channels, manual and automatic refresh, and clearing the display on simulator exit | Physical temperature readings remain unverified. Live gearbox and BMW-specific readings need verified ECU definitions. |
| 5. Vehicle configuration | Simulated vehicle order and integration levels, versioned local snapshots and explicit live unsupported results | Configuration workflow through the simulator | Physical FA, SVT and I-Step procedures remain unverified. |
| 6. Coding | Exact raw simulator bytes, CAFD matching, validated definition imports, read-only decoding and immutable storage | NUnit covers masks, scaling, unknown bytes, version mismatch and malformed data | Partially implemented. Live FEM_BODY is blocked by missing verified procedure and matching lawful reference data. |
| 7. Coding explorer | ECU selector, grouped parameters, search, raw view, snapshot compare and binary/JSON/CSV export | Backend functional tests and desktop workflow | Coding modification is unsupported. Live decoded coverage is unavailable. |
| 8. Packaging | Self-contained Windows x64 host and simulator, production renderer, branding and unsigned NSIS installer | The unpacked packaged application passed the Playwright simulator and security tests. The installer payload passed 7-Zip archive verification. | Clean-system install and uninstall verification remains pending. |

## Build evidence

- The renamed solution built with zero warnings and errors. All 47 NUnit cases passed, including advertised-channel gating, negative temperatures, malformed data and missing simulator channels. The opt-in physical suite was excluded.
- Playwright verified discovery, VIN, scan, fault filtering and details, confirmed clearing, coding reads and comparisons, history, theme persistence, recovery after host or simulator exit, and renderer IPC restrictions. [Development report](src/iBeamer.Desktop/playwright-report/index.html), [packaged report](src/iBeamer.Desktop/playwright-report/packaged/index.html).
- The self-contained .NET executables completed a separate loopback scan and packet-capture smoke test. The reference importer validated and imported the synthetic v2 definition into a temporary database.
- The renamed standalone host reopened the previous build's SQLite databases and preserved its saved settings in an isolated upgrade check.
- Angular runtime 22.2.3 and Invensys NG 23.5.3 were verified from installed manifests. Invensys NG declares Angular `^22.2.3` peers. The component catalogue omits the published `PageHeaderActionsDirective` export, which the 23.5.3 page layout requires. The project uses the published directive.
- The NuGet and npm production dependency audits reported no vulnerable packages. The npm development tree retains moderate glob/minimatch advisories through electron-builder. The high-severity development findings were resolved by updating the Angular builder and pinning a patched tar version.
- Current limits and independent release work are listed in [known limitations](KNOWN-LIMITATIONS.md).

## Code review fixes

| Finding | Verification |
| --- | --- |
| 1. Scoped scan history | A preview and single-ECU clear preserve comparable full scans with fault totals of 3 and 1. |
| 2. Confirmation evidence | SQLite rejects deletion of snapshots linked to successful, rejected and interrupted audits. Deleting an unconfirmed preview prevents dispatch. A legacy database smoke test verified that existing audit references gain the same protection. |
| 3. Final clear verification | A clean immediate read followed by timeout remains indeterminate. New and returning codes appear in the persisted audit. |
| 4. Explicit coding offsets | Host validation and import reject missing, null, duplicate and out-of-range offsets. A CLI smoke test rejects a missing offset and imports explicit zero and nonzero offsets. |
| 5. Coding comparison availability | Missing definitions in either direction produce no inferred removals. Raw byte comparison remains available. |
| 6. ECU communication failures | Loopback identification retains VIN, stops after timeout and continues past an explicitly unsupported optional identifier. |
| 7. IPC cancellation | The writer test cancels after output begins and verifies that the following JSON-RPC frame still parses independently. |
| 8. Fault records | Protocol tests exercise matching, absent, truncated, wrong-record and wrong-DTC synthetic replies for snapshots and extended data. |
| 9. Pagination | Functional tests retrieve four large imports through summary pages. History tests traverse 502 records and reach an older coding snapshot directly. |
| 10. Stale desktop state | Desktop tests cover ECU switching, child process exit and reconnecting to a different simulator scenario with the same VIN. |

## Installer artifact

[iBeamer-Setup-0.1.0-x64.exe](src/iBeamer.Desktop/release/iBeamer-Setup-0.1.0-x64.exe) · 181,475,109 bytes

SHA-256 `9f1cbdf92ef41c7d59e88920c67a787237b6a6be01583c29ea4e699a2e89ed59`
