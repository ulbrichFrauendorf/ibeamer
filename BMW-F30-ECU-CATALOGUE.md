# F30 ECU catalogue research

Candidate gateway ZGW at 0x10 is corroborated by [klartext](https://github.com/HadiCherkaoui/klartext). A response proves reachability for a requested operation. A timeout alone does not prove absence.

The versioned [F30 candidate catalogue](data/chassis/f30-v1.json) contains the gateway only and marks inventory coverage incomplete. Selecting F30 manually records the operator's platform choice separately from the chassis obtained from a vehicle.

Candidate module families for the reference vehicle include DME or DDE, FEM_BODY, REM, KOMBI, DSC, ACSM, IHKA, EPS, EGS, ICM and one of several head-unit variants. PDC may be separate. Collect VIN-pinned inventory evidence and precise address provenance before enabling a probe for each family. The simulator catalogue is separate and its addresses provide no evidence for physical inventory.

The separate temperature provider has a restricted standard-channel probe at engine ECU candidate address `12` for manually selected F30 sessions. This probe does not add the DME to the fault-scan inventory. Its evidence and channel gates are described in [UDS research](PROTOCOL-UDS.md#component-temperatures).
