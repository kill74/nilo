#!/usr/bin/env python3
"""Check that relative Markdown links resolve to existing files (and headings)."""

from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LINK_RE = re.compile(r"!?\[[^\]]*\]\(([^)\s]+)\)")
HEADING_RE = re.compile(r"^#{1,6}\s+(.*)$", re.MULTILINE)


def slugify(heading: str) -> str:
    slug = heading.strip().lower()
    slug = re.sub(r"[^\w\s-]", "", slug)
    return re.sub(r"\s+", "-", slug)


def heading_slugs(path: Path) -> set[str]:
    return {slugify(h) for h in HEADING_RE.findall(path.read_text(encoding="utf-8"))}


def iter_markdown() -> list[Path]:
    files = [ROOT / name for name in ("README.md", "CONTRIBUTING.md", "SECURITY.md", "CHANGELOG.md")]
    files += sorted((ROOT / "docs").rglob("*.md"))
    return [f for f in files if f.exists()]


def main() -> int:
    failures: list[str] = []
    for md in iter_markdown():
        for raw in LINK_RE.findall(md.read_text(encoding="utf-8")):
            if raw.startswith(("http://", "https://", "mailto:", "#", "/")):
                continue
            file_part, _, anchor = raw.partition("#")
            if not file_part:
                target = md
            else:
                target = (md.parent / file_part).resolve()
                if not target.exists():
                    failures.append(f"{md.relative_to(ROOT)}: broken link {raw}")
                    continue
            if anchor and target.suffix == ".md" and anchor not in heading_slugs(target):
                failures.append(f"{md.relative_to(ROOT)}: broken anchor {raw}")

    if failures:
        print("Broken internal links:")
        for failure in failures:
            print(f"  {failure}")
        return 1
    print("All internal links resolve.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
