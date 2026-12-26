# AFTER-operator oracle regression checks

This small executable reads preserved actual IM07 gzip records. It does not rerun the campaign, workflow, market source, financial code or infrastructure. Supply the preserved evidence directory and a new output JSON path.

The checks accept the normal observer-fenced Trade Selection proof in actual AFTER-Regime and AFTER-Market evidence: immutable upstream hashes, unknown target, no group winner/consumption, blocked composition/risk and no handoff. They reject resealed selection winners, removed unknowns, changed predecessor hashes/group proof, missing observer evidence, downstream composition/approval and an unsuccessful original AFTER-stage. Original execution outcomes remain Error; test verdict and application outcome remain distinct.

The initial focused run passed 20 checks. Evidence: `D:/IFM/Backtesting/InMemoryCSharp/20261224T204920Z/im07-after-operator-oracle-checks-v1/result-v2.json`. The historical AFTER-Risk record remains invalid because its original stage reported unavailable calculation input. The separately corrected synthetic-model validity must produce a real RiskApproved result before a new full campaign can qualify that AFTER-Risk case.
