"""Freeze source metadata and calendar split without reading wave/trade outcomes.

timezone-map.json is generated using .NET TimeZoneInfo America/New_York, not a
fixed UTC offset; native replay independently validates these source bounds.
"""
from pathlib import Path
import hashlib
import json

OUT = Path(__file__).resolve().parent
ARCHIVE = Path("E:/IFM/.artifacts/daily-iti-long-entry-full-year-2025-2026")
SOURCE = ARCHIVE / "inputs"
SHORT = {"2025-11-27", "2025-11-28", "2025-12-24", "2026-01-19", "2026-02-16",
         "2026-04-03", "2026-05-25", "2026-06-19", "2026-07-03", "2026-09-07"}
IDS = {"ES20251219": 294973, "ES20260320": 42140878, "ES20260618": 42140864,
       "ES20260918": 42140870, "ES20261218": 10252}


def read(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def sha(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def write(name, value):
    (OUT / name).write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")


def edge(path):
    with path.open("rb") as f:
        header = f.readline().decode().strip()
        first = f.readline().decode().strip()
        f.seek(max(0, path.stat().st_size - 4096))
        last = f.read().decode().strip().splitlines()[-1]
    return header, int(first.split(",")[0]), int(last.split(",")[0])


def main():
    planned = {s["date"]: s["contract"] for s in read(ARCHIVE / "plan.json")["sessions"]}
    times = read(OUT / "timezone-map.json")
    october_root = ARCHIVE.parent / "daily-iti-long-entry-confirmation-oct-nov2026"
    october_clocks = {s["date"]: s for s in read(october_root / "input-proof.json")["sessions"]}
    sessions, inventory, excluded, violations = [], [], [], []
    source_facades, compatibility = {}, []
    normalized = OUT / "normalized-proofs"
    normalized.mkdir(exist_ok=True)
    for day in sorted(planned):
        folder = SOURCE / day
        proof_path = folder / "historical-source-proof.json"
        p = read(proof_path)
        legacy_october = day.startswith("2026-10") and "contract" not in p
        contract = p.get("contract", planned[day])
        instrument = p.get("instrument", IDS[contract])
        original_clocks = p.get("original_timestamps_preserved", False)
        if legacy_october:
            clock_proof = october_clocks[day]
            original_clocks = clock_proof["original_ticks_and_clocks_match"] and clock_proof["rows"] == p["rows"]
            assert original_clocks
            fixed = dict(p, contract=contract, instrument=instrument, original_timestamps_preserved=True)
            normalized_path = normalized / (day + ".json")
            normalized_path.write_text(json.dumps(fixed, indent=2) + "\n", encoding="utf-8")
            source_facades[day] = str(OUT.parents[2] / ".test-results/hmm-indicator-year-v1/source-facade" / day)
            compatibility.append({"Date": day, "OriginalProof": str(proof_path), "OriginalProofSha256": sha(proof_path),
                                  "NormalizedProof": str(normalized_path), "NormalizedProofSha256": sha(normalized_path),
                                  "AddedFields": ["contract", "instrument", "original_timestamps_preserved"],
                                  "ClockEvidence": str(october_root / "input-proof.json"),
                                  "ClockEvidenceSha256": sha(october_root / "input-proof.json"),
                                  "ClockEvidenceRecord": clock_proof,
                                  "IdentityEvidence": "Frozen archive plan plus instrument mapping; every input CSV row is validated by native replay",
                                  "SourceFacade": source_facades[day], "TickOrWarmupDataModified": False})
        tick, warm = folder / "trades-all.csv", folder / "warmup-bars.csv"
        header, first, last = edge(tick)
        time = times[day]
        cutoff = time["ShortCutoff"] if day in SHORT else time["RegularCutoff"]
        issues = []
        if header != "event_ns,receive_ns,sequence,price,size,instrument,publisher,flags,action":
            issues.append("TickHeader")
        if contract != planned[day] or instrument != IDS[contract]:
            issues.append("ContractIdentity")
        if not original_clocks or p["rows"] != p["preserved_rows"]:
            issues.append("OriginalClockOrCount")
        if p.get("warmup_bars", 0) < 200:
            issues.append("WarmupFewerThan200")
        if first < time["Start"] or last >= time["End"] or first > last:
            issues.append("SourceTimestampBounds")
        if not all(len(p[k]) == 64 for k in ("canonical_sha256", "warmup_sha256")):
            issues.append("SourceHashShape")
        role = "Fit" if day <= "2026-06-30" else "Tune" if day <= "2026-08-31" else "Validation"
        inventory.append({"Date": day, "Role": role, "Contract": contract, "Instrument": instrument,
                          "ProofSha256": sha(proof_path), "Rows": p["rows"], "WarmupBars": p.get("warmup_bars"),
                          "OriginalProofSchema": "LegacyOctoberMissingIdentityClockFields" if legacy_october else "ExplicitIdentityClockProof",
                          "OriginalClockEvidence": "confirmation archive input-proof.json per-date equality assertion" if legacy_october else "original_timestamps_preserved in original proof",
                          "TickBytes": tick.stat().st_size, "WarmupBytes": warm.stat().st_size,
                          "FirstEventNs": first, "LastEventNs": last,
                          "ShortenedResearchCutoff": day in SHORT, "MetadataIssues": issues,
                          "ActualFullSourceHashesVerified": "Pending replay; declared hashes frozen from original export proof",
                          "PriorExposure": "Prior strategy archive; reserved validation for this comparison, not certified pristine fresh"})
        if day == "2026-04-03":
            assert last < time["Open"]
            excluded.append({"Date": day, "Role": role,
                             "Reason": "CalendarExcluded: Good Friday equity-index source ends before09:30; no eligible forecast window. Not selected by outcome.",
                             "LastEventNs": last, "OpenNs": time["Open"],
                             "Evidence": "Official CME2026 GoodFriday calendar plus frozen source timestamp coverage"})
            continue
        if issues:
            violations.append({"Date": day, "Issues": issues})
        sessions.append({"Date": day, "Role": role, "Contract": contract, "Instrument": instrument,
                         "StartNs": time["Start"], "OpenNs": time["Open"], "CutoffNs": cutoff, "EndNs": time["End"],
                         "TickSha256": p["canonical_sha256"], "WarmupSha256": p["warmup_sha256"],
                         "CalendarEvidence": "America/New_York DST-aware Globex18:00 prior date–17:00 value date; research09:30 opening; "
                         + ("pinned prior-research shortened12:45 cutoff" if day in SHORT else "regular15:55 cutoff")
                         + "; source/bar coverage must qualify; no fabricated intervals"})
    assert len(inventory) == 258 and len(sessions) == 257
    assert not violations, violations
    counts = {role: sum(s["Role"] == role for s in sessions) for role in ("Fit", "Tune", "Validation")}
    evidence = [{"Path": str(ARCHIVE / "plan.json"), "Sha256": sha(ARCHIVE / "plan.json"),
                 "Role": "Prior date/contract inventory and research cutoff policy; outcome fields not read"},
                {"Path": str(ARCHIVE / "replay/Program.cs"), "Sha256": sha(ARCHIVE / "replay/Program.cs"),
                 "Role": "Pinned shortened-date set and12:45/15:55 research cutoffs"},
                {"Path": str(OUT / "timezone-map.json"), "Sha256": sha(OUT / "timezone-map.json"),
                 "Role": ".NET TimeZoneInfo America/New_York conversion including DST"},
                {"Url": "https://www.cmegroup.com/trading-hours.html", "Role": "Official CME2026 holiday calendar"}]
    for source in [ARCHIVE / "prepare.py", october_root / "prepare.py", october_root / "input-proof.json",
                   ARCHIVE.parent / "daily-iti-oct2026-atr-floor-test/prepare.py"]:
        evidence.append({"Path": str(source), "Sha256": sha(source),
                         "Role": "Original October tick/clock equality and unchanged hardlink provenance; identity resolved from frozen archive plan"})
    manifest = {"Schema": "IndicatorYear/v1", "ResearchOnly": True, "InputRoot": str(SOURCE),
                "FitEnd": "2026-06-30", "TuneEnd": "2026-08-31", "ValidationStart": "2026-09-01", "ValidationEnd": "2026-10-30",
                "SelectionPolicy": "Train parameters/transforms on Fit only; select lambda on Tune only; freeze models before Validation. Never refit on Tune or Validation.",
                "ExposurePolicy": "Reserved validation for this comparison with prior strategy exposure; not claimed pristine fresh.",
                "AdmissionPolicy": "All archived sessions admitted before labels except explicit GoodFriday no-forecast window. Structural source/replay failures must be logged and reviewed without outcome-driven exclusions or date shifts.",
                "Availability": "SimulatedClosePlusOneSecond",
                "ShortenedCutoffPolicy": "Preserve prior research12:45ET cutoff on pinned dates; this is not a claim of exact exchange close.",
                "Sessions": sessions, "Exclusions": excluded, "Evidence": evidence, "Counts": counts,
                "SourceFacades": source_facades,
                "FrozenBeforeOutcomeReplay": True,
                "QualificationNote": "Existing indicator helper resets EMA on unrecognized holiday gaps; readiness losses must be reported, not bypassed."}
    write("manifest.json", manifest)
    write("inventory.json", {"Schema": "IndicatorYearInventory/v1", "Available": 258, "Admitted": 257,
                            "RoleCounts": counts, "TotalDeclaredRows": sum(x["Rows"] for x in inventory),
                            "MetadataViolations": violations, "Inventory": inventory, "Exclusions": excluded})
    write("compatibility.json", {"Schema": "IndicatorYearProofCompatibility/v1", "OnlyMetadataAugmented": True,
                                 "OriginalArchiveFilesUntouched": True, "Entries": compatibility})
    write("freeze.json", {"ManifestSha256": sha(OUT / "manifest.json"), "InventorySha256": sha(OUT / "inventory.json"),
                         "CompatibilitySha256": sha(OUT / "compatibility.json"),
                         "NoOutcomeFieldsInspected": True, "DataStatus": "Reserved archived validation with prior strategy exposure", "Counts": counts})
    print(json.dumps({"Manifest": str(OUT / "manifest.json"), "Sha256": sha(OUT / "manifest.json"),
                      "Available": 258, "Admitted": 257, "Counts": counts,
                      "TotalDeclaredRows": sum(x["Rows"] for x in inventory), "Excluded": excluded}, indent=2))


if __name__ == "__main__":
    main()
