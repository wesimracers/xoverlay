"""Overlay Manager window listing recorded laps with per-lap ride height."""

from PyQt6.QtCore import Qt
from PyQt6.QtGui import QColor, QFont
from PyQt6.QtWidgets import (
    QComboBox, QDialog, QHBoxLayout, QHeaderView, QLabel, QPushButton,
    QTableWidget, QTableWidgetItem, QVBoxLayout,
)

from lap_review import (
    HEIGHT_CHANNELS, SPLITTER_CHANNEL, STAT_NAMES, default_telemetry_dir,
    format_lap_time, list_sessions, session_laps, session_summary,
)

TITLE = "Session Laps & Ride Height"
_FIXED_COLUMNS = ("Stint", "Lap", "Lap time", "Status")
_FASTEST = QColor(120, 220, 120)
_SUMMARY_BG = QColor(48, 48, 60)


def _mm(value):
    return "—" if value is None else f"{value * 1000:.1f}"


class LapReviewDialog(QDialog):
    """Pick a session and review every lap: time plus ride height min / max / avg."""

    def __init__(self, telemetry_dir=None, parent=None):
        super().__init__(parent)
        self.telemetry_dir = telemetry_dir or default_telemetry_dir()
        self.sessions = []
        self.laps = []
        self.channels = []
        self._cache = {}

        self.setWindowTitle(TITLE)
        self.setWindowFlag(Qt.WindowType.WindowStaysOnTopHint, True)
        self.resize(1320, 640)
        layout = QVBoxLayout(self)

        top = QHBoxLayout()
        top.addWidget(QLabel("Session:"))
        self.session_combo = QComboBox()
        self.session_combo.setMinimumWidth(520)
        self.session_combo.currentIndexChanged.connect(self._load_selected)
        top.addWidget(self.session_combo, 1)
        self.refresh_button = QPushButton("Refresh")
        self.refresh_button.clicked.connect(self.reload_sessions)
        top.addWidget(self.refresh_button)
        layout.addLayout(top)

        self.status_label = QLabel("")
        layout.addWidget(self.status_label)

        self.table = QTableWidget(0, 0, self)
        self.table.verticalHeader().setVisible(False)
        self.table.setEditTriggers(QTableWidget.EditTrigger.NoEditTriggers)
        self.table.setSelectionBehavior(QTableWidget.SelectionBehavior.SelectRows)
        self.table.setAlternatingRowColors(True)
        self.table.setStyleSheet(
            "QTableWidget { background: #1e1e1e; alternate-background-color: #2a2a2a; color: #e0e0e0;"
            " gridline-color: #3a3a3a; border: 1px solid #444; }"
            "QHeaderView::section { background: #333; color: #e8e8e8; padding: 3px 6px;"
            " border: 1px solid #444; font-weight: bold; }")
        layout.addWidget(self.table, 1)

        note = QLabel(
            "Ride height in mm from iRacing disk telemetry (.ibt), recorded automatically while you drive. "
            "Pit-road samples are excluded. Splitter dips = separate moments the splitter went below 0 mm.")
        note.setWordWrap(True)
        layout.addWidget(note)

        buttons = QHBoxLayout()
        buttons.addStretch()
        close_button = QPushButton("Close")
        close_button.clicked.connect(self.reject)
        buttons.addWidget(close_button)
        layout.addLayout(buttons)

        self.reload_sessions()

    # ── data ────────────────────────────────────────────────────────────────
    def reload_sessions(self):
        self._cache.clear()
        self.sessions = list_sessions(self.telemetry_dir)
        self.session_combo.blockSignals(True)
        self.session_combo.clear()
        for entry in self.sessions:
            self.session_combo.addItem(entry.label)
        self.session_combo.blockSignals(False)
        if not self.sessions:
            self.laps = []
            self._fill_table([])
            self.status_label.setText(
                f"No telemetry files found in {self.telemetry_dir}. "
                "Enable disk telemetry in iRacing (Alt+L, or irsdkAutoLogDisk=1 in app.ini).")
            return
        self.session_combo.setCurrentIndex(0)
        self._load_selected(0)

    def _load_selected(self, index=None):
        index = self.session_combo.currentIndex() if index is None else index
        if not 0 <= index < len(self.sessions):
            return
        entry = self.sessions[index]
        signature = []
        for path in entry.files:
            try:
                stat = path.stat()
                signature.append((str(path), stat.st_size, stat.st_mtime_ns))
            except OSError:
                signature.append((str(path), 0, 0))
        key = (entry.key, tuple(signature))
        laps = self._cache.get(key)
        if laps is None:
            laps = self._cache[key] = session_laps(entry)
        self.laps = laps
        self._fill_table(laps)
        timed = [lap.lap_time for lap in laps if lap.lap_time and not (lap.pit_start or lap.pit_end)]
        best = f" · Best {format_lap_time(min(timed))}" if timed else ""
        self.status_label.setText(f"{len(laps)} laps · {entry.track} · {entry.car} · {entry.session_type}{best}")

    # ── table ───────────────────────────────────────────────────────────────
    def _fill_table(self, laps):
        present = {channel for lap in laps for channel in lap.heights}
        self.channels = [(name, label) for name, label in HEIGHT_CHANNELS if name in present]
        show_dips = SPLITTER_CHANNEL in present
        headers = list(_FIXED_COLUMNS)
        for _name, label in self.channels:
            headers.extend(f"{label} {stat}" for stat in STAT_NAMES)
        if show_dips:
            headers.append("Splitter dips")
        self.table.clear()
        self.table.setColumnCount(len(headers))
        self.table.setHorizontalHeaderLabels(headers)

        clean = [lap for lap in laps if lap.complete and not (lap.pit_start or lap.pit_end)]
        summaries = []
        if clean:
            summaries.append(("Clean laps", session_summary(clean)))
        if laps:
            summaries.append(("All laps", session_summary(laps)))
        self.table.setRowCount(len(laps) + len(summaries))

        timed = [lap.lap_time for lap in clean if lap.lap_time]
        fastest = min(timed) if timed else None
        for row, lap in enumerate(laps):
            cells = [str(lap.stint), str(lap.lap), format_lap_time(lap.lap_time), lap.status]
            for name, _label in self.channels:
                stats = lap.stats(name)
                cells.extend(_mm(value) for value in (stats or (None, None, None)))
            if show_dips:
                cells.append("—" if lap.splitter_dips is None else str(lap.splitter_dips))
            for column, text in enumerate(cells):
                item = QTableWidgetItem(text)
                item.setTextAlignment(Qt.AlignmentFlag.AlignCenter)
                if column == 2 and fastest is not None and lap.lap_time == fastest and lap in clean:
                    item.setForeground(_FASTEST)
                self.table.setItem(row, column, item)

        bold = QFont(self.font())
        bold.setBold(True)
        for offset, (title, summary) in enumerate(summaries):
            row = len(laps) + offset
            cells = ["", "", "", title]
            for name, _label in self.channels:
                cells.extend(_mm(value) for value in (summary.get(name) or (None, None, None)))
            if show_dips:
                pool = clean if title == "Clean laps" else laps
                dips = [lap.splitter_dips for lap in pool if lap.splitter_dips is not None]
                cells.append(str(sum(dips)) if dips else "—")
            for column, text in enumerate(cells):
                item = QTableWidgetItem(text)
                item.setTextAlignment(Qt.AlignmentFlag.AlignCenter)
                item.setFont(bold)
                item.setBackground(_SUMMARY_BG)
                self.table.setItem(row, column, item)

        header = self.table.horizontalHeader()
        header.setSectionResizeMode(QHeaderView.ResizeMode.ResizeToContents)
        if laps:
            self.table.scrollToItem(self.table.item(max(0, len(laps) - 1), 0))
