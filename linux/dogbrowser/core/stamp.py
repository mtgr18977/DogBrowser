"""Points in time as .NET ticks (100 ns since 0001-01-01 UTC).

The Windows and Mac versions write these in dog.db and in the sync files. Python's datetime
stops at microseconds, so a round trip through it would lose the last digit and two computers
would keep seeing "newer" copies of the same change. An int of ticks is exact.
"""

from __future__ import annotations

import re
import time
from datetime import UTC, date, datetime

UNIX_EPOCH_TICKS = 621_355_968_000_000_000
TICKS_PER_SECOND = 10_000_000
DAY = 86_400 * TICKS_PER_SECOND

_ISO = re.compile(
    r"^(\d{4})-(\d\d)-(\d\d)(?:[Tt ](\d\d):(\d\d)(?::(\d\d)(?:[.,](\d+))?)?)?"
    r"(?:([Zz])|([+-])(\d\d):?(\d\d)?)?$",
    re.ASCII,
)


def now() -> int:
    return UNIX_EPOCH_TICKS + time.time_ns() // 100


def to_iso(ticks: int) -> str:
    """The text .NET's "O" format gives for a UTC value: 2026-12-16T15:32:22.1234567+00:00."""
    seconds, fraction = divmod(ticks, TICKS_PER_SECOND)
    days, sec = divmod(seconds, 86_400)
    d = date.fromordinal(days + 1)
    return f"{d.year:04}-{d.month:02}-{d.day:02}T{sec // 3600:02}:{sec // 60 % 60:02}:{sec % 60:02}.{fraction:07}+00:00"


def parse(text: str | None) -> int | None:
    """ISO 8601 as .NET, JavaScript or Swift write it. No zone means UTC. None if it is not a date."""
    m = _ISO.match(text.strip()) if isinstance(text, str) else None
    if not m:
        return None
    y, mo, d, h, mi, s, frac, _z, sign, oh, om = m.groups()
    try:
        day = date(int(y), int(mo), int(d)).toordinal() - 1
    except ValueError:
        return None
    h, mi, s = int(h or 0), int(mi or 0), int(s or 0)
    if h > 23 or mi > 59 or s > 60:
        return None
    offset = (int(oh) * 3600 + int(om or 0) * 60) * (-1 if sign == "-" else 1) if sign else 0
    ticks = (day * 86_400 + h * 3600 + mi * 60 + s - offset) * TICKS_PER_SECOND + int((frac or "0")[:7].ljust(7, "0"))
    return ticks if ticks >= 0 else None


def to_local(ticks: int) -> datetime:
    return datetime.fromtimestamp((ticks - UNIX_EPOCH_TICKS) / TICKS_PER_SECOND, tz=UTC).astimezone()
