#!/usr/bin/env python3
"""Validate .github/announcements/*.md and build announcements.json for Cloudflare R2."""

from __future__ import annotations

import argparse
import json
import re
import sys
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlparse

ALLOWED_LEVELS = {"normal", "important", "urgent"}
VERSION_RE = re.compile(r"^[vV]?\d+\.\d+(?:\.\d+){0,2}$")
KNOWN_KEYS = {
    "id",
    "title",
    "summary",
    "level",
    "pinned",
    "archived",
    "publishedAt",
    "updatedAt",
    "startsAt",
    "expiresAt",
    "minVersion",
    "maxVersion",
    "linkText",
    "linkUrl",
}


def parse_frontmatter(text: str, file_path: Path) -> tuple[dict[str, str], str]:
    normalized = text.replace("\r\n", "\n").replace("\r", "\n")
    if normalized.startswith("\ufeff"):
        normalized = normalized[1:]

    if not normalized.startswith("---\n"):
        raise ValueError(f"{file_path}: missing opening YAML frontmatter delimiter '---'")

    closing_idx = normalized.find("\n---\n", 4)
    if closing_idx < 0:
        if normalized.endswith("\n---"):
            closing_idx = len(normalized) - 4
            body = ""
        else:
            raise ValueError(f"{file_path}: missing closing YAML frontmatter delimiter '---'")
    else:
        body = normalized[closing_idx + 5 :].strip()

    raw_header = normalized[4:closing_idx]
    meta: dict[str, str] = {}
    for line_no, raw_line in enumerate(raw_header.split("\n"), start=2):
        stripped = raw_line.strip()
        if not stripped or stripped.startswith("#"):
            continue
        if ":" not in raw_line:
            raise ValueError(f"{file_path}:{line_no}: invalid frontmatter line '{raw_line}'")
        key, raw_val = raw_line.split(":", 1)
        key = key.strip()
        if key not in KNOWN_KEYS:
            raise ValueError(f"{file_path}:{line_no}: unknown frontmatter field '{key}'")
        val = raw_val.strip()
        if len(val) >= 2 and ((val[0] == '"' and val[-1] == '"') or (val[0] == "'" and val[-1] == "'")):
            val = val[1:-1]
        meta[key] = val

    return meta, body


def parse_bool(value: str | None, field: str, file_path: Path, default: bool = False) -> bool:
    if value is None or value == "":
        return default
    lowered = value.lower()
    if lowered in {"true", "yes", "1"}:
        return True
    if lowered in {"false", "no", "0"}:
        return False
    raise ValueError(f"{file_path}: field '{field}' expects boolean true/false, got '{value}'")


def parse_iso_utc(value: str | None, field: str, file_path: Path, required: bool = False) -> str | None:
    if value is None or value == "":
        if required:
            raise ValueError(f"{file_path}: required field '{field}' is missing")
        return None

    candidate = value.strip()
    if candidate.endswith("Z") or candidate.endswith("z"):
        candidate = candidate[:-1] + "+00:00"
    try:
        dt = datetime.fromisoformat(candidate)
    except ValueError as exc:
        raise ValueError(
            f"{file_path}: field '{field}' must be ISO 8601 datetime (e.g. 2027-01-02T14:00:00+08:00), got '{value}'"
        ) from exc

    if dt.tzinfo is None:
        raise ValueError(f"{file_path}: field '{field}' must include explicit timezone offset (e.g. +08:00 or Z)")

    return dt.astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def validate_version(value: str | None, field: str, file_path: Path) -> str | None:
    if value is None or value == "":
        return None
    cleaned = value.strip().lstrip("vV")
    if not VERSION_RE.match(cleaned):
        raise ValueError(f"{file_path}: field '{field}' must be a valid version like 0.6.0.1, got '{value}'")
    return cleaned


def validate_https_url(value: str | None, file_path: Path) -> str:
    if value is None or value == "":
        return ""
    parsed = urlparse(value.strip())
    if parsed.scheme.lower() != "https" or not parsed.netloc:
        raise ValueError(f"{file_path}: field 'linkUrl' must be a valid https:// URL, got '{value}'")
    return value.strip()


