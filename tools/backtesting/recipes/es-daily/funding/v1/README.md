# Candidate ES/Daily funding recipe v1

`minimum25000-required50000.candidate.json` represents the already specified user rule: **$25,000 minimum margin and $50,000 required capital per contract**. This fills a missing data representation. It does not change the rule, multiply an unknown live margin, alter published risk/margin rows, or supply financial authority.

The recipe is explicitly **Candidate**, with the controlling specification hash and user provenance. Its `ScenarioUtc` origin interval is authored candidate test data, not a claim of historical publication. Allocation capital and actual margin/funding remain separate evidence; financial-admission compatibility and reservation behavior require SP07/SP12 qualification. Existing recovery owners remain authoritative.

Packaging does not enable the recipe. The background preparation owner requires all three explicit configuration values:

- `AppSettings:EsDailySnapshot:FundingRecipe:Path`
- `AppSettings:EsDailySnapshot:FundingRecipe:FileSha256`
- `AppSettings:EsDailySnapshot:FundingRecipe:PublicationReference`

`explicit-binding.example.json` shows the exact artifact/reference binding. It is **not applied** to Development configuration or a database. Absence leaves `FundingPolicy` and `RequiredCapitalPerContract` unavailable; the owning Risk operator must report ConfigurationUnavailable when needed.

The importer checks immutable file identity, explicit schema/version, publication reference, candidate status, declared exact numeric types/units, the fixed v1 amounts and effectivity. Snapshots retain values in existing funding fields and the source receipt; known versioned canonical extension `ES.Daily.ResolvedFundingRecipe.v1` retains recipe identity, canonical/source-file hashes, status, clock domain, effectivity, provenance and lack of trading authority. Consumers must explicitly support this policy version. Unknown metadata does not grant permission.

The Core package copies the recipe, example and standalone JSON schema. It never publishes them to Reference/Development or installs financial authority. No runtime environment variable or application configuration was changed by creating these artifacts.
