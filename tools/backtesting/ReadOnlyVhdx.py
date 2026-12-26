"""Read-only adapter for the pinned Dissect VHDX payload-boundary read defect.

The original read_sectors limits by a whole payload block without subtracting
the initial sector offset. Splitting at the BAT boundary preserves efficient
large reads without reading physically adjacent unrelated payload bytes.
"""
from dissect.hypervisor.disk.vhdx import VHDX


def read_payload_bounded(reader, sector, count, sectors_per_block, sector_size):
    if sector < 0 or count < 0 or sectors_per_block <= 0 or sector_size <= 0:
        raise ValueError("Invalid bounded VHDX sector request")
    parts = []
    while count:
        take = min(count, sectors_per_block - sector % sectors_per_block)
        part = reader(sector, take)
        if len(part) != take * sector_size:
            raise ValueError("Short physical VHDX sector read")
        parts.append(part)
        sector += take
        count -= take
    return b"".join(parts)


class BoundarySafeVHDX(VHDX):
    def __init__(self, source):
        if not hasattr(source, "writable") or source.writable():
            raise ValueError("An already-open read-only source handle is required")
        super().__init__(source)
        if self.parent is not None:
            raise ValueError("Differencing VHDX requires separately qualified parent-chain handling")

    def read_sectors(self, sector, count):
        return read_payload_bounded(super().read_sectors, sector, count,
                                    self._sectors_per_block, self.sector_size)
