"""LAPS must keep showing the projected total after an earlier session ended."""
import unittest

from headless_widgets import basic_data, core, render, set_data
from info import Info


class InfoLapTotalTests(unittest.TestCase):
    def setUp(self):
        self.widget = Info()
        self.addCleanup(self.widget.deleteLater)
        self.telemetry, self.session = basic_data()

    def laps(self, **changes):
        self.telemetry.update(changes)
        set_data(self.telemetry, self.session)
        render(self.widget)
        payload = self.widget._last_payload
        return payload["current_lap"], payload["expected_laps"]

    def test_checkered_lap_of_previous_session_is_forgotten(self):
        current, _ = self.laps(SessionState=5, CarIdxLapCompleted=[2, 2, 2])
        self.assertEqual((current, self.widget._checkered_finish_lap), (2, 3))
        current, expected = self.laps(SessionState=4, SessionTimeRemain=1000,
                                      CarIdxLapCompleted=[10, 10, 10])
        self.assertEqual(current, 10)
        self.assertGreater(expected, 18)

    def test_finished_race_still_shows_the_final_lap(self):
        self.laps(SessionState=5, CarIdxLapCompleted=[20, 20, 20])
        self.assertEqual(self.laps(SessionState=5, CarIdxLapCompleted=[21, 21, 21]), (21, 21))


if __name__ == "__main__":
    unittest.main()
