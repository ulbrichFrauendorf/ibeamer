# UDS research

- ReadDataByIdentifier uses 22, with F190 for VIN. The positive response begins 62 F1 90. [udsoncan DID table](https://github.com/pylessard/python-udsoncan/blob/master/udsoncan/common/dids.py).
- ReadDTCInformation 19 02 returns 59 02, the availability mask and zero or more three-byte DTC plus one-byte status records. 19 04 and 19 06 have ECU-specific record payloads. [AUTOSAR diagnostics](https://www.autosar.org/fileadmin/standards/R18-10_R4.4.0_R1.5.0/AP/AUTOSAR_SWS_Diagnostics.pdf).
- 7F echoes the requested service and a negative-response code. NRC 78 extends the wait for a final response. DiagnosticSessionControl 10 and TesterPresent 3E use positive services 50 and 7E. [udsoncan services](https://github.com/pylessard/python-udsoncan/blob/master/doc/source/udsoncan/services.rst).
- ClearDiagnosticInformation 14 addresses a group. The simulator implements the all-DTC group FFFFFF and 54 positive response. Live clear requires separately verified ECU support and trustworthy safety telemetry.
- Optional live gateway identification uses standardized DIDs F180, F187, F188, F189, F18C and F191. Successful values are shown in hex until the target ECU's encoding is verified. [udsoncan DID table](https://github.com/pylessard/python-udsoncan/blob/master/udsoncan/common/dids.py).
- Codes, status flags and the ECU availability mask are preserved. BMW-specific DTC mappings, severity and record layouts require matching reference data. The application uses the default diagnostic session for its current live read workflow.

## Component temperatures

On an operator-selected F30, the read-only temperature provider checks standard OBD data exposed through UDS service 22 at engine address `12`. The published ENET implementation documents the DME address and the standard `F400–F4FF` range. SAE defines the mappings from legacy OBD PIDs to the OBD-on-UDS data ranges. These references establish the basis for an implementation, while support on the reference F30 depends on the ECU responses and awaits VIN-pinned validation. [Boostline ENET channel documentation](https://github.com/clucraft/Boostline#channels-on-a-real-car), [SAE J1979-2](https://saemobilus.sae.org/standards/j1979-2_202104-e-e-diagnostic-test-modes-obdonuds).

| Channel | Support bitmap | DID | Payload |
| --- | --- | --- | --- |
| Engine coolant | F400, PID 05 | F405 | One byte minus 40 °C |
| Intake air | F400, PID 0F | F40F | One byte minus 40 °C |
| Engine oil | F440, PID 5C | F45C | One byte minus 40 °C |

Each support bitmap contains exactly four big-endian bytes. The application reads a temperature DID only when its bit is set. Rejected, unsupported, missing and malformed data has no numeric value. A timeout stops communication on the failed connection. Sampling uses the existing session without automatic reconnect or any UDS write operation.

BMW documents a transmission temperature signal on some N20/N26 automatic F30 variants. This bulletin does not specify a diagnostic read procedure or scaling. The live gearbox row is marked unsupported until the procedure is verified for the installed EGS. [BMW service bulletin SI B12 04 17](https://static.nhtsa.gov/odi/tsbs/2017/MC-10146572-9999.pdf).
