"""Aurora probability, from NOAA's Space Weather Prediction Center.

Two free public feeds, no key:
  * OVATION - a 1-degree grid of aurora probability for the next ~30 minutes
  * planetary K-index - global geomagnetic activity, the number aurora chasers
    actually quote

The OVATION payload is about 900 KB, so it is only fetched where aurora is
plausible at all (roughly above 45 degrees) and only on the normal refresh.
"""

from __future__ import annotations

import json
import urllib.request
from dataclasses import dataclass
from datetime import datetime

OVATION_URL = "https://services.swpc.noaa.gov/json/ovation_aurora_latest.json"
KP_URL = "https://services.swpc.noaa.gov/products/noaa-planetary-k-index.json"
TIMEOUT = 25
MIN_LATITUDE = 45.0


@dataclass
class Aurora:
    probability: int          # % chance of visible aurora at this location
    kp: float                 # planetary K-index, 0-9
    observed_at: datetime | None = None

    @property
    def verdict(self) -> str:
        if self.probability >= 50 or self.kp >= 7:
            return "Strong"
        if self.probability >= 20 or self.kp >= 5:
            return "Likely"
        if self.probability >= 5 or self.kp >= 4:
            return "Possible"
        return "Unlikely"

    @property
    def level(self) -> float:
        """0-1, for the strength bar. Blends the local probability with global
        activity so a quiet local cell under a big storm still reads as active."""
        return max(min(self.probability / 60.0, 1.0), min(self.kp / 9.0, 1.0) * 0.75)


def relevant(latitude: float) -> bool:
    return abs(latitude) >= MIN_LATITUDE


def _get(url: str):
    request = urllib.request.Request(
        url, headers={"User-Agent": "Horizon/0.1 (hobby weather widget)"})
    with urllib.request.urlopen(request, timeout=TIMEOUT) as response:
        return json.load(response)


def _kp_now() -> float:
    rows = _get(KP_URL)
    for row in reversed(rows):
        value = row.get("Kp") if isinstance(row, dict) else None
        if value is not None:
            return float(value)
    return 0.0


def _probability_at(latitude: float, longitude: float) -> tuple[int, datetime | None]:
    data = _get(OVATION_URL)
    target_lon = round(longitude % 360)
    target_lat = round(latitude)

    best = 0
    # The grid is a flat list of [lon, lat, value]; take the strongest cell in a
    # small neighbourhood, since aurora sits in a band and the edge of it a
    # degree away still means it is worth looking up.
    for cell_lon, cell_lat, value in data.get("coordinates", []):
        if abs(cell_lat - target_lat) <= 1 and abs(cell_lon - target_lon) <= 2:
            best = max(best, int(value))

    stamp = data.get("Observation Time")
    observed = None
    if stamp:
        try:
            observed = datetime.fromisoformat(stamp.replace("Z", "+00:00"))
        except ValueError:
            observed = None
    return best, observed


def fetch(latitude: float, longitude: float) -> Aurora | None:
    """Returns None where aurora is not a plausible sight, or on any failure -
    this is a nice-to-have panel, never a reason to fail a refresh."""
    if not relevant(latitude):
        return None
    try:
        kp = _kp_now()
    except Exception:
        kp = 0.0
    try:
        probability, observed = _probability_at(latitude, longitude)
    except Exception:
        return None
    return Aurora(probability=probability, kp=kp, observed_at=observed)
