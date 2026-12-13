#!/usr/bin/env python3
"""Unsloth Studio detection check for a Cognify-exported llama.cpp GGUF.

Unsloth Studio's ``detect_reasoning_flags`` (studio/backend/core/inference/
llama_cpp.py) reads ONLY the GGUF's ``tokenizer.chat_template``:

* template contains BOTH "enable_thinking" and "reasoning_effort"
  -> thinking toggle + effort selector (style ``enable_thinking_effort``)
* only "enable_thinking" -> thinking toggle only (style ``enable_thinking``)
* neither -> no reasoning UI (style ``none``)

The effort levels Studio offers are every QUOTED rung of the canonical scale
none/minimal/low/medium/high/xhigh/max that appears anywhere in the template
text (single or double quoted, including inside the embedded manifest JSON);
``none`` is ignored.

This script reimplements those rules, prints the detected style and levels,
and exits non-zero when a THINKING mind (its embedded cognify manifest says
``thinking.enabled``) does not report ``enable_thinking_effort`` — i.e. the
export predates the effort cue or lost it.

Usage: python3 scripts/check_unsloth_detection.py <model.gguf> [...]
Reads ``tokenizer.chat_template`` with gguf-py when it is installed and falls
back to a self-contained GGUF v2/v3 parser otherwise (no dependencies needed).
"""
from __future__ import annotations

import json
import re
import struct
import sys

STUDIO_SCALE = ("none", "minimal", "low", "medium", "high", "xhigh", "max")


def _read_template_gguf_py(path: str) -> str | None:
    """Read tokenizer.chat_template via gguf-py (when installed)."""
    try:
        from gguf import GGUFReader  # type: ignore
    except ImportError:
        return None
    reader = GGUFReader(path)
    field = reader.fields.get("tokenizer.chat_template")
    if field is None:
        return None
    # gguf-py string fields store offsets into the reader's string pool.
    parts = []
    for chunk in field.parts:
        parts.append(bytes(chunk).decode("utf-8", errors="replace"))
    return "".join(parts) or None


def _read_template_fallback(path: str) -> str | None:
    """Self-contained GGUF v2/v3 string-KV reader (no dependencies)."""
    with open(path, "rb") as fh:
        data = fh.read()
    if data[:4] != b"GGUF":
        raise ValueError(f"{path}: not a GGUF file")
    version, tensor_count, kv_count = struct.unpack_from("<IQQ", data, 4)
    if version not in (2, 3):
        raise ValueError(f"{path}: unsupported GGUF version {version}")
    pos = 24

    def read_str() -> str:
        nonlocal pos
        (n,) = struct.unpack_from("<Q", data, pos)
        pos += 8
        s = data[pos:pos + n].decode("utf-8", errors="replace")
        pos += n
        return s

    def skip_value(vtype: int) -> None:
        nonlocal pos
        sizes = {0: 1, 1: 1, 2: 2, 3: 2, 4: 4, 5: 4, 6: 4, 7: 1,
                 10: 8, 11: 8, 12: 8}
        if vtype == 8:            # string
            read_str()
        elif vtype == 9:          # array: element type + count + items
            etype, count = struct.unpack_from("<IQ", data, pos)
            pos += 12
            for _ in range(count):
                skip_value(etype)
        else:
            pos += sizes[vtype]

    template = None
    for _ in range(kv_count):
        key = read_str()
        (vtype,) = struct.unpack_from("<I", data, pos)
        pos += 4
        if key == "tokenizer.chat_template" and vtype == 8:
            template = read_str()
        else:
            skip_value(vtype)
    return template


def scan_levels(template: str) -> list[str]:
    """Studio's level scan: quoted rungs anywhere in the text, none removed."""
    found = [level for level in STUDIO_SCALE if level != "none" and (
        f"'{level}'" in template or f'"{level}"' in template)]
    return found


def detect_style(template: str) -> str:
    has_thinking = "enable_thinking" in template
    has_effort = "reasoning_effort" in template
    if has_thinking and has_effort:
        return "enable_thinking_effort"
    if has_thinking:
        return "enable_thinking"
    return "none"


def is_thinking_mind(template: str) -> bool:
    """True when the mind itself thinks: prefer the embedded cognify
    manifest (thinking.enabled), fall back to the cue branch."""
    match = re.search(r"cognify_manifest = '(.*?)' %\}", template)
    if match:
        try:
            manifest = json.loads(match.group(1).replace("\\u0027", "'"))
            return bool(manifest.get("thinking", {}).get("enabled"))
        except (ValueError, json.JSONDecodeError):
            pass
    return "enable_thinking" in template


def main(argv: list[str]) -> int:
    if len(argv) < 2:
        print(__doc__)
        return 2
    failures = 0
    for path in argv[1:]:
        template = _read_template_gguf_py(path)
        reader = "gguf-py"
        if template is None:
            template = _read_template_fallback(path)
            reader = "builtin"
        if template is None:
            print(f"{path}: no tokenizer.chat_template found")
            failures += 1
            continue
        style = detect_style(template)
        levels = scan_levels(template)
        thinking = is_thinking_mind(template)
        print(f"{path}  [reader: {reader}]")
        print(f"  style:  {style}")
        print(f"  levels: {', '.join(levels) if levels else '(none quoted)'}")
        print(f"  thinking mind: {thinking}")
        if thinking and style != "enable_thinking_effort":
            print("  FAIL: a thinking mind must report enable_thinking_effort "
                  "(re-export with the effort-cue template)")
            failures += 1
        elif thinking:
            print("  OK: Unsloth Studio will show the thinking toggle and "
                  "the effort selector")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
