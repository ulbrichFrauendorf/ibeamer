# UDS research

- ReadDataByIdentifier uses 22, with F190 for VIN. The positive response begins 62 F1 90. [udsoncan DID table](https://github.com/pylessard/python-udsoncan/blob/master/udsoncan/common/dids.py).
- ReadDTCInformation 19 02 returns 59 02, the availability mask and zero or more three-byte DTC plus one-byte status records. 19 04 and 19 06 have ECU-specific record payloads. [AUTOSAR diagnostics](https://www.autosar.org/fileadmin/standards/R18-10_R4.4.0_R1.5.0/AP/AUTOSAR_SWS_Diagnostics.pdf).
- 7F echoes the requested service and a negative-response code. NRC 78 extends the wait for a final response. DiagnosticSessionControl 10 and TesterPresent 3E use positive services 50 and 7E. [udsoncan services](https://github.com/pylessard/python-udsoncan/blob/master/doc/source/udsoncan/services.rst).
- ClearDiagnosticInformation 14 addresses a group. The simulator implements the all-DTC group FFFFFF and 54 positive response. Live clear requires separately verified ECU support and trustworthy safety telemetry.
- Optional live gateway identification uses standardized DIDs F180, F187, F188, F189, F18C and F191. Successful values are shown in hex until the target ECU's encoding is verified. [udsoncan DID table](https://github.com/pylessard/python-udsoncan/blob/master/udsoncan/common/dids.py).
- Codes, status flags and the ECU availability mask are preserved. BMW-specific DTC mappings, severity and record layouts require matching reference data. The application uses the default diagnostic session for its current live read workflow.
