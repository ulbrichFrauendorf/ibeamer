# Implementation backlog

| Milestone | Acceptance |
| --- | --- |
| 1. Foundation | Windows builds .NET and strict Angular. Electron obtains a compatible host handshake with no direct renderer sockets. SQLite migration applies on a fresh database. |
| 2. Protocol | A loopback UDP discovery and TCP HSFZ exchange returns the simulator VIN. Unit tests cover frame lengths and UDS response validation. Publish a live read-only test procedure. |
| 3. Diagnostics | A scan retains each target outcome. A confirmed simulator clear saves before and after results, records indeterminate operations, and rejects stale or reused authorization. |
| 4. Desktop | Playwright exercises connection, scans, fault filters and details, clearing, and history in real Invensys NG views. |
| 5. Vehicle configuration | Versioned simulated VO and integration data are visible. Live coverage depends on verified gateway reads. |
| 6. Raw coding and definitions | Simulator persists exact raw bytes and decodes matching definitions. Physical FEM_BODY evidence and lawful definitions independently qualify live coverage. |
| 7. Coding explorer | Browse, filter, compare and export configuration with no mutation operation. |
| 8. Release | Install a self-contained x64 NSIS build on a clean Windows system, launch and complete a simulator scan. |

Implement the desktop/host contract first, then loopback protocol exchange, diagnostics and history, and then coding. Simulated support counts only toward simulator acceptance. See [implementation status](IMPLEMENTATION-STATUS.md).
