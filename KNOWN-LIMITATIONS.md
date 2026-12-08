# Known limitations

Physical BMW behavior is unverified. See [vehicle testing](VEHICLE-TESTING.md) and [coding research](CODING-DATA-RESEARCH.md). Verified F30 inventory, FA/SVT/I-Step reads, detailed fault record interpretation, safety telemetry and live FEM_BODY coding require physical captures or lawful matching definitions. Simulator capabilities are synthetic and are always marked by mode.

- The live scan probes the gateway candidate only and is always marked partial. Model, chassis, production information and safety telemetry remain unavailable unless read from a verified source.
- The temperature dashboard can attempt standard coolant, oil and intake-air reads after manual F30 selection and ECU support checks. Physical readings remain unverified. Live gearbox and other BMW-specific temperature channels require verified ECU definitions and are unavailable in the current profile.
- The definition importer supports application-format JSON. Proprietary CAFD/NCD parsing, conditional definitions, manufacturer-specific fault mappings and physical coding-block validation are pending.
- SQLite stores immutable scans and coding data as versioned records with indexed summary fields and a separate reference database. The proposed fully normalized per-ECU/per-fault schema remains pending.
- Raw HSFZ frame capture is limited to the simulator. Live logging contains packet metadata. Automatic live session renewal and physical estimator checks require further verification.
- Windows x64 is the supported build target. The unsigned installer's payload integrity and the unpacked executable were verified locally. Clean-machine installation and uninstallation require a separate verification environment.
