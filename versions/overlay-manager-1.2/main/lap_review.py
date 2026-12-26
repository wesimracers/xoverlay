"""Per-lap ride height review read from iRacing disk telemetry (.ibt files).

iRacing only publishes ride height channels in disk telemetry, so the Overlay
Manager reads the .ibt files iRacing writes while the car is on track. No
overlay window has to be open to capture the data.
"""

import math
import os
import re
import struct
from datetime import datetime
from pathlib import Path


HEIGHT_CHANNELS = (
    ("LFrideHeight", "LF"),
    ("RFrideHeight", "RF"),
    ("LRrideHeight", "LR"),
    ("RRrideHeight", "RR"),
    ("CFSRrideHeight", "Splitter"),
)
SPLITTER_CHANNEL = "CFSRrideHeight"
STAT_NAMES = ("min", "max", "avg")
_TYPE_CODES = {1: "?", 2: "i", 3: "I", 4: "f", 5: "d"}
_TYPE_SIZES = {"?": 1, "i": 4, "I": 4, "f": 4, "d": 8}
_ROW_FIELDS = ("SessionTime", "SessionNum", "Lap", "IsOnTrack", "OnPitRoad", "LapLastLapTime",
               *(name for name, _label in HEIGHT_CHANNELS))
_HEADER_SIZE = 144
_VAR_HEADER_SIZE = 144
_CHUNK_ROWS = 8192
_REPORT_WINDOW_S = 5.0
_GAP_S = 1.0
_MIN_LAP_S = 3.0
_MIN_TRACK_SAMPLES = 60


def default_telemetry_dir():
    """Return the iRacing telemetry folder in the user's Documents."""
    try:
        from PyQt6.QtCore import QStandardPaths
        docs = QStandardPaths.writableLocation(QStandardPaths.StandardLocation.DocumentsLocation)
    except Exception:
        docs = ""
    if not docs:
        docs = os.path.join(os.path.expanduser("~"), "Documents")
    return Path(docs) / "iRacing" / "telemetry"


def format_lap_time(seconds):
    if seconds is None or not math.isfinite(seconds) or seconds <= 0:
        return "—"
    minutes, millis = divmod(int(round(seconds * 1000)), 60000)
    return f"{minutes}:{millis / 1000:06.3f}"


def _finite(value):
    return value if isinstance(value, (int, float)) and math.isfinite(value) else None


class _Header:
    __slots__ = ("path", "row_start", "stride", "fields", "rows", "session_info", "start_time")


