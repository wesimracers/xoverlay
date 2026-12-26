"""RELATIVE must time each car with its own pace, not with the player's."""
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "main"))
from relative_timing import RelativeTiming

FAST, SLOW = 0, 1
LAPS = {FAST: 90.0, SLOW: 110.0}


def drivers(estimates=None):
    estimates = estimates or LAPS
    return {idx: {"CarPath": f"car{idx}", "CarClassID": idx + 1,
                  "CarClassEstLapTime": estimates[idx]} for idx in LAPS}


class MulticlassRelativeTests(unittest.TestCase):
    def run_race(self, engine, seconds, start=0.0, surfaces=(3, 3), step=0.1,
                 session="race", estimates=None):
        now = start
        while now < start + seconds:
            now = round(now + step, 6)
            positions = [(now / LAPS[idx] + 0.02 * (idx == SLOW)) % 1.0 for idx in LAPS]
            engine.update(FAST, drivers(estimates and estimates(now)), positions,
                          [-1.0, -1.0], list(surfaces), session_key=session,
                          session_time=now, track_length_m=5000, fallback_lap_time=90)
        return positions

    @staticmethod
    def distance(positions):
        return (positions[SLOW] - positions[FAST] + 0.5) % 1.0 - 0.5

    def expected(self, positions):
        distance = self.distance(positions)
        behind = FAST if distance > 0 else SLOW
        return distance * LAPS[behind]

    def test_interval_uses_pace_of_the_car_behind(self):
        engine = RelativeTiming(own_pace=True)
        seen = set()
        now = 0.0
        for _ in range(40):
            positions = self.run_race(engine, 25, now)
            now += 25
            if now < 250 or abs(self.distance(positions)) < 0.002:
                continue
            gap, debug = engine.gap(SLOW)
            self.assertEqual(debug["source"], "own_pace")
            self.assertAlmostEqual(gap, self.expected(positions), delta=0.02)
            seen.add(gap > 0)
        self.assertEqual(seen, {True, False})  # Checked both ahead and behind.

    def test_class_pace_covers_a_car_without_its_own_lap(self):
        engine = RelativeTiming(own_pace=True)
        self.run_race(engine, 250)
        engine._own_pace._curves.pop(SLOW)
        seconds, source = engine._own_pace.seconds(SLOW, 2, 0.5, 0.1)
        self.assertEqual(source, "class_pace")
        self.assertAlmostEqual(seconds, 11.0, delta=0.02)

    def test_changing_sdk_estimate_does_not_erase_measured_laps(self):
        engine = RelativeTiming(own_pace=True)
        self.run_race(engine, 300, estimates=lambda now: {FAST: 88 + now / 1e4, SLOW: 108 + now / 1e4})
        self.assertEqual(engine.gap(SLOW)[1]["source"], "own_pace")

    def test_pit_laps_are_not_learned(self):
        engine = RelativeTiming(own_pace=True)
        self.run_race(engine, 300, surfaces=(3, 2))
        self.assertNotIn(SLOW, engine._own_pace._curves)
        self.assertIn(FAST, engine._own_pace._curves)

    def test_tow_or_missed_data_never_completes_a_lap(self):
        engine = RelativeTiming(own_pace=True)
        for now, position in ((1, .10), (1.1, .60), (1.2, .99), (1.3, .001), (9, .5), (9.1, .999), (9.2, .01)):
            engine.update(FAST, drivers(), [position, .5], [-1, -1], [3, 3],
                          session_key="race", session_time=now, track_length_m=5000)
        self.assertEqual(engine._own_pace._curves, {})

    def test_new_session_and_clock_rewind_start_again(self):
        for change in ({"session": "next", "start": 300}, {"start": 0.0}):
            engine = RelativeTiming(own_pace=True)
            self.run_race(engine, 300)
            self.assertTrue(engine._own_pace._curves)
            self.run_race(engine, 1, **change)
            self.assertEqual(engine._own_pace._curves, {})

    def test_default_timing_used_by_standings_and_alert_is_unchanged(self):
        engine = RelativeTiming()
        self.run_race(engine, 300)
        self.assertIsNone(engine._own_pace)
        self.assertNotIn(engine.gap(SLOW)[1]["source"], ("own_pace", "class_pace"))


if __name__ == "__main__":
    unittest.main()
