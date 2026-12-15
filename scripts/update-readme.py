#!/usr/bin/env python3
"""Refreshes the status block in README.md from docs/REQUIREMENTS.md and test results.

Usage: python3 scripts/update-readme.py [path/to/results.trx ...]
Only the text between the status markers changes; the rest of the README is left alone.
"""
import datetime
import glob
import pathlib
import re
import sys
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parent.parent
README = ROOT / "README.md"
REQS = ROOT / "docs" / "REQUIREMENTS.md"
START, END = "<!-- status:start -->", "<!-- status:end -->"


def table_rows(section: str) -> list[list[str]]:
    rows = []
    for line in section.splitlines():
        if line.startswith("|") and not re.match(r"^\|\s*-", line):
            rows.append([c.strip() for c in line.strip().strip("|").split("|")])
    return rows[1:]  # drop the header row


def requirements() -> tuple[int, int, list[str]]:
    text = REQS.read_text(encoding="utf-8")
    built, _, todo = text.partition("## Not built yet")
    rows = table_rows(built)
    done = sum(1 for r in rows if len(r) > 2 and r[2].lower() == "done")
    pending = [r[0] for r in table_rows(todo) if r]
    return done, len(rows), pending


def passed_tests(paths: list[str]) -> int | None:
    files = [f for p in paths for f in glob.glob(p, recursive=True)]
    if not files:
        return None
    ns = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
    total = 0
    for f in files:
        counters = ET.parse(f).getroot().find(".//t:ResultSummary/t:Counters", ns)
        if counters is not None:
            total += int(counters.get("passed", "0"))
    return total


def main() -> int:
    done, total, pending = requirements()
    tests = passed_tests(sys.argv[1:])
    today = datetime.date.today().isoformat()
    lines = [
        START,
        f"**Status** (updated automatically on {today}): {done} of {total} requirements done"
        + (f", {tests} automated tests passing." if tests is not None else "."),
    ]
    if pending:
        lines.append("")
        lines.append("Still to come: " + "; ".join(pending) + ".")
    lines.append(END)
    block = "\n".join(lines)

    readme = README.read_text(encoding="utf-8")
    if START in readme and END in readme:
        new = re.sub(re.escape(START) + r".*?" + re.escape(END), lambda _: block, readme, flags=re.S)
    else:
        print("README has no status markers; nothing to do.", file=sys.stderr)
        return 1
    if new != readme:
        README.write_text(new, encoding="utf-8")
        print("README status updated.")
    else:
        print("README status already current.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
