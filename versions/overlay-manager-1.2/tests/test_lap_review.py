import os
os.environ["QT_QPA_PLATFORM"] = "offscreen"
import json
import struct
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "main"))

from PyQt6.QtWidgets import QApplication, QPushButton

import lap_review
import lap_review_ui

APP = QApplication.instance() or QApplication([])

RATE = 60
VARS = (
    ("SessionTime", 5), ("SessionNum", 2), ("Lap", 2), ("IsOnTrack", 1), ("OnPitRoad", 1),
    ("Speed", 4), ("LapLastLapTime", 4), ("LFrideHeight", 4), ("RFrideHeight", 4),
    ("LRrideHeight", 4), ("RRrideHeight", 4), ("CFSRrideHeight", 4),
)
CODES = {1: "?", 2: "i", 4: "f", 5: "d"}
SIZES = {1: 1, 2: 4, 4: 4, 5: 8}

SESSION_INFO = """---
WeekendInfo:
 TrackName: testtrack
 TrackDisplayName: Test Raceway
 SessionID: 555
 SubSessionID: 777
DriverInfo:
 DriverCarIdx: 1
 Drivers:
 - CarIdx: 0
   CarScreenName: Pace Car
 - CarIdx: 1
   CarScreenName: Porsche 911 GT3 R (992)
SessionInfo:
 Sessions:
 - SessionNum: 0
   SessionType: Practice
 - SessionNum: 1
   SessionType: Lone Qualify
...
"""


def write_ibt(path, rows, start=1765990000):
    offsets, cursor = {}, 0
    for name, kind in VARS:
        offsets[name] = cursor
        cursor += SIZES[kind]
    stride = cursor
    info = SESSION_INFO.encode("latin-1") + b"\0"
    var_offset = 144
    info_offset = var_offset + 144 * len(VARS)
    row_start = info_offset + len(info)
    header = bytearray(144)
    struct.pack_into("<10i", header, 0, 2, 1, RATE, 1, len(info), info_offset, len(VARS), var_offset, 1, stride)
    struct.pack_into("<2i", header, 48, len(rows), row_start)
    struct.pack_into("<q2d2i", header, 112, start, 0.0, 0.0, 0, len(rows))
    var_headers = bytearray()
    for name, kind in VARS:
        block = bytearray(144)
        struct.pack_into("<3i", block, 0, kind, offsets[name], 1)
        block[16:16 + len(name)] = name.encode("ascii")
        var_headers += block
    body = bytearray()
    for values in rows:
        row = bytearray(stride)
        for name, kind in VARS:
            struct.pack_into("<" + CODES[kind], row, offsets[name], values.get(name, 0))
        body += row
    Path(path).write_bytes(bytes(header) + bytes(var_headers) + info + bytes(body))


def stint_rows(session_num=0, first_lap=0, t0=100.0):
    """Out lap (40 s, pit for first 10 s), two timed laps (30 s, 29.5 s), in lap (20 s)."""
    plan = [(first_lap, 40.0, "out"), (first_lap + 1, 30.0, "dips"),
            (first_lap + 2, 29.5, ""), (first_lap + 3, 20.0, "in")]
    rows, t, last_time = [], t0, -1.0
    # Pit-box frames before driving: on track, on pit road, should not become a lap.
    for _ in range(30):
        rows.append({"SessionTime": t, "SessionNum": session_num, "Lap": first_lap, "IsOnTrack": True,
                     "OnPitRoad": True, "LapLastLapTime": -1.0})
        t += 1 / RATE
    previous_length = None
    for lap, length, kind in plan:
        frames = int(round(length * RATE))
        for frame in range(frames):
            elapsed = frame / RATE
            pit = (kind == "out" and elapsed < 10.0) or (kind == "in" and elapsed >= 10.0)
            if previous_length is not None and elapsed >= 1.0:
                last_time = previous_length
            phase = frame / frames
            lf = 0.050 + 0.010 * phase - (0.004 if lap == first_lap + 2 and frame == 5 else 0.0)
            splitter = 0.020
            if kind == "dips" and (300 <= frame < 320 or 900 <= frame < 905):
                splitter = -0.002
            if pit:
                lf, splitter = 0.200, 0.200  # garage-like height that must not count
            rows.append({
                "SessionTime": t, "SessionNum": session_num, "Lap": lap, "IsOnTrack": True,
                "OnPitRoad": pit, "Speed": 50.0, "LapLastLapTime": last_time,
                "LFrideHeight": lf, "RFrideHeight": lf + 0.001, "LRrideHeight": lf + 0.010,
                "RRrideHeight": lf + 0.011, "CFSRrideHeight": splitter,
            })
            t += 1 / RATE
        previous_length = length
    # Back in the garage: off track rows are ignored.
    rows.append({"SessionTime": t, "SessionNum": session_num, "Lap": first_lap + 3, "IsOnTrack": False})
    return rows


class LapReviewParserTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.dir = Path(self.tmp.name)

    def tearDown(self):
        self.tmp.cleanup()

    def test_laps_times_and_ride_height_stats(self):
        path = self.dir / "porsche_test 2026-12-17 10-00-00.ibt"
        write_ibt(path, stint_rows())
        laps = lap_review.read_ibt_laps(path)
        self.assertEqual([lap.lap for lap in laps], [0, 1, 2, 3])
        out_lap, lap1, lap2, in_lap = laps
        self.assertEqual(out_lap.status, "Out lap")
        self.assertEqual(in_lap.status, "In lap")
        self.assertEqual(lap1.status, "")
        self.assertAlmostEqual(out_lap.lap_time, 40.0, places=3)
        self.assertAlmostEqual(lap1.lap_time, 30.0, places=3)
        self.assertAlmostEqual(lap2.lap_time, 29.5, places=3)
        self.assertIsNone(in_lap.lap_time)
        low, high, avg = lap1.stats("LFrideHeight")
        self.assertAlmostEqual(low, 0.050, places=5)
        self.assertLess(high, 0.0601)
        self.assertTrue(low < avg < high)
        self.assertAlmostEqual(lap2.stats("LFrideHeight")[0], 0.046, places=4)
        # Pit-road samples (0.200 m) are excluded from the stats.
        self.assertLess(out_lap.stats("LFrideHeight")[1], 0.061)
        self.assertLess(in_lap.stats("CFSRrideHeight")[1], 0.021)
        self.assertEqual(lap1.splitter_dips, 2)
        self.assertEqual(lap2.splitter_dips, 0)
        self.assertAlmostEqual(lap1.stats("RRrideHeight")[0], 0.061, places=5)

    def test_sessions_group_stints_and_label(self):
        write_ibt(self.dir / "porsche_test 2026-12-17 10-00-00.ibt", stint_rows(), start=1765990000)
        write_ibt(self.dir / "porsche_test 2026-12-17 10-10-00.ibt", stint_rows(first_lap=4, t0=900.0),
                  start=1765990600)
        write_ibt(self.dir / "porsche_test 2026-12-17 10-30-00.ibt", stint_rows(session_num=1),
                  start=1765991800)
        sessions = lap_review.list_sessions(self.dir)
        self.assertEqual(len(sessions), 2)
        qualify, practice = sessions
        self.assertIn("Lone Qualify", qualify.label)
        self.assertIn("Test Raceway", practice.label)
        self.assertIn("Porsche 911 GT3 R (992)", practice.label)
        self.assertIn("2 stints", practice.label)
        laps = lap_review.session_laps(practice)
        self.assertEqual([(lap.stint, lap.lap) for lap in laps],
                         [(1, 0), (1, 1), (1, 2), (1, 3), (2, 4), (2, 5), (2, 6), (2, 7)])
        summary = lap_review.session_summary(laps)
        self.assertAlmostEqual(summary["LFrideHeight"][0], 0.046, places=4)

    def test_non_telemetry_files_are_ignored(self):
        (self.dir / "broken.ibt").write_bytes(b"not telemetry")
        self.assertEqual(lap_review.list_sessions(self.dir), [])


