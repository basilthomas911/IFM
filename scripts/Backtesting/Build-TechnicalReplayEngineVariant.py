"""Prepare an explicit runtime-only engine variant. No catalog or lifecycle writes."""
import argparse
import copy
import hashlib
import importlib.util
import json
from pathlib import Path

_spec = importlib.util.spec_from_file_location("technical_engine_parent", Path(__file__).with_name("Build-TechnicalReplayPrefix.py"))
base = importlib.util.module_from_spec(_spec); _spec.loader.exec_module(base)
KIND = "StandaloneArchiveWindowEngine.v1"
NAME = base.NAME + " - range-aware decoder"


def reference(path, content):
    return {"Path": str(Path(path).resolve()), "Bytes": len(content), "Sha256": base.sha(content)}


def engine(reference_value):
    path = Path(reference_value["Path"])
    base.require(path.is_absolute() and type(reference_value.get("Bytes")) is int
                 and 0 < reference_value["Bytes"] <= 64 * 1024 * 1024
                 and base.hash_value(reference_value.get("Sha256")), "Bounded pinned candidate executable required")
    base.require(path.stat().st_size == reference_value["Bytes"], "Candidate executable size changed")
    raw = path.read_bytes()
    base.require(base.sha(raw) == reference_value["Sha256"], "Candidate executable hash changed")


def verify_provenance(path):
    _, proof = base.read(path)
    variant = proof.get("RuntimeEngineVariant") or {}
    base.require(proof.get("Version") == 1 and proof.get("Scope") == base.SCOPE
                 and proof.get("SourceEvidenceKind") == "Historical"
                 and proof.get("StrategyAcceptanceQualified") is False
                 and proof.get("CatalogChoiceName") == NAME
                 and set(variant) == {"Version", "Kind", "ParentProvenance", "BaselineReplayExecutable", "CandidateReplayExecutable"}
                 and type(variant.get("Version")) is int and variant["Version"] == 1 and variant.get("Kind") == KIND,
                 "Explicit bounded runtime-only engine mode required")
    parent_ref = variant["ParentProvenance"]
    parent_raw, parent_value = base.read(parent_ref["Path"])
    base.require(base.hash_value(parent_ref.get("Sha256")) and len(parent_raw) == parent_ref.get("Bytes")
                 and base.sha(parent_raw) == parent_ref["Sha256"] and "RuntimeEngineVariant" not in parent_value,
                 "Exact original nonvariant parent provenance required")
    parent, original_dataset, preset = base.verify_provenance(parent_ref["Path"])
    for key in ("OriginalDataset", "StrategyPreset", "BusinessStartUtc", "BusinessExclusiveEndUtc", "OmittedFutureCalendarReferences"):
        base.require(proof.get(key) == parent[key], "Original provenance changed: " + key)
    baseline = original_dataset["ReplayExecutable"]; candidate = variant["CandidateReplayExecutable"]
    base.require(variant["BaselineReplayExecutable"] == baseline and candidate.get("Sha256") != baseline["Sha256"],
                 "Exact baseline and distinct candidate executable required")
    engine(candidate)
    derived_ref = proof["DerivedDataset"]; raw, derived = base.read(derived_ref["Path"])
    base.require(len(raw) == derived_ref.get("Bytes") and base.sha(raw) == derived_ref.get("Sha256"), "Variant dataset bytes changed")
    expected = copy.deepcopy(original_dataset); expected["ReplayExecutable"] = candidate
    base.require(derived == expected, "Only ReplayExecutable may differ from the verified technical parent")
    return proof, derived, preset


def build(parent_path, expected_parent_sha256, candidate_path, expected_candidate_sha256, output_directory):
    parent_raw, parent_value = base.read(parent_path)
    base.require(base.sha(parent_raw) == expected_parent_sha256 and base.hash_value(expected_parent_sha256)
                 and "RuntimeEngineVariant" not in parent_value, "Exact nonvariant parent hash required")
    parent, dataset, _ = base.verify_provenance(parent_path)
    candidate_path = Path(candidate_path)
    base.require(candidate_path.is_absolute() and 0 < candidate_path.stat().st_size <= 64 * 1024 * 1024,
                 "Bounded absolute candidate executable required")
    candidate_raw = candidate_path.read_bytes(); candidate = reference(candidate_path, candidate_raw)
    base.require(base.hash_value(expected_candidate_sha256) and candidate["Sha256"] == expected_candidate_sha256
                 and candidate["Sha256"] != dataset["ReplayExecutable"]["Sha256"], "Exact distinct candidate hash required")
    directory = Path(output_directory)
    base.require(directory.is_absolute() and not directory.exists(), "New absolute engine-variant review directory required")
    directory.mkdir(parents=True)
    derived = copy.deepcopy(dataset); derived["ReplayExecutable"] = candidate
    path = directory / "TECHNICAL-five-second-range-engine-source.json"
    raw = (json.dumps(derived, indent=2) + "\n").encode(); path.write_bytes(raw)
    proof = copy.deepcopy(parent)
    proof.update(DerivedDataset=reference(path, raw), CatalogChoiceName=NAME, RuntimeEngineVariant={
        "Version": 1, "Kind": KIND, "ParentProvenance": reference(parent_path, parent_raw),
        "BaselineReplayExecutable": dataset["ReplayExecutable"], "CandidateReplayExecutable": candidate})
    provenance = directory / "TECHNICAL-engine-variant-provenance.json"
    provenance.write_text(json.dumps(proof, indent=2) + "\n", encoding="utf-8")
    fragment = [{"Choice": {"Name": NAME, "SourceManifestSha256": base.sha(raw),
        "StrategyPresetSha256": parent["StrategyPreset"]["Sha256"], "FirstDate": derived["ValueDate"], "LastDate": derived["ValueDate"]},
        "SourceManifestPath": str(path), "StrategyPresetPath": parent["StrategyPreset"]["Path"]}]
    (directory / "REVIEW-ONLY-catalog-fragment.json").write_text(json.dumps(fragment, indent=2) + "\n", encoding="utf-8")
    verify_provenance(provenance)
    return proof


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for name in ("parent-provenance", "expected-parent-sha256", "candidate-executable", "expected-candidate-sha256", "output-directory"):
        p.add_argument("--" + name, required=True)
    a = p.parse_args()
    proof = build(a.parent_provenance, a.expected_parent_sha256, a.candidate_executable, a.expected_candidate_sha256, a.output_directory)
    print(json.dumps({"Scope": base.SCOPE, "Variant": proof["DerivedDataset"], "CatalogActivated": False}))


if __name__ == "__main__": main()
