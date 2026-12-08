# Architecture decisions

- Domain types own diagnostic state and persistence-neutral models. Protocol implementations remain reusable without the desktop or EF Core.
- Application use cases depend on diagnostic and storage ports. The host composes them using Microsoft DI and routes an explicit list of typed CQRS operations. A small in-process dispatcher avoids external mediator licensing and configuration.
- HSFZ owns discovery and framing. One outstanding exchange per TCP connection allows correlation without inventing a wire transaction ID. UDS owns the service allowlist and parsing.
- SQLite lives under per-user local application data. Fault-clear audits use foreign keys to retain the confirmation, recheck and final verification scans. Final verification and the corresponding audit update commit together.
- Scan purpose, requested ECU addresses and completeness within scope are distinct. History trends use complete full-vehicle scans with matching vehicle, mode and ECU scope. Legacy scans with ambiguous scope are kept as scope unknown. History and catalogue navigation use stable cursors.
- Electron main owns backend processes. Angular receives a narrow, typed bridge. The renderer gets structured errors and does not open vehicle sockets.
- The solution, assemblies, tools and desktop package use the iBeamer name. The Electron application ID, renderer origin and backend data path stay compatible with the earlier build. If an older Electron profile exists and the new profile has not been created, the desktop reuses it.

## Open decisions

Confirm the Invensys NG package source and its Angular peer ranges. Verify a capture from the reference F30 for discovery response variants, gateway identification, inventory, FA/SVT/I-Step and FEM_BODY coding. Document ECU capability and safety-signal evidence before enabling live clear.
