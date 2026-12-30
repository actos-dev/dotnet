#!/usr/bin/env python3
"""Compare backend OpenAPI operations against Actos .NET SDK resource methods.

Usage:
  python3 scripts/check_endpoints.py <path-to-openapi.json> [--omissions scripts/endpoint_omissions.json] [--resources src/Actos/Resources]
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

HTTP_METHODS = {"get", "post", "put", "patch", "delete"}

DIRECT_CALL_RE = re.compile(
    r"HttpMethod\.(Get|Post|Put|Patch|Delete)\s*,\s*\$?\"(/[^\"]*)\"",
    re.MULTILINE,
)

# Matches private helpers that forward a `path` parameter to _transport.Request*,
# e.g. FetchPageAsync("/feed", ...) -> HttpMethod.Get, path
HELPER_DEF_RE = re.compile(
    r"(?:private|internal)\s+[\w<>,\s]+\s+(\w+)\s*\(\s*string\s+(\w+)\b[\s\S]*?HttpMethod\.(Get|Post|Put|Patch|Delete)\s*,\s*\2\b",
)


def normalize_path(path: str) -> str:
    """Replace path parameter names with {*} so OpenAPI and C# templates match."""
    path = path.split("?", 1)[0]
    if path != "/":
        path = path.rstrip("/")
    return re.sub(r"\{[^}]+\}", "{*}", path)


def load_openapi_operations(spec_path: Path) -> dict[tuple[str, str], str]:
    with spec_path.open(encoding="utf-8") as f:
        spec = json.load(f)

    paths = spec.get("paths")
    if not isinstance(paths, dict):
        raise ValueError(f"OpenAPI document has no valid 'paths' object: {spec_path}")

    ops: dict[tuple[str, str], str] = {}
    for raw_path, item in paths.items():
        if not isinstance(item, dict):
            continue
        norm = normalize_path(raw_path)
        for method in item:
            m = method.lower()
            if m in HTTP_METHODS:
                ops[(m.upper(), norm)] = raw_path
    return ops


def load_sdk_operations(resources_dir: Path) -> set[tuple[str, str]]:
    found: set[tuple[str, str]] = set()
    for cs_file in sorted(resources_dir.glob("*.cs")):
        text = cs_file.read_text(encoding="utf-8")
        for method, raw_path in DIRECT_CALL_RE.findall(text):
            found.add((method.upper(), normalize_path(raw_path)))

        for helper_match in HELPER_DEF_RE.finditer(text):
            helper_name, _param_name, method = helper_match.groups()
            call_re = re.compile(rf"\b{re.escape(helper_name)}\s*\(\s*\$?\"(/[^\"]*)\"")
            for raw_path in call_re.findall(text):
                found.add((method.upper(), normalize_path(raw_path)))

    return found


def load_omissions(omissions_path: Path) -> dict[tuple[str, str], str]:
    if not omissions_path.exists():
        return {}
    with omissions_path.open(encoding="utf-8") as f:
        data = json.load(f)
    omissions: dict[tuple[str, str], str] = {}
    for key, reason in data.items():
        if key.startswith("_"):
            continue
        parts = key.split(None, 1)
        if len(parts) != 2 or parts[0].upper() not in {m.upper() for m in HTTP_METHODS}:
            raise ValueError(f"Invalid omission entry key (expected 'METHOD /path'): {key!r}")
        omissions[(parts[0].upper(), normalize_path(parts[1]))] = str(reason)
    return omissions


def main() -> int:
    parser = argparse.ArgumentParser(description="Check Actos .NET SDK endpoint coverage against OpenAPI.")
    parser.add_argument("spec", type=Path, help="Path to backend docs/openapi.json")
    parser.add_argument(
        "--omissions",
        type=Path,
        default=Path("scripts/endpoint_omissions.json"),
        help="Path to deliberate omissions JSON file",
    )
    parser.add_argument(
        "--resources",
        type=Path,
        default=Path("src/Actos/Resources"),
        help="Path to SDK Resources directory",
    )
    args = parser.parse_args()

    spec_ops = load_openapi_operations(args.spec)
    sdk_ops = load_sdk_operations(args.resources)
    omissions = load_omissions(args.omissions)

    implemented = sorted(k for k in spec_ops if k in sdk_ops)
    omitted = sorted(k for k in spec_ops if k not in sdk_ops and k in omissions)
    missing = sorted(k for k in spec_ops if k not in sdk_ops and k not in omissions)
    stale_omissions = sorted(k for k in omissions if k not in spec_ops or k in sdk_ops)

    print(f"OpenAPI operations: {len(spec_ops)}")
    print(f"Implemented in SDK: {len(implemented)}")
    print(f"Deliberately omitted: {len(omitted)}")
    print(f"Missing: {len(missing)}")

    if stale_omissions:
        print("\nWarnings — stale entries in omissions file:")
        for method, path in stale_omissions:
            state = "now implemented" if (method, path) in sdk_ops else "not in OpenAPI"
            print(f"  - {method} {path} ({state})")

    if missing:
        print("\nMissing OpenAPI operations (add an SDK method or list in scripts/endpoint_omissions.json):")
        for method, path in missing:
            print(f"  - {method} {spec_ops[(method, path)]}")
        return 1

    print("\nOK: every OpenAPI operation is implemented or deliberately omitted.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
