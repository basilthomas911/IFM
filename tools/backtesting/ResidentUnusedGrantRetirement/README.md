# Isolated unused-grant retirement

Authored for Root review. Only guard-record tests have run: zero DB connections, ledger opens or financial operations. No fake scope was provisioned or retired by this helper's author.

The sole financial mutation is existing EsDailyStandingGrantRetirement.RetireAsync. Normal code owns broker epoch fencing, cash/flat validation and transactional grant/capacity release. No Host/actor/source/timer/order/cancel/accounting graph is started. No direct SQL update, reset, replay or Principal fallback exists. OriginalSourceJoined is explicitly false; the original failed Run remains failed.

Build on C: against the frozen qualified package. Qualification binds final helper SHA256, retirement module SHA256, full sorted copied-DLL roster identity and economic profile. Changed dependencies require new qualification.

Guards pin the invocation, original financial setup, entire unchanged ledger, exact committed grant, terminal failed source display, original Host launch and physical-exclusion receipt. Reparse paths reject. Live OS must exclude the exact PID/start-ticks; executable/path/hash must match original receipt. Recheck before the exclusive existing ledger owner lock and before retirement; re-pin after locking.

Exact local private DB/current role/comment marker, Run/generation/source epoch, account, portfolio/fund/book, grant/owner generation, source lane, contract and financial revision are required. DB is ifm_ram_<RunIdN>; marker ends |<RunIdN>. Book and broker account are USD/Emulator. Load actual financial-setup economics; require existing intraday variation model and exact ledger margin/slippage/latency/capital profile. Missing checkpoint fails; initialization is forbidden.

Require empty complete broker coverage, no ledger quotes/positions/orders/operations/receipts/trading journal, zero durable accepted orders/closes/accounting intents/emulator orders/executions/position routes and actual proposals. Bounded normal ToDomainEvent decoding distinguishes empty Armed/Recovery/Exposure history from Proposal/Hold/Intent. Only exact target encumbrance is exempted from pending-hold rejection. Existing normal capacity comparison and matching actual book/broker cash are mandatory.

--guard-tests uses synthetic records and read-only OS inspection only; never qualifies financial retirement.
--preflight invocation.json SHA256 performs the above reads/exclusion/lock guards without retirement.
--qualify invocation.json SHA256 is restricted to Root's separately provisioned fresh fake Run c85e932a-f3d5-4510-ae9e-37191f998af0. Truthful failed resident source evidence may include completed No Trade workflows. Successful actual normal retirement creates qualification-proof.json.
--retire-unused invocation.json SHA256 requires that pinned separate successful qualification, identical final code/dependency/economic identities, and Root authorization.

Invocation in Program.cs is the typed schema. A complete invocation cannot exist before the actual issued grant, ledger, source failure and physical exclusion are captured; unknown IDs/times/economics must not be guessed. PhysicalExclusion contract is UnusedGrant.PhysicalExclusion.v1, exact RunId/Generation/SourceEpoch, PhysicalExclusionComplete=true and OriginalHost {ProcessId,StartedUtcTicks,ExecutablePath,ExecutableSha256}. OriginalHostLaunch pins the real {ProcessId,StartedUtc,Executable,ExecutableSha256} receipt. All declarations are corroborated by OS and normal ledger owner lock.

After normal retirement, require active grant absent, advanced released broker owner epoch, unchanged cash, matching committed financial revision and all capacity usage zero. Evidence uses create-new writes. Failure retains evidence/resources; no lost-reply, partial-retirement, source reconstruction or full crash recovery is implemented.
