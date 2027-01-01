# SP09 profile resource component checkpoint

The actual PostgreSQL-only owned resource fixture passed fourteen checks. It provisioned, authenticated, archived, decoded and retired two fresh private databases and their restricted principals. It verified foreign-database rejection, exact intent idempotency and independent absence after retirement. NATS was never started. PostgreSQL stopped with exit code zero; its exact owned process and selected port are absent. Existing IFM databases, Development and full lifecycle tests were not used.

Seventy-one focused resource unit checks pass, including immutable profile selection, exact no-NATS selection, malformed/changed selection rejection, nonfinancial proof mutations, legacy resource guards and rejection of a null explicit selector before resource access.

Evidence is sealed at `C:/Users/basil/.codex/worktrees/ifm-snapshot-sp02/ifm/.artifacts/sp09b/profile-resource-seal/qualification.json`, with twenty copied source files and exact hashes for five result/software/invocation/stop receipts. The final unit TRX records 71 passed, zero failed. The PowerShell invocation's unquoted logger suffix produced a post-test shell error; its actual generated successful TRX was retained without rerunning or changing results.

The private fixture qualifies NoBusinessAdmission retirement only: it did not create a strategy worker. Actual post-strategy worker retirement must separately produce authenticated WorkerJoined and the scoped no-credentials/no-adapter/zero-effects/no-financial-mutation proof with preserved strategy audit, read models, effect audit and finalization materials. Whole SP09, SP11a bootstrap and SP10 integration are not passed by these component results.

Progress remains **6/20 work packages, 30%**. DR1 and SB1 remain frozen. Implementation continues in the isolated candidate; no financial lifecycle or Development startup is authorized by this checkpoint.
