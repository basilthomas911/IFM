import io
import unittest
from ReadOnlyVhdx import BoundarySafeVHDX, read_payload_bounded


class PayloadBoundaryTests(unittest.TestCase):
    def test_noncontiguous_payload_mapping_and_all_caller_chunk_sizes(self):
        sector_size, sectors_per_block = 4, 8
        physical = bytearray(b"?" * 320)
        mapping = [2, 7, 4]
        expected = b"".join(bytes([65 + sector]) * sector_size for sector in range(24))
        for block, destination in enumerate(mapping):
            begin = destination * sectors_per_block * sector_size
            physical[begin:begin + 32] = expected[block * 32:(block + 1) * 32]
        def defective_read(sector, count):
            parts = []
            while count:
                take = min(count, sectors_per_block)  # Pinned upstream defect.
                block, within = divmod(sector, sectors_per_block)
                begin = (mapping[block] * sectors_per_block + within) * sector_size
                parts.append(bytes(physical[begin:begin + take * sector_size]))
                sector += take
                count -= take
            return b"".join(parts)
        self.assertNotEqual(expected[6 * 4:11 * 4], defective_read(6, 5))
        for chunk in [1, 2, 3, 8, 11, 24]:
            actual = b"".join(read_payload_bounded(defective_read, start, min(chunk, 24 - start),
                                                 sectors_per_block, sector_size)
                              for start in range(0, 24, chunk))
            self.assertEqual(expected, actual)

    def test_short_physical_read_fails(self):
        with self.assertRaises(ValueError):
            read_payload_bounded(lambda sector, count: b"", 1, 3, 8, 512)

    def test_source_must_already_be_read_only(self):
        with self.assertRaises(ValueError):
            BoundarySafeVHDX(io.BytesIO())


if __name__ == "__main__":
    unittest.main()
