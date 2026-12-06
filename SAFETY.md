# Fault-memory safety

Fault clearing is an ECU-group operation. Clearing does not repair a fault. Freeze-frame data and emissions readiness information can be lost. The service must verify identity and safety conditions, persist the original read, require explicit confirmation for the exact scope, and persist an audit before sending a request. A transport interruption after dispatch leaves the outcome indeterminate. Reconnect for a fresh read instead of repeating the clear.

The audit retains the exact scan approved by the user, the pre-dispatch recheck and any final verification scan. SQLite protects those references from deletion. The audit records immediate readback separately from final verification. A failed or interrupted final read leaves the verified outcome incomplete. The final result includes remaining, returning and newly observed codes.

Live clearing is unavailable until stationary state, ignition, communication, voltage where available, and ECU clear support can be validated. The simulator can exercise confirmed clearing using synthetic conditions.
