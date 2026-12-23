"""Recover iRacing's driver list when the SDK cache has none.

pyirsdk keeps the first DriverInfo document it parsed until
session_info_update increases. A session that is still loading, or a
document that fails YAML because a new field contains a colon, then stays
empty for the whole session. Relative and standings both list cars from
that document, so they draw nothing even while car telemetry is live.
The line reader below uses the driver records in the raw session text.
"""

import re


_INT_FIELDS = {
    "CarIdx", "CarClassID", "CarID", "UserID", "TeamID", "IRating",
    "CarIsPaceCar", "CarIsAI", "IsSpectator",
}


def _unquote(value):
    value = value.strip()
    if len(value) >= 2 and value[0] == '"' and value[-1] == '"':
        value = value[1:-1].replace('\\"', '"').replace("\\\\", "\\")
    return value


def _as_int(value):
    text = _unquote(value)
    if re.fullmatch(r"-?\d+", text):
        try:
            return int(text)
        except ValueError:
            return text
    return text


def drivers_from_session_text(text):
    """Return driver records from a DriverInfo section, ignoring broken lines."""
    if not text:
        return []
    drivers = []
    current = None
    in_drivers = False
    for line in text.splitlines():
        stripped = line.strip()
        if not in_drivers:
            if stripped == "Drivers:":
                in_drivers = True
            continue
        if stripped.startswith("- "):
            if current and "CarIdx" in current:
                drivers.append(current)
            current = {}
            stripped = stripped[2:].strip()
        elif stripped and not line[:1].isspace():
            break
        if not stripped or current is None or ":" not in stripped:
            continue
        key, _, raw = stripped.partition(":")
        key = key.strip()
        if not key or any(ch.isspace() for ch in key):
            continue
        current[key] = _as_int(raw) if key in _INT_FIELDS else _unquote(raw)
    if current and "CarIdx" in current:
        drivers.append(current)
    return drivers


def recover_driver_info(parsed, text):
    """Keep a parsed DriverInfo that already has drivers; otherwise rebuild it."""
    if isinstance(parsed, dict):
        drivers = parsed.get("Drivers")
        if isinstance(drivers, list) and drivers:
            return parsed
    blocks = drivers_from_session_text(text)
    if not blocks:
        return parsed if isinstance(parsed, dict) else {}
    info = dict(parsed) if isinstance(parsed, dict) else {}
    info["Drivers"] = blocks
    return info


def extract_session_section(memory, offset, length, name):
    """Slice one top-level session-info section without stopping at a blank line."""
    try:
        start = int(offset)
        end = start + int(length)
    except (TypeError, ValueError):
        return ""
    if memory is None or start < 0 or end <= start:
        return ""
    marker = ("\n%s:\n" % name).encode("ascii")
    try:
        found = memory.find(marker, start, end)
    except Exception:
        return ""
    if found is None or found < 0 or found >= end:
        return ""
    body = found + 1
    rest_from = body + len(marker) - 1
    try:
        match = re.search(br"\n[A-Za-z][A-Za-z0-9_]*:\n", memory[rest_from:end])
    except Exception:
        match = None
    stop = rest_from + match.start() if match else end
    raw = memory[body:stop]
    raw = raw.tobytes() if isinstance(raw, memoryview) else bytes(raw)
    raw = raw.rstrip(b"\x00")
    try:
        sample = memory[start:min(end, start + 80)]
        sample = sample.tobytes() if isinstance(sample, memoryview) else bytes(sample)
    except Exception:
        sample = b""
    encoding = "utf-8" if b"Encoding: UTF8" in sample else "cp1252"
    return raw.decode(encoding, errors="replace")
