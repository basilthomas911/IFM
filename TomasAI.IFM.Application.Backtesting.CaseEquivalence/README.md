# BusinessEquivalence.v1

This harness component compares two complete evidence documents against an independently pinned comparison profile and the actual pinned W02 `Assertions.v1` document. It does not execute assertions against a golden expected trade, run IFM, or qualify a financial lifecycle.

`new BusinessEquivalence(profileBytes, trustedProfileSha256, assertionsBytes).Compare(leftBytes, rightBytes)` returns normalized evidence, definition/reference ID mappings, excluded original values, and field differences. Inputs remain unchanged. Evidence documents are objects whose keys are the exact W02 `evidenceRoles`; every actual assertion field must be present and non-null. Additional evidence fields remain compared.

The profile contract is [BusinessEquivalence.v1.schema.json](BusinessEquivalence.v1.schema.json). JSON property names are camel case. Unknown members, duplicate JSON properties, wrong pins, overlapping policies and unknown evidence roles fail validation. Documents are bounded to 4 MiB, depth 32 and 100,000 JSON tokens. Paths use JSON Pointer; `*` matches an ordered array element only.

Identity definitions declare their kind, semantic causal role and exact scalar causal-key paths. Wildcards in each causal-key path bind to the same array indexes as the definition. Generated identifiers must define a bijection: duplicate raw definitions, ambiguous causal identities, dangling/wrong-kind references and reused generated identifiers across runs fail. The same canonical role must exist in both runs. Reference links, array order and multiplicity remain compared. Identity policies may target only the closed ID field vocabulary in `IdentityPath`; arbitrary prices or states cannot be relabelled as identifiers. Causal keys cannot themselves be normalized, excluded or toleranced.

Exclusions apply only to the explicitly named scalar environmental fields in `ExcludedNames`. Whole objects, collections, money, business timestamps and source positions cannot be excluded. Excluded values remain in the audit and raw evidence.

All other fields compare exactly. W02 typed decimal money, quantities and prices compare by exact numeric value without rounding; integer quantities must be integral. Numeric JSON comparison uses bounded rational arithmetic, avoiding conversion to binary floating point. String formatting is preserved in normalized artifacts even when two typed decimal spellings have the same exact value. Consequently equivalent normalized artifacts need not have identical byte hashes.

Only a W02 `AbsoluteTolerance` assertion on a nonfinancial Decimal Fraction/Percentage metric may bind a floating comparison. The comparison profile explicitly supplies absolute and relative tolerance and pins the metric producer version by an exact evidence field. The inclusive condition is `abs(left-right) <= max(absTolerance, relativeTolerance * max(abs(left),abs(right)))`, evaluated with bounded rational arithmetic. Relative tolerance is at most one; nonfinite/negative tolerances fail. Missing tolerance means exact comparison. W02 `TickTolerance` grants no execution-price slack. A profile cannot make money, quantity, prices, rules, discrete states or financial exposure toleranced.

The CLI takes eight positional arguments:

```text
CaseEquivalence.Cli <profile.json> <trusted-profile-sha256> <assertions.json> <left.json> <left-sha256> <right.json> <right-sha256> <new-output-directory>
```

It retains exact raw profile/assertion/evidence bytes, normalized evidence, ID mappings, excluded values, field differences, and a receipt pinning the artifacts and loaded comparator/contracts assemblies. Exit codes are 0 for equivalent, 2 for different and 3 for a rejected comparison contract. Rejected bounded inputs retain raw files and a rejection report. An existing output directory is never reused.

Portable descriptor registration and actual normal producer evidence adapters are separate integration work. Fixture tests and CLI examples prove this comparison component; they do not prove repeated application runs, prepared-history reuse, development readiness or AT-10 lifecycle acceptance.
