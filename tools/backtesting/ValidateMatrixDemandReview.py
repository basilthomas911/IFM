"""File-only W02c demand review gate; never grants runtime or coverage admission."""
import argparse
import hashlib
import json
from pathlib import Path


CASES = {
    "MorningBullProfit": ("MorningBull", "Profit", 1, "ES.Daily.MorningBull.GuardedEntry.v1", "PLAN.ES_DAILY.NATIVE_EXTENSION"),
    "MorningBullLoss": ("MorningBull", "Loss", 1, "ES.Daily.MorningBull.GuardedEntry.v1", "PLAN.ES_DAILY.TRAILING_STOP"),
    "MorningBearProfit": ("MorningBear", "Profit", -1, "ES.Daily.MorningBear.ATR10.Drawdown2000.v1", "PLAN.ES_DAILY.NATIVE_EXTENSION"),
    "MorningBearLoss": ("MorningBear", "Loss", -1, "ES.Daily.MorningBear.ATR10.Drawdown2000.v1", "PLAN.ES_DAILY.TRAILING_DRAWDOWN"),
    "AfternoonBullFadeProfit": ("AfternoonBullFade", "Profit", -1, "ES.Daily.AfternoonBull.ExtensionFade.v1", "PLAN.ES_DAILY.PRICE_TARGET"),
    "AfternoonBullFadeLoss": ("AfternoonBullFade", "Loss", -1, "ES.Daily.AfternoonBull.ExtensionFade.v1", "PLAN.ES_DAILY.TRAILING_STOP"),
    "AfternoonBearExtensionProfit": ("AfternoonBearExtension", "Profit", -1, "ES.Daily.AfternoonBear.ExtensionShort.v1", "PLAN.ES_DAILY.PRICE_TARGET"),
    "AfternoonBearExtensionLoss": ("AfternoonBearExtension", "Loss", -1, "ES.Daily.AfternoonBear.ExtensionShort.v1", "PLAN.ES_DAILY.TRAILING_STOP"),
}


def require(value, message):
    if not value:
        raise ValueError(message)


