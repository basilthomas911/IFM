"""Run the independent held-out evaluation audit without repeating the Fit/Tune audit.

Usage: python research/indicator_year_audit_validation.py manifest replay-root model-root evaluation-root new-output.json
The sibling verify_indicator_year.py --fit-audit must also pass before closure.
"""
import hashlib
import json
from pathlib import Path
import sys

import verify_indicator_year as audit


def main():
    if len(sys.argv) != 6:
        raise SystemExit(__doc__)
    manifest_path, replay_root, model_root, evaluation_root, output = map(Path, sys.argv[1:])
    allowed = Path(__file__).resolve().parents[1] / ".test-results"
    assert output.resolve().is_relative_to(allowed.resolve()) and not output.exists()
    manifest, roles = audit.audit_metadata(manifest_path)
    frozen_path = model_root.parent / "model-freeze.json"
    frozen = audit.read(frozen_path)
    assert frozen["Schema"] == "IndicatorYearModelsFrozen/v1" and frozen["ManifestSha256"] == audit.digest(manifest_path)
    assert not frozen["ValidationModelSelection"]
    artifacts = {}
    for variant in audit.VARIANTS:
        path = model_root / variant / "model.json"
        assert audit.digest(path) == frozen["Models"][variant]["Sha256"]
        artifact = audit.read(path)
        assert artifact["Schema"] == "IndicatorYearModel/v1" and artifact["ManifestHash"] == audit.digest(manifest_path)
        assert artifact["SelectionRole"] == "Tune only" and artifact["ValidationStatus"] == "Not opened by fitting/selection"
        audit.validate_model_shape(artifact["Model"], variant)
        artifacts[variant] = artifact
    lock = audit.read(evaluation_root / "evaluation-lock.json")
    assert lock["ManifestHash"] == audit.digest(manifest_path) and lock["SelectionAlreadyFrozen"]
    assert {m["Variant"]: m["Hash"] for m in lock["Models"]} == {v: frozen["Models"][v]["Sha256"] for v in audit.VARIANTS}
    core_hash = audit.digest(audit.__file__)
    days = audit.Days(manifest, replay_root)
    result = audit.audit_validation(days, artifacts, evaluation_root)
    body = {"Status": "Passed", "ResearchOnly": True, "Independent": True,
            "ManifestSha256": audit.digest(manifest_path), "ModelsFrozenSha256": audit.digest(frozen_path),
            "Roles": {r: len(d) for r, d in roles.items()}, "Validation": result,
            "FineOrderingFloatBoundaryRows": days.fine_boundary_rows,
            "VerifierSha256": core_hash, "PhaseWrapperSha256": audit.digest(__file__),
            "Scope": "Reserved archived validation; prior strategy exposure. Fit/Tune verification is a separate required report."}
    output.write_text(json.dumps(body, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({k: v for k, v in body.items() if k != "Validation"}))


if __name__ == "__main__":
    main()
