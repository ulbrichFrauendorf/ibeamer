# Reference data

Store provenance and a version for imported definitions. Use exact ECU variant and CAFD version matching. Keep unknown faults and undecoded coding visible with raw values. A software repository license does not establish redistribution rights for independently sourced BMW datasets. No BMW coding databases are bundled.

The Settings page and CLI share one parser for the application's JSON definition format. Definitions require `cafd`, `version`, `variant`, `mode`, `source`, `byteLength` and `parameters`. Each parameter explicitly supplies `id`, `name`, `group`, `offset`, `length` and `encoding`. Use `offset: 0` for the first byte. The parser rejects duplicate field names. Valid encodings include `unsigned-be`, `unsigned-le`, `ascii` and `hex`. Definition keys include simulator/live mode. Imports preserve existing definitions and reject a different record with the same key.

Coding comparison reports raw byte changes whenever both raw snapshots are valid. Parameter comparison requires two successful decodes for the same CAFD identifier and ECU variant. The explorer reports unavailable comparison and unknown values explicitly.

The [synthetic v2 definition](data/cafd-definitions/simulator-example-v2.json) can be used with the simulator version-mismatch scenario. Validate it without changing local state:

```powershell
dotnet run --project tools/iBeamer.ReferenceDataImporter -- data/cafd-definitions/simulator-example-v2.json
```

To import through the tool, add `--import <data-directory>`. The versioned [simulator fault catalogue](data/fault-codes/simulator-v1.json) provides fixture descriptions only.