def validate(review, root):
    require(review["Version"] == 2 and review["Stage"] == "W02cMatrixDemandsReviewed", "W02c reviewed demand stage required")
    require(review["Workload"] == "DailyFutures.v1" and review["OptionsExcluded"] is True, "Explicit Daily futures scope required")
    require(review["SessionScope"] == "SingleSessionOnly" and review["MultiSessionPolicy"] == "RejectUnsupportedBeforeAdmission", "Unsupported multi-session admission must reject")
    require(review["CasesExecuted"] == 0 and review["FullCoverageValidated"] is False and review["TradingAuthorized"] is False
            and review["RuntimeBindingsAreOwnershipEvidence"] is False, "Review cannot imply runtime or matrix acceptance")
    schemas = {Path(row["Path"]).name.removesuffix(".schema.json") for row in review["ImplementedSchemas"]}
    require(len(schemas) == len(review["ImplementedSchemas"]) == 19, "All nineteen implemented schemas must be bound once")
    actual_schemas = {path.name.removesuffix(".schema.json") for path in (root / "tools/backtesting/schemas/v1").glob("*.schema.json")}
    require(schemas == actual_schemas, "Schema inventory drift requires demand review")
    demands = {row["Id"]: row for row in review["Union"]}
    require(len(demands) == len(review["Union"]) == 9 and set(demands) == {f"DM{i:02}" for i in range(1, 10)}, "Complete unique demand union required")
    used_schemas = set()
    for demand in demands.values():
        require(demand["PerCaseCoverageRequired"] is True and demand["SchemaIds"] and demand["AdapterIds"], "Each demand needs schemas, owners and a per-case gate")
        require(set(demand["SchemaIds"]) <= schemas, "Unknown demand schema")
        require(set(demand["AdapterIds"]) <= set(review["AdapterBindings"]), "Unknown demand adapter")
        used_schemas.update(demand["SchemaIds"])
    require(used_schemas == schemas, "Every implemented contract must have a demand binding")
    cases = {row["Id"]: row for row in review["Cases"]}
    require(len(cases) == len(review["Cases"]) == 8 and set(cases) == set(CASES), "Four strategies times profit/loss required")
    for name, row in cases.items():
        expected = CASES[name]
        require(tuple(row[key] for key in ["Strategy", "Outcome", "SignedOpeningContracts", "Policy", "ExpectedNormalExitReason"]) == expected, "Normal policy/direction/exit mapping differs: " + name)
        require(row["Horizon"] == "Daily" and set(row["RequiredDemands"]) == set(demands), "Each case requires the complete normal demand union")
        require(row["ExpectedNetPnlSign"] == (1 if row["Outcome"] == "Profit" else -1), "After-fee outcome sign differs")
        require(row["FullLifecycleAccepted"] is False and row["RuntimeStatus"] == "PendingNormalWorkerAdmissionAndLifecycle", "No candidate lifecycle has been executed")
        require(row["SchemaBindings"] and set(row["SchemaBindings"]) <= schemas, "Case schema binding required")
        require(row["OracleRequirements"] and row["SourceConfigurationRequirements"], "Original source, economics and financial requirements required")
        require(row["NormalPressureFallbackAllowed"] is True and row["QualifiedPressureRequiredByTest"] == row["Strategy"].startswith("Afternoon"), "Qualified afternoon test demand must remain distinct from ordinary fallback")
        financial = row["FinancialVariant"]
        require(financial["ConfiguredEmulatorMarginPerContractUsd"] == "25000" and financial["FundingMultiplier"] == "2"
                and financial["FundingPerContractUsd"] == "50000" and financial["QuantityContracts"] == 1, "Approved matrix funding roles differ")
        if name == "MorningBullProfit":
            require(row["CoverageValidated"] is True and row["CoverageStatus"] == "OfflineSourceAndOwnerValidated"
                    and row["ExactOracleStatus"] == "InputDerived_18AssertionsVerified", "Selected offline proof must be identified precisely")
        else:
            require(row["CoverageValidated"] is False and row["CoverageStatus"].startswith("Pending")
                    and row["ExactOracleStatus"].startswith("Pending") and row["CanonicalCaseId"] is None, "Unqualified case must remain Pending")
    pins = review["CanonicalRequirements"] + review["ImplementedSchemas"] + review["NormalRuleSources"] + review["Evidence"]
    for adapter in review["AdapterBindings"].values():
        require(adapter["OtherCases"].startswith("Pending") and adapter["Sources"], "Adapter implementation cannot grant blanket case support")
        pins += adapter["Sources"]
    for row in pins:
        path = Path(row["Path"])
        if not path.is_absolute():
            path = root / path
        require(path.is_file() and path.stat().st_size == row["Bytes"]
                and hashlib.sha256(path.read_bytes()).hexdigest() == row["Sha256"], "Evidence/source/schema identity drift: " + row["Path"])
    return {"Stage": "W02cMatrixDemandsReviewed", "CasesDemandReviewed": 8, "ImplementedSchemasBound": 19,
            "DemandGroups": 9, "PinnedArtifactsVerified": len(pins), "OfflineCaseCoverageCount": 1,
            "RemainingCaseCoveragePending": 7, "RuntimeLifecyclesExecuted": 0, "TradingAuthorized": False,
            "AllEightCoverageValidated": False, "RuntimeOwnershipVerified": False}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--review", type=Path, required=True)
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    require(not args.output.exists(), "New immutable evidence output required")
    raw = args.review.read_bytes()
    result = validate(json.loads(raw), args.root)
    result["ReviewSha256"] = hashlib.sha256(raw).hexdigest()
    result["VerifierSha256"] = hashlib.sha256(Path(__file__).read_bytes()).hexdigest()
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(result))
