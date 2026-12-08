# Physical F30 validation

Physical tests require explicit authorization, a target IPv4 address, a selected Ethernet adapter and the expected VIN. Use a direct ENET cable on an isolated interface. Confirm the adapter has an IPv4 address, typically link-local, and record link and discovery separately from TCP reachability. First verify the VIN via F190, then perform individually authorized read-only checks. Stop on a VIN mismatch. Do not run a live clear for initial validation.

Normal tests use loopback only. Record vehicle model, observed firmware and per-operation outcomes separately. For shared packet evidence, redact VIN and other identifying bytes. No physical test has been performed in this workspace.

After obtaining authorization, set `INVENSYS_BMW_ALLOW_PHYSICAL_READ=1`, `INVENSYS_BMW_PHYSICAL_IPV4`, `INVENSYS_BMW_PHYSICAL_ADAPTER` and `INVENSYS_BMW_EXPECTED_VIN` in the local shell. The interface ID is the Ethernet adapter ID and IPv4 pair returned by `connection.getAdapters`. Run only the VIN verification case:

```powershell
dotnet test tests/iBeamer.Tests.VehicleIntegration --filter "FullyQualifiedName=iBeamer.Tests.VehicleIntegration.PhysicalF30Tests.VerifyGatewayVinReadOnly"
```

The physical test project contains no clear test.

For a separately authorized temperature check, connect the VIN-pinned vehicle with **BMW F30** selected, open **Temperatures**, and leave automatic refresh off initially. Record which standard channels the engine ECU advertises. Compare available readings in Celsius against a trusted diagnostic tool on the same vehicle and under the same conditions. Document ECU identification and negative responses separately. Additional gearbox coverage requires an identified EGS variant and evidence of its read request, payload layout and scaling.
