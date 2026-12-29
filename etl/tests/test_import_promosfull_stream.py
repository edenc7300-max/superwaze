import sys
import unittest
from pathlib import Path


ETL_DIR = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ETL_DIR))

from import_promosfull_stream import iter_promos  # noqa: E402


class ClubIdPromotionParsingTests(unittest.TestCase):
    def test_club_id_controls_member_only_flag(self):
        fixture = Path(__file__).parent / "fixtures" / "promos_club_id.xml"

        with fixture.open("rb") as xml_file:
            rows = list(iter_promos(xml_file))

        member_only_by_barcode = {row[0]: row[10] for row in rows}

        self.assertFalse(member_only_by_barcode["7290000000001"])
        self.assertFalse(member_only_by_barcode["7290000000002"])
        self.assertFalse(member_only_by_barcode["7290000000003"])
        self.assertTrue(member_only_by_barcode["7290000000004"])


if __name__ == "__main__":
    unittest.main()
