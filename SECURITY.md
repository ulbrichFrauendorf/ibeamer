# Desktop security

Electron main owns the host process and privileged export dialogs. Renderer requests use a predefined operation list, validated parameters and sender validation. Keep context isolation and sandboxing on, node integration off, with a local content security policy. [Electron security](https://www.electronjs.org/docs/latest/tutorial/security).

The renderer loads from the bundled `invensys-bmw://desktop/` origin. Electron serves assets only from the renderer distribution and denies browser permissions, window creation and external document navigation. Disk exports use an application-owned save dialog. [Electron protocol API](https://www.electronjs.org/docs/latest/api/protocol).

IPC transports UTF-8 JSON-RPC 2.0 with one JSON value per LF-terminated line and a 1 MiB frame limit. stdout is reserved for frames. Handshake protocol version is 2. Host input EOF terminates the process. The renderer has no generic UDS, shell or filesystem operation.

Requests use unique string IDs and object parameters. `$/cancelRequest` takes an `id`. Notifications include `connection.changed`, `diagnostics.progress` and `diagnostics.completed`. The host serializes application operations and separately processes incoming cancellation. Electron signals backend failure, lets the user restart the host, and closes child stdin on shutdown.

Once the host starts writing a frame, it completes the frame independently of request cancellation. History and catalogue listing return `items` and a `next` cursor. Pass the returned cursor unchanged as `after` to retrieve the next page. History also accepts a `kind` filter, and `catalogue.get` retrieves an individual definition by CAFD, version, variant and mode.
