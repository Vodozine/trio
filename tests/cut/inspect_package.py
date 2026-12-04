"""Read-only package inspection. Does not modify package files or launch its UI.

Exit 0: static/dependency checks pass; 1: failure; 2: package not yet available.
GUI launch, playback and recovery evidence remain separate requirements.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
from datetime import datetime, timezone


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path, nargs="?", default=Path("dist/cut"))
    parser.add_argument("--json", type=Path, default=Path(__file__).parent / "evidence/package-inspection.json")
    parser.add_argument("--repo", type=Path, default=Path(__file__).resolve().parents[2])
    args = parser.parse_args()
    base = args.package.resolve()
    report = {"utc": datetime.now(timezone.utc).isoformat(), "package": str(base),
              "checks": [], "ui_launch": "pending separate process/UI check", "playback_sync": "pending"}
    def check(ok, name, detail=""):
        report["checks"].append({"state": "pass" if ok else "fail", "name": name, "detail": detail})
        print(("PASS " if ok else "FAIL ") + name + (": " + detail if detail else ""))
    if not base.is_dir() or not (base / "Trio.exe").exists():
        report["state"] = "pending"
        report["reason"] = "dist/cut/Trio.exe not yet available"
        print("PENDING " + report["reason"])
        code = 2
    else:
        files = sorted(p for p in base.rglob("*") if p.is_file())
        report["sha256"] = {str(p.relative_to(base)): hashlib.sha256(p.read_bytes()).hexdigest() for p in files}
        manifest_file, info_file = base / "manifest.json", base / "package-info.json"
        check(manifest_file.exists() and info_file.exists(), "package manifests present")
        if manifest_file.exists() and info_file.exists():
            manifest = json.loads(manifest_file.read_text(encoding="utf-8-sig"))
            info = json.loads(info_file.read_text(encoding="utf-8-sig"))
            report["built_utc"] = info.get("builtUtc")
            report["workspace_copy_differences"] = []
            for entry in manifest:
                relative = entry["file"]
                path = base / relative
                actual = hashlib.sha256(path.read_bytes()).hexdigest() if path.is_file() else None
                check(actual == entry["sha256"].lower(), "manifest hash " + relative)
                current = args.repo / relative
                if current.is_file() and hashlib.sha256(current.read_bytes()).hexdigest() != actual:
                    report["workspace_copy_differences"].append(relative)
            listed = {Path(x["file"]).as_posix() for x in manifest} | {"manifest.json"}
            check(listed == {p.relative_to(base).as_posix() for p in files}, "manifest covers exact package file set")
            report["source_comparisons"] = []
            for source in info["sources"]:
                path = args.repo / source["file"]
                actual = hashlib.sha256(path.read_bytes()).hexdigest() if path.is_file() else None
                match = actual == source["sha256"].lower()
                check(match, "current source matches packaged build record " + source["file"])
                report["source_comparisons"].append({"file": source["file"], "sha256": actual, "matches": match})
            check({x["file"] for x in info["sources"]} == {p.relative_to(args.repo).as_posix() for p in (args.repo / "substrate").glob("*.cs")}, "all current product sources accounted for")
            check(hashlib.sha256((base / "Trio.exe").read_bytes()).hexdigest() == info["executableSha256"].lower(), "executable matches recorded build hash")
            if report["workspace_copy_differences"]:
                print("NOTICE package/workspace copy differences: " + ", ".join(report["workspace_copy_differences"]))
        check((base / "Trio.exe").read_bytes()[:2] == b"MZ", "Windows executable header")
        backend = {}
        for name in ("ffmpeg", "ffprobe"):
            bundled = base / "tools/cut-media" / (name + ".exe")
            binary = str(bundled) if bundled.exists() else shutil.which(name)
            check(bool(binary), name + " dependency resolvable", binary or "not bundled or on PATH")
            if binary:
                p = subprocess.run([binary, "-version"], capture_output=True, text=True, timeout=15)
                check(p.returncode == 0, name + " executable runs", p.stdout.splitlines()[0] if p.stdout else p.stderr)
                backend[name] = binary
        report["standalone_backend"] = all((base / "tools/cut-media" / (name + ".exe")).exists() for name in ("ffmpeg", "ffprobe"))
        report["backend"] = backend
        for name in ("cut-first", "cut-layers", "cut-broken"):
            field = base / "fields" / (name + ".trio")
            check(field.exists(), name + " packaged field")
            if not field.exists():
                continue
            source = field.read_text(encoding="utf-8-sig")
            references = list(re.finditer(r'^\s*that:\s*asset\b[^\r\n]*\bpath="((?:\\.|[^"\\])*)"', source, re.M))
            check(bool(references), name + " contains actual asset declarations")
            for match in references:
                # The fixed examples use plain slash paths; parse JSON-compatible escapes.
                relative = json.loads('"' + match.group(1) + '"')
                resolved = (field.parent / relative).resolve()
                check(resolved.is_relative_to(base), name + " asset contained in package", relative)
                check(resolved.is_file(), name + " asset path resolves", relative)
                if resolved.is_file() and "ffprobe" in backend:
                    result = subprocess.run([backend["ffprobe"], "-v", "error", "-show_entries", "stream=codec_type",
                                             "-of", "json", str(resolved)], capture_output=True, text=True, timeout=30)
                    check(result.returncode == 0 and bool(json.loads(result.stdout).get("streams")), name + " packaged asset probe", relative)
        docs = [str(p.relative_to(base)) for p in files if p.suffix.lower() in (".md", ".txt")]
        report["documentation"] = docs
        check(bool(docs), "package contains documentation")
        # Read-only verification must leave byte contents unchanged.
        changed = [str(p.relative_to(base)) for p in files if hashlib.sha256(p.read_bytes()).hexdigest() != report["sha256"][str(p.relative_to(base))]]
        check(not changed, "package bytes unchanged by inspection", ", ".join(changed))
        report["package_manifest_integrity"] = all(c["state"] == "pass" for c in report["checks"] if c["name"].startswith("manifest ") or c["name"] == "executable matches recorded build hash")
        report["current_source_match"] = all(c["matches"] for c in report.get("source_comparisons", [])) and bool(report.get("source_comparisons"))
        report["source_drift"] = [c["file"] for c in report.get("source_comparisons", []) if not c["matches"]]
        code = 1 if any(c["state"] == "fail" for c in report["checks"]) else 0
        report["state"] = "fail" if code else "pass-static-only"
    args.json.parent.mkdir(parents=True, exist_ok=True)
    args.json.write_text(json.dumps(report, indent=2) + "\n")
    return code


if __name__ == "__main__":
    sys.exit(main())
