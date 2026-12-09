"""Turn the reflected contract into a complete, fail-closed replay disposition register.

This is an implementation inventory, never behavioral qualification. New API names
must receive an explicit reviewed disposition before this command will succeed.
"""
from __future__ import annotations
import argparse
import csv
import json
import hashlib
from pathlib import Path

GROUPS = {
    "HistoricalPreparation": ("PreparationOnly; local indexed archives; no acquisition during replay",
        "EstimateHistoricalAsync GetHistoricalAvailableEndAsync LoadHistoricalAsync"),
    "ReferenceAsOf": ("Required; definitions, listings and publications visible as of run time",
        "DiscoverOptionContractExpiriesAsync GetFuturesContractAsync GetFuturesContractsAsync GetFuturesOptionChainContractsAsync GetFuturesOptionChainContractsByRootAsync GetFuturesOptionChainContractsBySymbolAsync GetFuturesOptionContractAsync GetFuturesOptionContractsAsync GetTradeStrategySymbolsAsync PrepareSessionAsync RefreshInstrumentDefinitionsAsync RefreshOptionCalendarAsync TryGetMarketInstrumentId TryGetFuturesTermStructureContracts TryGetOnTheRunFuturesContract UpdateFuturesTermStructureContractsAsync UpdateOnTheRunFuturesContractAsync"),
    "CompletedSeedBars": ("Required; completed bars only; preserve original source ownership and receipt evidence",
        "ReadEmaSeedBarsAsync ReadFiveMinuteSeedBarsAsync ReadIndicatorSeedBarsAsync"),
    "QualifiedPriceMirror": ("Required; preserve source times, executable bid/ask versus last price and stale/missing states",
        "GetFuturesLastPriceReader GetFuturesOptionLastPriceReader GetFuturesOptionPriceAsync GetFuturesPriceAsync TryGetFuturesSessionStatistics TryGetLastOptionTickPrice TryGetLastTickPrice"),
    "OwnedSubscriptions": ("Required; run/generation-scoped owner leases, acknowledgements and release; never live sockets",
        "AcquireMonitoredOptionAsync AcquireOptionScopeAsync AcquireSelectedSubscriptionLeasesAsync GetSubscriptionLeasesAsync ReconcileCommittedSubscriptionsAsync ReleaseMonitoredOptionAsync ReleaseOptionScopeAsync ReleaseSubscriptionLeaseAsync RenewSubscriptionLeaseAsync StartStreamingFuturesOptionChainDataAsync StartStreamingFuturesOptionTickDataAsync StartStreamingFuturesTickDataAsync StopStreamingFuturesOptionTickDataAsync StopStreamingFuturesTickDataAsync CoreFuturesRoutesAreRuntimeOwned"),
    "ReplayLifecycleAndHealth": ("Required; explicit Replay recovery owner; EOF is not an outage; readiness independent of quote freshness",
        "CloseTradeFeedRecoveryAsync DatasetRecoveryOwnership DisableTradeFeedRecoveryAsync EnableTradeFeedRecoveryAsync GetBackendReadSnapshotAsync GetBackendStatusAsync GetFuturesMarketHealth GetRuntimeStatus IsDatabentoFeedUp IsTickDataStreamActive LoadTradeFeedRecoveryAsync ReadTradeFeedRecoveryAsync RecoverMarketDataAsync ResetMarketDataAsync StartAsync StopAsync"),
    "HistoricalPricingContext": ("Required when reachable; causal Treasury/calendar versions or explicitly selected disclosed approximation",
        "ReadEconomicCalendarAsync ReadTreasuryCurveAsync ReadTreasuryCurvesAsync WarmTreasuryPricingAsync"),
    "OptionCompositionAndRisk": ("Required when reachable; shared pricing path over causal historical snapshots; no live fallback",
        "CaptureCompositionAsync CaptureOptionRiskAsync EvaluateOptionChainAsync OptionChainCache PrepareCachedCompositionAsync PrepareCompositionAsync ReleaseCompositionAsync RepairOptionObservationsAsync"),
    "ExplicitUnsupportedV1": ("Unsupported with typed diagnostic; Development worker fault injection cannot start a live worker",
        "InjectDevelopmentOptionWorkerFaultAsync"),
}


def classify(contract: dict, root: Path | None = None, review: dict | None = None) -> list[dict]:
    root = root or Path(__file__).resolve().parents[2]
    if review is None:
        review = json.loads((root / "Documents/system/backtesting-inventories/2026-12-07/market-data-capability-review.json").read_text(encoding="utf-8"))
    reviewed = {(value["Kind"], value["Signature"]): value for value in review["Entries"]}
    if len(reviewed) != len(review["Entries"]):
        raise ValueError("Duplicate reviewed capability signature")
    members = contract["Members"] + contract["Properties"]
    actual = {(member["Kind"], member.get("Signature", member["Name"])) for member in members}
    if actual != reviewed.keys():
        raise ValueError(f"Exact-signature contract drift requires review: {actual ^ reviewed.keys()}")
    dispositions = {name: (group, behavior) for group, (behavior, names) in GROUPS.items() for name in names.split()}
    rows = []
    for member in members:
        signature = member.get("Signature", member["Name"])
        value = reviewed[(member["Kind"], signature)]
        source = root / value["SourceFile"]
        if hashlib.sha256(source.read_bytes()).hexdigest() != value["SourceSha256"]:
            raise ValueError("Capability source changed; re-review required: " + value["SourceFile"])
        group, behavior = dispositions[member["Name"]]
        rows.append({"Kind": member["Kind"], "Signature": signature, "Group": group,
            "RequiredBehavior": behavior, **{key: value[key] for key in ("ImplementationStatus", "Reachability", "SourceFile", "SourceSha256", "BehaviorQualification", "Evidence")},
            "ContractAssemblySha256": contract["AssemblySha256"]})
    return rows


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--contract", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    args = parser.parse_args()
    rows = classify(json.loads(args.contract.read_text(encoding="utf-8-sig")), args.root)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("w", encoding="utf-8", newline="") as output:
        writer = csv.DictWriter(output, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    print(json.dumps({"ClassifiedMembers": len(rows), "BehaviorQualifiedMembers": 0, "Output": str(args.output)}))


if __name__ == "__main__":
    main()
