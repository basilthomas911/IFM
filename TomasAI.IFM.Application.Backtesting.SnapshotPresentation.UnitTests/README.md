# Normal snapshot presentation v2 components

The authoritative DTO and normal MessagePack query live in `Application.Contracts.Trade/.../Snapshots/Presentation`. `EsDailySnapshotQueryActor` serves the explicit readonly query using the normal Core registration and the existing EventSource readonly transaction owner. No evaluator, broker command or legacy accepted-workflow adapter is called.

Session refresh reads a limited parent CTE plus five scalar operator headers. It never loads snapshot/result canonical bodies or check payloads. Original signal nanoseconds and trigger display fields are projected once, with a stored numeric sorting projection and index. Newest original signal time sorts first; absent time sorts last and is not replaced by another timestamp. A scoped opaque evaluation cursor resolves its stored anchor only when paging. Existing SP08 query contracts are unchanged. Limits are 20 parents / 105 joined rows, 256 KiB summary and 768 KiB lazy detail/source; each response fails explicitly rather than cropping evidence.

Exact evaluation detail validates the actual source snapshot, canonical operator records, all prior references and finalization references. Full source JSON is a separate readonly operation. Time travels as exact strings; source numerics retain their original encoding. Financial receipt count/bodies, recording coverage and RiskApproved are separate dimensions. Missing financial observations never become Submitted.

The normal Rust eGui service uses compiled C#-exported query/envelope schema metadata and genuine C#-serialized retained-row fixtures. ES/Daily uses its own opaque evaluation state, bounded history and five-stage renderer; unavailable snapshot queries do not substitute legacy ES/Daily workflow rows. Other roots/horizons retain their existing path. Details are fetched only while opened; the readonly source inspector uses an explicit action and retains exact received JSON. Independent ITI chart points, Market Outlook cells/captions, ES/VX chart sources and the accumulated status console are unchanged.

Qualification here uses controlled readonly row delivery from the genuinely retained opening observation. It includes actual production serializer/query/DI/reader components and headless normal egui rendering. It does **not** execute PostgreSQL SQL, open NATS, launch a native UI window, start Development, evaluate a strategy or submit a financial command.

Remaining integrated gates:

1. Apply/verify additive projection DDL and run actual summary, scoped cursor, canonical detail and source queries on owned PostgreSQL; qualify the generated/indexed original-time projection and finite read timeout.
2. Qualify the normal query actor through owned NATS with the new schema/reader package and source-owned namespace/scope capability response.
3. Bind actual audit projection updates to normal presentation refresh acceptance. Existing normal refresh is 30 seconds; no unsupported realtime audit notification is fabricated by this component. The independent ITI/chart subscription continues normally.
4. Observe the real native UI with four targets, five explanations, readonly source inspection, partial/missing rows and independent financial receipts. Actual ES/VX/Outlook data must come from their own declared sources.
5. Run the existing NATS-dependent accumulated console regression under an owned endpoint (currently explicitly skipped); validate actual financial receipt presentation after the separate financial lifecycle gates.

The new candidate Domain query actor changes the compiled Domain assembly identity despite unchanged economics. A subsequently consumed package needs its own code-owner provenance qualification; sealed v11/v12 artifacts are untouched.