class LapReviewDialogTests(unittest.TestCase):
    def test_dialog_lists_laps_with_min_max_avg_columns(self):
        with tempfile.TemporaryDirectory() as directory:
            write_ibt(Path(directory) / "porsche_test 2026-12-17 10-00-00.ibt", stint_rows())
            dialog = lap_review_ui.LapReviewDialog(telemetry_dir=directory)
            try:
                headers = [dialog.table.horizontalHeaderItem(i).text() for i in range(dialog.table.columnCount())]
                self.assertEqual(headers[:4], ["Stint", "Lap", "Lap time", "Status"])
                for label in ("LF", "RF", "LR", "RR", "Splitter"):
                    for stat in ("min", "max", "avg"):
                        self.assertIn(f"{label} {stat}", headers)
                self.assertEqual(headers[-1], "Splitter dips")
                self.assertEqual(dialog.table.rowCount(), 4 + 2)  # laps + clean/all summaries
                self.assertEqual(dialog.table.item(2, 2).text(), "0:29.500")
                self.assertEqual(dialog.table.item(1, headers.index("LF min")).text(), "50.0")
                self.assertEqual(dialog.table.item(1, headers.index("Splitter dips")).text(), "2")
                self.assertEqual(dialog.table.item(4, 3).text(), "Clean laps")
                self.assertEqual(dialog.table.item(5, 3).text(), "All laps")
                self.assertIn("Best 0:29.500", dialog.status_label.text())
                self.assertEqual(dialog.windowTitle(), "Session Laps & Ride Height")
            finally:
                dialog.close()
                dialog.deleteLater()
                APP.processEvents()

    def test_dialog_explains_missing_telemetry(self):
        with tempfile.TemporaryDirectory() as directory:
            dialog = lap_review_ui.LapReviewDialog(telemetry_dir=directory)
            try:
                self.assertEqual(dialog.table.rowCount(), 0)
                self.assertIn("No telemetry files found", dialog.status_label.text())
            finally:
                dialog.close()
                dialog.deleteLater()
                APP.processEvents()


class ManagerLapReviewTests(unittest.TestCase):
    def test_manager_button_opens_lap_review_and_widgets_are_gone(self):
        import manager
        keys = {meta["key"] for meta in manager.WIDGET_DEFS}
        self.assertNotIn("ride_height", keys)
        self.assertNotIn("lap_times", keys)
        self.assertFalse(hasattr(manager, "RideHeight"))
        self.assertFalse(hasattr(manager, "LapTimes"))
        with tempfile.TemporaryDirectory() as directory, \
                patch.object(manager.core, "cfg", {"windows": {}}), patch.object(manager.core, "save_cfg"), \
                patch.object(lap_review_ui, "default_telemetry_dir", return_value=Path(directory)):
            write_ibt(Path(directory) / "porsche_test 2026-12-17 10-00-00.ibt", stint_rows())
            window = manager.ManagerWindow({}, {})
            try:
                buttons = [b for b in window.findChildren(QPushButton) if b.text() == "Session Laps && Ride Height"]
                self.assertEqual(len(buttons), 1)
                labels = [row._meta["label"] for row in window.centralWidget()._rows]
                self.assertNotIn("Ride Height", labels)
                self.assertNotIn("Lap Times", labels)
                buttons[0].click()
                dialog = window._lap_review_dialog
                self.assertIsNotNone(dialog)
                self.assertEqual(dialog.table.rowCount(), 6)
                window.open_lap_review()
                self.assertIs(window._lap_review_dialog, dialog)
                dialog.reject()
                APP.processEvents()
                self.assertIsNone(window._lap_review_dialog)
            finally:
                window.close()
                window.deleteLater()
                APP.processEvents()

    def test_old_config_with_removed_widget_keys_still_loads(self):
        import importlib.util
        import manager
        main_dir = Path(__file__).resolve().parents[1] / "main"
        core = manager.core
        if not hasattr(core, "load_cfg"):  # another test module installed a headless core stub
            spec = importlib.util.spec_from_file_location("core_for_config_test", main_dir / "core.py")
            core = importlib.util.module_from_spec(spec)
            spec.loader.exec_module(core)
        old = json.loads((main_dir / "factory-overlay.json").read_text(encoding="utf-8-sig"))
        old["windows"]["ride_height"] = {"x": 1, "y": 2, "width": 100, "height": 100, "enabled": True}
        old["windows"]["lap_times"] = {"x": 1, "y": 2, "width": 185, "height": 320, "enabled": True}
        old["ride_height_settings"] = {"save_at_finish": True}
        old["lap_times_settings"] = {"columns": [{"id": "lap", "label": "Lap #", "width": 40, "enabled": True}]}
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "overlay.json"
            path.write_text(json.dumps(old), encoding="utf-8")
            with patch.object(core, "CONFIG_FILE", str(path)):
                loaded = core.load_cfg()
            self.assertIn("relative", loaded["windows"])
            self.assertIn("ride_height", loaded["windows"])  # preserved, simply unused
            with patch.object(manager.core, "cfg", loaded), patch.object(manager.core, "save_cfg", create=True):
                window = manager.ManagerWindow({}, {})
                try:
                    keys = [row._meta["key"] for row in window.centralWidget()._rows]
                    self.assertNotIn("ride_height", keys)
                    self.assertNotIn("lap_times", keys)
                finally:
                    window.close()
                    window.deleteLater()
                    APP.processEvents()


if __name__ == "__main__":
    unittest.main()
