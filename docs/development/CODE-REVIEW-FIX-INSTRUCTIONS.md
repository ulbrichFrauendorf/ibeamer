# Invensys BMW Diagnostics code review and agent instructions

This records the original review. See [implementation status](../../IMPLEMENTATION-STATUS.md#code-review-fixes) for the fixes and regression evidence.

**Request changes before release.** Address the P1 findings first. They affect the accuracy of diagnostic history, evidence retained after a clear, and how coding values are interpreted. Five findings were reproduced through the existing Debug host using temporary SQLite databases and synthetic inputs. The others follow from the source paths below.

## Instructions for the fixing agent

Read AGENTS.md, SAFETY.md, SECURITY.md and IMPLEMENTATION-STATUS.md. Work in the existing solution. Add a failing regression test for each finding, implement the smallest complete fix, then run the relevant tests. Update C# records, TypeScript contracts, Electron validation, persistence migrations and shared documentation together when a contract changes. Preserve existing histories, including records whose scope cannot be resolved.

Use only isolated temporary databases and synthetic loopback traffic. Keep physical tests excluded, live clearing disabled and coding read-only. Preserve the one-use confirmation, VIN check and prohibition on retrying an uncertain clear. Consult Invensys NG MCP for any changed UI components. Do not add component READMEs.

## P1 findings

### 1. Separate full scans from clear verification reads

**Reproduced.** In the Faults scenario run diagnostics.readAll, preview a clear for synthetic address 160, then confirm it. History now contains four complete scans with ECU counts of 3, 1, 1 and 1 and fault totals of 3, 2, 2 and 0 in chronological order. History compares these totals even though the other ECU still has a fault. Cancelling a preview alone can introduce a false drop.

**Fix** in src/Invensys.Bmw.Application/DiagnosticOperations.cs lines 51–64, 77, 100 and 148, and src/Invensys.Bmw.Desktop/src/app/features/history.ts lines 58–70. Persist scan purpose and requested scope separately from success within that scope. Distinguish full inventory reads, previews, pre-dispatch checks and post-clear reads in history and exports. Calculate changes only across comparable complete scans for the same vehicle, mode and target set. Mark ambiguous legacy scope as unknown.

**Acceptance** requires a cancelled preview to leave the full-scan trend unchanged. After clearing only the simulated FEM, the next full scan must show one remaining fault and a change of −2. A successful scoped read must still satisfy the clear precondition.

### 2. Preserve the exact snapshot used for confirmation

**Reproduced.** The preview's beforeScanId differed from the audit's beforeScanId. After confirming, history.delete returned true for the preview snapshot. The second pre-dispatch scan survives, but the evidence underlying the approval is lost.

**Fix** in DiagnosticOperations.cs lines 77–83 and 100–107, and src/Invensys.Bmw.Infrastructure/LocalStore.cs lines 96–107. Persist separate preview, recheck and post-clear references. Use transactional integrity or foreign keys to protect audit evidence across processes. Replace JSON substring matching. Reject confirmation if its preview was deleted before dispatch. Preserve the recheck and durably record dispatch intent before sending.

**Acceptance** requires a test deleting the preview between preview and confirmation with zero clear requests sent. After success, rejection or interrupted dispatch, reopen the database and verify every referenced snapshot is retrievable and protected. Unrelated history must remain deletable.

### 3. Treat a failed final verification as incomplete

**Source review.** DiagnosticOperations.cs lines 146–165 skips unavailable rows in the final scan and retains the immediate Cleared result. Completed can be true after the return check timed out. A newly observed code also disappears from the audit if it was absent before the clear.

**Fix** by recording immediate and final evidence separately. Mark failed or skipped required verification as incomplete with an explicit reason. Reconcile the complete final code set, including new and returning codes. Have features/faults.ts lines 153–161 show the persisted audit result independently of any later dashboard rescan.

**Acceptance** requires scripted loopback cases for clean immediate readback followed by timeout, a different new code, and a returning code. Verify the persisted outcome through history.get after restart. Never send a second clear.

### 4. Require an explicit coding offset

**Reproduced.** With an otherwise valid synthetic definition containing a one-byte hex parameter, omit offset. catalogue.validate returns an empty error array and catalogue.import stores offset 0. A missing location silently becomes a plausible setting at the start of the block.

**Fix** in src/Invensys.Bmw.Contracts/Contracts.cs, src/Invensys.Bmw.Host/Operations.cs lines 143–155, tools/ReferenceDataImporter/Program.cs and src/Invensys.Bmw.Coding/CodingDecoder.cs lines 21–46. Share strict parsing across CLI and RPC. Require explicit presence of mandatory definition and parameter fields before defaults are applied. Reject duplicate or ambiguous fields. Preserve documented optional defaults.

**Acceptance** requires missing, null, negative, duplicate and out-of-range offsets to fail validation and import without a database write. Explicit zero and a valid nonzero offset must decode the intended synthetic bytes through both entry points.

### 5. Do not report unknown parameters as removed

**Reproduced.** Read simulated FEM coding under Faults, restart the simulator with Faults and VersionMismatch, then read and compare. The raw bytes were identical. The comparison returned all three parameters with null after-values because the second definition was unavailable.

**Fix** in CodingDecoder.cs lines 110–130, Host/Operations.cs lines 125–132 and features/coding.ts. Return a separate parameter-comparison availability state and reason. Always preserve the raw comparison and version warning. Only infer additions and removals when both definitions support that comparison. Preserve unsupported individual values as unknown.

**Acceptance** requires identical bytes with one missing definition to produce zero byte changes and unavailable parameter comparison. Test the reverse direction, malformed snapshots, valid added and removed parameters, and a changed raw byte with no matching definition.

### 6. Preserve communication failures during ECU identification

**Source review.** src/Invensys.Bmw.Diagnostics/VehicleDiagnostics.cs lines 169–201 converts every diagnostic exception during optional identification to null. A timeout closes the transport, yet the remaining reads continue and the ECU is returned as Available.

**Fix** by distinguishing an explicitly unsupported optional identifier from a timeout, connection loss, rejection or malformed reply. Stop using a failed transport, retain verified fields, expose the communication failure and refresh connection state. Keep cancellation observable.

**Acceptance** requires a synthetic transport that returns a valid VIN and then times out. The result must expose the timeout and issue no further reads on that connection. An unsupported optional field must still allow subsequent supported fields.

## P2 findings

### 7. Make JSON RPC output safe during cancellation

**Source review.** src/Invensys.Bmw.Host/RpcServer.cs lines 13–29 writes JSON and its LF delimiter separately using the caller's cancellation token. Cancellation after the payload can concatenate the next response with the partial frame. Desktop/electron/processes.cjs lines 76–96 kills the host on malformed JSON.

**Fix** by preparing a bounded complete frame before acquiring the writer lock. Allow cancellation while waiting. Once writing begins, finish the frame under a transport lifetime independent of request cancellation. Terminate a broken stream cleanly.

**Acceptance** requires a deterministic stream test that cancels after the payload starts, then sends another request. Every emitted line must parse independently and the second request must resolve.

### 8. Validate the requested fault record

**Source review.** src/Invensys.Bmw.Protocol.Uds/UdsClient.cs lines 91–100 checks the subfunction and DTC but accepts a six-byte header or a response for another record. VehicleDiagnostics.cs lines 235–252 reports this as available.

**Fix** by validating record presence and identity for each supported synthetic detail format. Represent an absent record explicitly. Reject mismatched or truncated records. Keep unverified live layouts disabled.

**Acceptance** requires tests for both snapshot and extended reads with matching, absent, wrong-number, truncated and wrong-DTC replies. Only matching records with valid payloads may display as available.

### 9. Bound catalogue responses and make older history reachable

**Reproduced for catalogue.list.** Four accepted synthetic definitions, each with 200 parameters and 1,400-character descriptions, caused catalogue.list to return −32002. Separately, LocalStore.cs lines 88–94 silently limits history to 500 mixed entries. The coding page filters that subset after retrieval, hiding older coding snapshots.

**Fix** in LocalStore.cs lines 88–115, Host/Operations.cs lines 42–50 and the desktop consumers. Introduce bounded summary pages with stable cursors, filtering by kind before pagination and separate retrieval by definition key. Keep the 1 MiB frame cap. Update the IPC allowlist, typed contracts and UI together.

**Acceptance** requires listing all four large definitions and browsing 501 or more mixed records with equal timestamps, without missing or duplicating entries. An older coding snapshot must remain accessible after 500 newer scans.

### 10. Invalidate stale desktop results

**Source review.** Desktop/src/app/core/workspace.ts lines 27–54 and 107–111 retain lastScan after host failure, restart or unexpected simulator exit. The dashboard can show counts without a vehicle or source label. In features/coding.ts lines 157–179, selecting another ECU and receiving an unsupported read leaves the previous snapshot and exports active.

**Fix** by centralizing connection-state transitions and invalidating session-bound results on disconnect, failure or replacement. Ignore stale asynchronous completions. Clear the active coding result when the target changes or the read fails. Keep intentionally opened historical snapshots separately labelled with identity, mode and time.

**Acceptance** requires Playwright coverage for host termination after a scan, simulator exit, reconnecting with the same synthetic VIN under a different scenario, and switching from simulated FEM to an unsupported ECU. Stale data must never appear as current or be exported for the newly selected ECU.

## Verification and handoff

Run the following from the repository root after restoring dependencies.

    dotnet test Invensys.Bmw.slnx --filter "TestCategory!=PhysicalVehicle"
    npm --prefix src/Invensys.Bmw.Desktop run build
    npm --prefix src/Invensys.Bmw.Desktop test

Repeat Playwright on a freshly packaged Windows build. Report each finding by number, changed files, regression test, observed result and remaining limitation. Record simulator evidence separately from physical validation. Leave the hardware opt-in unset.
