"""Fixed, file-only W02b gate. No executable expressions are read from a case."""
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path

OWNER = Path(__file__).with_name("DeriveMorningBullInputOracle.py")
SPEC = importlib.util.spec_from_file_location("input_oracle_owner", OWNER)
ORACLE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(ORACLE)

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--package", required=True, type=Path)
parser.add_argument("--reference-root", required=True, type=Path)
parser.add_argument("--output", required=True, type=Path)
args = parser.parse_args()
ORACLE.require(not args.output.exists(), "New immutable gate output required")
result = ORACLE.admit_package_assertions(args.package, args.reference_root)
result["VerifierArtifacts"] = [{"Name": file.name, "Sha256": hashlib.sha256(file.read_bytes()).hexdigest()}
                               for file in [Path(__file__), OWNER]]
args.output.parent.mkdir(parents=True, exist_ok=True)
args.output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
print(json.dumps({"Complete": result["Complete"], "ExactCaseSha256": result["ExactCaseSha256"],
                  "RequiredAssertionsVerified": result["RequiredAssertionsVerified"],
                  "EconomicInputProjectionSha256": result["EconomicInputProjectionSha256"]}))