def _read_header(handle, path):
    raw = handle.read(_HEADER_SIZE)
    if len(raw) != _HEADER_SIZE:
        return None
    (version, _status, tick_rate, _info_update, info_len, info_offset,
     var_count, var_offset, _buf_count, stride) = struct.unpack_from("<10i", raw, 0)
    row_start = struct.unpack_from("<i", raw, 52)[0]
    start_date = struct.unpack_from("<q", raw, 112)[0]
    if (version != 2 or tick_rate <= 0 or not 0 < var_count <= 4000 or var_offset < 112
            or not 0 < stride <= 1 << 20 or row_start < var_offset + _VAR_HEADER_SIZE * var_count):
        return None
    handle.seek(var_offset)
    var_bytes = handle.read(_VAR_HEADER_SIZE * var_count)
    if len(var_bytes) != _VAR_HEADER_SIZE * var_count:
        return None
    fields = {}
    wanted = set(_ROW_FIELDS)
    for base in range(0, len(var_bytes), _VAR_HEADER_SIZE):
        kind, offset, count = struct.unpack_from("<3i", var_bytes, base)
        name = var_bytes[base + 16:base + 48].split(b"\0", 1)[0].decode("ascii", "replace")
        code = _TYPE_CODES.get(kind)
        if name in wanted and code and count == 1 and 0 <= offset <= stride - _TYPE_SIZES[code]:
            fields[name] = (code, offset)
    if not {"SessionTime", "Lap"}.issubset(fields):
        return None
    info = ""
    if 0 < info_len <= 16 << 20 and info_offset > 0:
        handle.seek(info_offset)
        info = handle.read(info_len).split(b"\0", 1)[0].decode("latin-1", "replace")
    size = handle.seek(0, 2)
    rows = max(0, (size - row_start) // stride)
    header = _Header()
    header.path = Path(path)
    header.row_start, header.stride, header.fields, header.rows = row_start, stride, fields, rows
    header.session_info = info
    try:
        header.start_time = datetime.fromtimestamp(start_date) if start_date > 0 else None
    except (OverflowError, OSError, ValueError):
        header.start_time = None
    return header


def _row_struct(header, names):
    """One struct that unpacks only the selected fields from a full row."""
    chosen = sorted(((header.fields[name][1], header.fields[name][0], name)
                     for name in names if name in header.fields))
    parts, order, cursor = ["<"], [], 0
    for offset, code, name in chosen:
        if offset < cursor:
            continue
        if offset > cursor:
            parts.append(f"{offset - cursor}x")
        parts.append(code)
        order.append(name)
        cursor = offset + _TYPE_SIZES[code]
    if header.stride > cursor:
        parts.append(f"{header.stride - cursor}x")
    return struct.Struct("".join(parts)), order


def _yaml_value(text, key):
    match = re.search(rf"^\s*{key}:\s*(.*?)\s*$", text, re.MULTILINE)
    return match.group(1).strip().strip("'\"") if match else ""


def parse_session_info(text):
    """Extract the few session-info values the review needs, without full YAML parsing."""
    info = {
        "track": _yaml_value(text, "TrackDisplayName") or _yaml_value(text, "TrackName"),
        "session_id": _yaml_value(text, "SessionID"),
        "subsession_id": _yaml_value(text, "SubSessionID"),
        "car": "",
        "sessions": {},
    }
    driver_idx = _yaml_value(text, "DriverCarIdx")
    if driver_idx:
        for block in re.split(r"^\s*-\s+CarIdx:\s*", text, flags=re.MULTILINE)[1:]:
            first, _, rest = block.partition("\n")
            if first.strip() == driver_idx:
                info["car"] = _yaml_value(rest, "CarScreenName")
                break
    session_part = text.split("SessionInfo:", 1)[1] if "SessionInfo:" in text else ""
    for block in re.split(r"^\s*-\s+SessionNum:\s*", session_part, flags=re.MULTILINE)[1:]:
        first, _, rest = block.partition("\n")
        try:
            number = int(first.strip())
        except ValueError:
            continue
        info["sessions"][number] = _yaml_value(rest, "SessionType") or f"Session {number}"
    return info


class LapStats:
    """Ride height and timing collected for one lap."""

    def __init__(self, session_num, lap, stint):
        self.session_num, self.lap, self.stint = session_num, lap, stint
        self.first_t = self.last_t = None
        self.samples = 0
        self.pit_start = self.pit_end = False
        self.first_pit_t = self.last_pit_t = None
        self.reported_time = None
        self.lap_time = None
        self.complete = False
        self.splitter_dips = None
        self._below = False
        self.heights = {}

    def add_height(self, channel, value):
        entry = self.heights.get(channel)
        if entry is None:
            self.heights[channel] = [value, value, value, 1]
        else:
            if value < entry[0]:
                entry[0] = value
            if value > entry[1]:
                entry[1] = value
            entry[2] += value
            entry[3] += 1

    def sample_splitter(self, value):
        below = value < 0
        if self.splitter_dips is None:
            self.splitter_dips = 0
        if below and not self._below:
            self.splitter_dips += 1
        self._below = below

    def stats(self, channel):
        """Return (min, max, avg) in metres, or None."""
        entry = self.heights.get(channel)
        if not entry:
            return None
        return entry[0], entry[1], entry[2] / entry[3]

    @property
    def status(self):
        notes = []
        if self.pit_start:
            notes.append("Out lap")
        if self.pit_end:
            notes.append("In lap")
        if not self.complete and not self.pit_end:
            notes.append("Incomplete")
        return " · ".join(notes)


def read_ibt_laps(path, session_nums=None, stint=1):
    """Return LapStats for every lap in one .ibt file, in recording order."""
    with open(path, "rb") as handle:
        header = _read_header(handle, path)
        if header is None or header.rows <= 0:
            return []
        row, order = _row_struct(header, _ROW_FIELDS)
        index = {name: position for position, name in enumerate(order)}
        i_time, i_lap = index["SessionTime"], index["Lap"]
        i_num = index.get("SessionNum")
        i_track = index.get("IsOnTrack")
        i_pit = index.get("OnPitRoad")
        i_last = index.get("LapLastLapTime")
        channels = [(name, index[name]) for name, _label in HEIGHT_CHANNELS if name in index]
        i_splitter = index.get(SPLITTER_CHANNEL)
        laps, ordered = {}, []
        previous = None
        handle.seek(header.row_start)
        remaining = header.rows
        while remaining > 0:
            count = min(remaining, _CHUNK_ROWS)
            data = handle.read(count * header.stride)
            usable = len(data) // header.stride
            if usable <= 0:
                break
            remaining -= usable
            for values in row.iter_unpack(data[:usable * header.stride]):
                if i_track is not None and not values[i_track]:
                    previous = None
                    continue
                lap_number = values[i_lap]
                if lap_number < 0:
                    continue
                session_num = values[i_num] if i_num is not None else 0
                if session_nums is not None and session_num not in session_nums:
                    continue
                t = values[i_time]
                key = (session_num, lap_number)
                lap = laps.get(key)
                if lap is None:
                    lap = laps[key] = LapStats(session_num, lap_number, stint)
                    ordered.append(lap)
                    lap.first_t = t
                    if (previous is not None and previous.session_num == session_num
                            and previous.lap == lap_number - 1 and t - previous.last_t <= _GAP_S):
                        previous.complete = True
                        previous._next_first_t = t
                lap.last_t = t
                on_pit = bool(values[i_pit]) if i_pit is not None else False
                if on_pit:
                    if lap.first_pit_t is None:
                        lap.first_pit_t = t
                    lap.last_pit_t = t
                if i_last is not None and t - lap.first_t <= _REPORT_WINDOW_S:
                    before = laps.get((session_num, lap_number - 1))
                    if before is not None and before.complete:
                        before.reported_time = values[i_last]
                if not on_pit:
                    lap.samples += 1
                    for name, position in channels:
                        value = values[position]
                        if math.isfinite(value):
                            lap.add_height(name, value)
                    if i_splitter is not None and math.isfinite(values[i_splitter]):
                        lap.sample_splitter(values[i_splitter])
                previous = lap
    kept = []
    for lap in ordered:
        duration = (lap.last_t or 0.0) - (lap.first_t or 0.0)
        if not lap.complete and (duration < _MIN_LAP_S or lap.samples < _MIN_TRACK_SAMPLES):
            continue  # pit-box frames while iRacing places the car, with no driving data
        kept.append(lap)
        if lap.first_pit_t is not None:
            middle = lap.first_t + duration / 2.0
            lap.pit_start = lap.first_pit_t <= middle
            lap.pit_end = lap.last_pit_t > middle
        if lap.complete:
            elapsed = getattr(lap, "_next_first_t", None)
            elapsed = elapsed - lap.first_t if elapsed is not None else None
            reported = _finite(lap.reported_time)
            if reported and reported > 0 and (elapsed is None or abs(reported - elapsed) < 1.0):
                lap.lap_time = reported
            elif elapsed and elapsed > 0:
                lap.lap_time = elapsed
    return kept


class SessionEntry:
    """A driving session (event + session number) made of one or more .ibt stints."""

    def __init__(self, key, session_num, info):
        self.key = key
        self.session_num = session_num
        self.track = info.get("track") or "Unknown track"
        self.car = info.get("car") or "Unknown car"
        self.session_type = info.get("sessions", {}).get(session_num) or f"Session {session_num}"
        self.files = []
        self.start_time = None

    def add_file(self, path, start_time):
        self.files.append(Path(path))
        if start_time is not None and (self.start_time is None or start_time < self.start_time):
            self.start_time = start_time

    @property
    def label(self):
        when = self.start_time.strftime("%d %b %H:%M") if self.start_time else "Unknown time"
        stints = len(self.files)
        suffix = f" · {stints} stints" if stints > 1 else ""
        return f"{when} · {self.track} · {self.car} · {self.session_type}{suffix}"


def _boundary_session_nums(handle, header):
    if "SessionNum" not in header.fields or header.rows <= 0:
        return [0]
    code, offset = header.fields["SessionNum"]
    found = []
    for row_index in (0, header.rows - 1):
        handle.seek(header.row_start + row_index * header.stride + offset)
        raw = handle.read(_TYPE_SIZES[code])
        if len(raw) == _TYPE_SIZES[code]:
            value = struct.unpack("<" + code, raw)[0]
            if value not in found:
                found.append(value)
    return found or [0]


def list_sessions(directory=None, max_files=40):
    """Newest sessions first, grouped by iRacing session and session number."""
    directory = Path(directory) if directory else default_telemetry_dir()
    try:
        files = [path for path in directory.glob("*.ibt") if path.is_file()]
    except OSError:
        return []
    def mtime(path):
        try:
            return path.stat().st_mtime
        except OSError:
            return 0.0
    files.sort(key=mtime, reverse=True)
    sessions = {}
    for path in files[:max_files]:
        try:
            with open(path, "rb") as handle:
                header = _read_header(handle, path)
                if header is None or header.rows <= 0:
                    continue
                numbers = _boundary_session_nums(handle, header)
        except OSError:
            continue
        info = parse_session_info(header.session_info)
        event = info["subsession_id"] if info["subsession_id"] not in ("", "0") else info["session_id"]
        start = header.start_time or datetime.fromtimestamp(mtime(path))
        for number in numbers:
            if event in ("", "0"):
                key = ("file", str(path), number)
            else:
                key = ("event", event, info["track"], info["car"], number)
            entry = sessions.get(key)
            if entry is None:
                entry = sessions[key] = SessionEntry(key, number, info)
            entry.add_file(path, start)
    ordered = list(sessions.values())
    ordered.sort(key=lambda entry: entry.start_time or datetime.min, reverse=True)
    return ordered


def session_laps(entry):
    """Read every stint of a session; laps are ordered by stint then lap number."""
    laps = []
    stint = 0
    for path in sorted(entry.files, key=lambda path: path.name):
        try:
            found = read_ibt_laps(path, {entry.session_num}, stint + 1)
        except OSError:
            continue
        if found:
            stint += 1
            laps.extend(found)
    return laps


def session_summary(laps):
    """Combine per-lap min/max/avg into session totals per channel."""
    summary = {}
    for lap in laps:
        for channel, entry in lap.heights.items():
            total = summary.get(channel)
            if total is None:
                summary[channel] = list(entry)
            else:
                total[0] = min(total[0], entry[0])
                total[1] = max(total[1], entry[1])
                total[2] += entry[2]
                total[3] += entry[3]
    return {channel: (v[0], v[1], v[2] / v[3]) for channel, v in summary.items() if v[3]}
