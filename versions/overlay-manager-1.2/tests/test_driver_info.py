import unittest

from driver_info import drivers_from_session_text, extract_session_section, recover_driver_info


class DriverInfoRecoveryTests(unittest.TestCase):
    def test_broken_driver_document_still_returns_both_cars(self):
        blob = (
            b"---\nWeekendInfo:\n Encoding: UTF8\n Track: x\n\n"
            b"DriverInfo:\n DriverCarIdx: 1\n Drivers:\n"
            b" - CarIdx: 4\n   UserName: \"Ann: Leader\"\n   CarNumber: \"02\"\n"
            b"   CarClassID: 9\n   CarIsPaceCar: 0\n"
            b"   Oops: [broken\n"
            b" - CarIdx: 8\n   UserName: Bob\n   CarClassID: 9\n   CarIsPaceCar: 1\n"
            b"\nSessionInfo:\n Sessions:\n"
        )
        text = extract_session_section(blob, 0, len(blob), "DriverInfo")
        self.assertIn("Drivers:", text)
        self.assertNotIn("SessionInfo:", text)
        drivers = drivers_from_session_text(text)
        self.assertEqual([d["CarIdx"] for d in drivers], [4, 8])
        self.assertEqual(drivers[0]["UserName"], "Ann: Leader")
        self.assertEqual(drivers[0]["CarNumber"], "02")
        self.assertEqual(drivers[0]["CarIsPaceCar"], 0)
        self.assertFalse(drivers[0]["CarIsPaceCar"])
        self.assertEqual(drivers[1]["CarIsPaceCar"], 1)

        kept = recover_driver_info({"Drivers": [{"CarIdx": 1}]}, "ignored")
        self.assertEqual(kept["Drivers"][0]["CarIdx"], 1)
        recovered = recover_driver_info({"DriverCarIdx": 3, "Drivers": []}, text)
        self.assertEqual(recovered["DriverCarIdx"], 3)
        self.assertEqual([d["CarIdx"] for d in recovered["Drivers"]], [4, 8])


if __name__ == "__main__":
    unittest.main()