def collect_announcements(source_dir: Path) -> dict:
    if not source_dir.is_dir():
        raise ValueError(f"Announcements source directory does not exist: {source_dir}")

    md_files = sorted(
        path
        for path in source_dir.glob("*.md")
        if path.name.lower() != "readme.md" and not path.name.startswith("_")
    )

    seen_ids: dict[str, Path] = {}
    entries: list[dict] = []

    for md_path in md_files:
        meta, body = parse_frontmatter(md_path.read_text(encoding="utf-8"), md_path)

        entry_id = (meta.get("id") or md_path.stem).strip()
        if not entry_id:
            raise ValueError(f"{md_path}: announcement id cannot be empty")
        if entry_id in seen_ids:
            raise ValueError(f"{md_path}: duplicate announcement id '{entry_id}' (already used in {seen_ids[entry_id]})")
        seen_ids[entry_id] = md_path

        title = (meta.get("title") or "").strip()
        if not title:
            raise ValueError(f"{md_path}: required field 'title' is missing")

        summary = (meta.get("summary") or "").strip()
        if not body and not summary:
            raise ValueError(f"{md_path}: announcement Markdown body cannot be empty")

        level = (meta.get("level") or "normal").strip().lower()
        if level not in ALLOWED_LEVELS:
            raise ValueError(
                f"{md_path}: field 'level' must be one of {sorted(ALLOWED_LEVELS)}, got '{level}'"
            )

        pinned = parse_bool(meta.get("pinned"), "pinned", md_path, default=False)
        archived = parse_bool(meta.get("archived"), "archived", md_path, default=False)
        published_at = parse_iso_utc(meta.get("publishedAt"), "publishedAt", md_path, required=True)
        updated_at = parse_iso_utc(meta.get("updatedAt"), "updatedAt", md_path, required=False)
        starts_at = parse_iso_utc(meta.get("startsAt"), "startsAt", md_path, required=False)
        expires_at = parse_iso_utc(meta.get("expiresAt"), "expiresAt", md_path, required=False)
        min_version = validate_version(meta.get("minVersion"), "minVersion", md_path)
        max_version = validate_version(meta.get("maxVersion"), "maxVersion", md_path)
        link_url = validate_https_url(meta.get("linkUrl"), md_path)
        link_text = (meta.get("linkText") or "").strip()
        if link_url and not link_text:
            link_text = "查看详情"
        if not link_url:
            link_text = ""

        item: dict[str, object] = {
            "id": entry_id,
            "title": title,
            "level": level,
            "isPinned": pinned,
            "isArchived": archived,
            "publishedAtUtc": published_at,
            "content": body if body else summary,
        }
        if summary:
            item["summary"] = summary
        if updated_at:
            item["updatedAtUtc"] = updated_at
        if starts_at:
            item["startsAtUtc"] = starts_at
        if expires_at:
            item["expiresAtUtc"] = expires_at
        if min_version:
            item["minVersion"] = min_version
        if max_version:
            item["maxVersion"] = max_version
        if link_url:
            item["linkText"] = link_text
            item["linkUrl"] = link_url

        entries.append(item)

    entries.sort(
        key=lambda item: (
            0 if item.get("isArchived") else 1,
            1 if item.get("isPinned") else 0,
            str(item.get("publishedAtUtc") or ""),
        ),
        reverse=True,
    )

    now_utc = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    return {
        "schemaVersion": 1,
        "updatedAtUtc": now_utc,
        "announcements": entries,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description="Validate and build RocoPilot announcements.json")
    parser.add_argument(
        "--source-dir",
        type=Path,
        default=Path(__file__).resolve().parent,
        help="Directory containing announcement Markdown files",
    )
    parser.add_argument(
        "--output",
        type=Path,
        default=None,
        help="Optional output path for generated announcements.json",
    )
    parser.add_argument(
        "--check",
        action="store_true",
        help="Validate source files without writing output file",
    )
    args = parser.parse_args()

    feed = collect_announcements(args.source_dir)

    # Also validate _template.md syntax if present so the template never drifts.
    template_path = args.source_dir / "_template.md"
    if template_path.is_file():
        parse_frontmatter(template_path.read_text(encoding="utf-8"), template_path)

    rendered = json.dumps(feed, ensure_ascii=False, indent=2) + "\n"
    if not args.check and args.output is not None:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(rendered, encoding="utf-8")
        print(f"Wrote {len(feed['announcements'])} announcement(s) to {args.output}")
    else:
        print(f"Validated {len(feed['announcements'])} published announcement(s) in {args.source_dir}")

    return 0


if __name__ == "__main__":
    sys.exit(main())
