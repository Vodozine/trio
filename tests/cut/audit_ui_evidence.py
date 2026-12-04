"""Audit recorded UI telemetry and source provenance; never certifies physical sync."""
import csv
import hashlib
import json
from pathlib import Path
import re
import sys
from datetime import datetime, timezone

def read(path):
    raw = path.read_bytes()
    return raw.decode("utf-16" if raw.startswith((b"\xff\xfe", b"\xfe\xff")) else "utf-8-sig")


run = Path(sys.argv[1])
out = Path(sys.argv[2]) if len(sys.argv) > 2 else Path(__file__).parent / "evidence/ui-telemetry-audit.json"
log = read(run / "tests.log")
rows = list(csv.DictReader(read(run / "presentation.csv").splitlines())) if (run / "presentation.csv").exists() else []
hashes = json.loads(read(run / "source-hashes.json")) if (run / "source-hashes.json").exists() else []
differences = [item["Path"] for item in hashes if hashlib.sha256(Path(item["Path"]).read_bytes()).hexdigest().lower() != item["Hash"].lower()]
result = re.search(r"RESULT passed=(\d+) failed=(\d+) pending=(\d+)", log)
partial = re.search(r"ROUND2 passed=(\d+) failed=(\d+)", log)
beep_match = re.search(r"beep_sample=(\d+)", log)
beep = int(beep_match[1]) if beep_match else None
markers = [r for r in rows if r["white_marker"].lower() == "true"]
age = max((float(r["mci_ms"]) - int(r["frame"]) * 1000 / 30 for r in rows), default=None)
index_error = max((abs(int(float(r["mci_ms"]) * 30 / 1000) - int(r["frame"])) for r in rows), default=None)
passed = bool(result and result[2] == "0" and result[3] == "0" and not differences and markers)
partial_pass = bool(partial and partial[2] == "0" and not differences and hashes)
report = {"utc": datetime.now(timezone.utc).isoformat(), "audited_run": str(run.resolve()),
          "state": "pass-recorded-telemetry" if passed else "pass-partial-groups-telemetry-pending" if partial_pass else "fail-audit", "fresh_ui_run": False,
          "groups": {"pass": int(result[1]), "fail": int(result[2]), "pending": int(result[3])} if result else {"round2_pass": int(partial[1]), "round2_fail": int(partial[2])} if partial else {},
          "failures": [line for line in log.splitlines() if line.startswith("FAIL ")],
          "source_hash_mismatches": differences, "source_files_checked": len(hashes),
          "paint_events": len(rows), "max_frame_age_ms": age, "max_frame_index_error": index_error,
          "beep_sample": beep, "marker_paint_rows": markers,
          "marker_device_clock_difference_ms": abs(float(markers[0]["mci_ms"]) - beep / 48) if markers else None,
          "physical_sync": "NOT MEASURED", "native_walkthrough": "NOT CERTIFIED by this audit",
          "input_sha256": {name: hashlib.sha256((run / name).read_bytes()).hexdigest() for name in ("tests.log", "presentation.csv", "source-hashes.json") if (run / name).exists()}}
out.write_text(json.dumps(report, indent=2) + "\n")
print(json.dumps(report, indent=2))
sys.exit(0 if passed else 2 if partial_pass else 1)
