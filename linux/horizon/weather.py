"""Weather data for Horizon.

Open-Meteo replaces WeatherKit (Apple-only): no API key, no account, free for
non-commercial use. The WMO code -> condition mapping below is the contract the
Windows port must mirror, so both platforms pick the same dome colour for the
same sky.
"""

from __future__ import annotations

import json
import threading
import urllib.parse
import urllib.request
from dataclasses import dataclass, field
from datetime import datetime

FORECAST_URL = "https://api.open-meteo.com/v1/forecast"
GEOCODE_URL = "https://geocoding-api.open-meteo.com/v1/search"
TIMEOUT = 15

# WMO weather interpretation codes -> condition keys in shared/design-tokens.json
_WMO = {
    0: "sunny", 1: "sunny", 2: "partly", 3: "cloudy",
    45: "fog", 48: "fog",
    51: "rain", 53: "rain", 55: "rain", 56: "rain", 57: "rain",
    61: "rain", 63: "rain", 65: "rain", 66: "rain", 67: "rain",
    71: "snow", 73: "snow", 75: "snow", 77: "snow",
    80: "rain", 81: "rain", 82: "rain",
    85: "snow", 86: "snow",
    95: "storm", 96: "storm", 99: "storm",
}


def condition_for(code: int) -> str:
    return _WMO.get(int(code), "cloudy")


@dataclass
class Day:
    date: datetime
    condition: str
    high_c: float
    low_c: float
    rain_chance: int = 0
    precipitation_mm: float = 0.0
    wind_kmh: float = 0.0
    uv_index: float = 0.0
    sunrise: datetime | None = None
    sunset: datetime | None = None

    @property
    def short_label(self) -> str:
        """'Mon 3' — weekday plus day-of-month, as in the reference design."""
        return f"{self.date.strftime('%a')} {self.date.day}"


@dataclass
class Hour:
    time: datetime
    temp_c: float
    rain_chance: int
    condition: str


@dataclass
class Forecast:
    place: str
    current_c: float
    current_condition: str
    feels_like_c: float = 0.0
    humidity: int = 0
    wind_kmh: float = 0.0
    wind_direction: int = 0
    days: list[Day] = field(default_factory=list)
    hours: list[Hour] = field(default_factory=list)

    @property
    def wind_arrow(self) -> str:
        """Compass arrow for the direction the wind is blowing toward."""
        points = "↓↙←↖↑↗→↘"
        return points[round(self.wind_direction / 45) % 8]


def _get_json(url: str, params: dict) -> dict:
    query = urllib.parse.urlencode(params)
    request = urllib.request.Request(
        f"{url}?{query}", headers={"User-Agent": "Horizon/0.1 (+hobby weather widget)"}
    )
    with urllib.request.urlopen(request, timeout=TIMEOUT) as response:
        return json.load(response)


def geocode(city: str) -> tuple[float, float, str]:
    data = _get_json(GEOCODE_URL, {"name": city, "count": 1, "language": "en", "format": "json"})
    results = data.get("results")
    if not results:
        raise LookupError(f"no such place: {city!r}")
    hit = results[0]
    return hit["latitude"], hit["longitude"], hit["name"]


def search_places(query: str, limit: int = 6) -> list[dict]:
    """Type-ahead search for the settings window."""
    data = _get_json(GEOCODE_URL, {"name": query, "count": limit, "language": "en",
                                   "format": "json"})
    places = []
    for hit in data.get("results", []):
        detail = ", ".join(
            part for part in (hit.get("admin1"), hit.get("country")) if part
        )
        places.append({
            "name": hit["name"],
            "detail": detail,
            "latitude": hit["latitude"],
            "longitude": hit["longitude"],
        })
    return places


def fetch(latitude: float, longitude: float, place: str) -> Forecast:
    data = _get_json(
        FORECAST_URL,
        {
            "latitude": latitude,
            "longitude": longitude,
            "current": ("temperature_2m,weather_code,apparent_temperature,"
                        "relative_humidity_2m,wind_speed_10m,wind_direction_10m"),
            "daily": ("weather_code,temperature_2m_max,temperature_2m_min,"
                      "precipitation_probability_max,precipitation_sum,"
                      "wind_speed_10m_max,uv_index_max,sunrise,sunset"),
            "hourly": "temperature_2m,precipitation_probability,weather_code",
            "timezone": "auto",
            "forecast_days": 7,
        },
    )
    current = data["current"]
    daily = data["daily"]

    def column(name, index, default=0):
        values = daily.get(name)
        if not values or values[index] is None:
            return default
        return values[index]

    days = []
    for i in range(len(daily["time"])):
        sunrise = column("sunrise", i, None)
        sunset = column("sunset", i, None)
        days.append(Day(
            date=datetime.fromisoformat(daily["time"][i]),
            condition=condition_for(daily["weather_code"][i]),
            high_c=daily["temperature_2m_max"][i],
            low_c=daily["temperature_2m_min"][i],
            rain_chance=int(column("precipitation_probability_max", i)),
            precipitation_mm=float(column("precipitation_sum", i)),
            wind_kmh=float(column("wind_speed_10m_max", i)),
            uv_index=float(column("uv_index_max", i)),
            sunrise=datetime.fromisoformat(sunrise) if sunrise else None,
            sunset=datetime.fromisoformat(sunset) if sunset else None,
        ))

    hours = _next_hours(data.get("hourly", {}), current.get("time"))

    return Forecast(
        place=place,
        current_c=current["temperature_2m"],
        current_condition=condition_for(current["weather_code"]),
        feels_like_c=current.get("apparent_temperature", current["temperature_2m"]),
        humidity=int(current.get("relative_humidity_2m", 0)),
        wind_kmh=float(current.get("wind_speed_10m", 0)),
        wind_direction=int(current.get("wind_direction_10m", 0)),
        days=days,
        hours=hours,
    )


def _next_hours(hourly: dict, current_time: str | None, count: int = 24) -> list[Hour]:
    """The next `count` hours starting from now, not from midnight."""
    times = hourly.get("time") or []
    if not times:
        return []

    start = 0
    if current_time:
        # hourly stamps are on the hour; the current stamp may be :15, :30...
        prefix = current_time[:13]
        for index, stamp in enumerate(times):
            if stamp[:13] >= prefix:
                start = index
                break

    temps = hourly.get("temperature_2m") or []
    chances = hourly.get("precipitation_probability") or []
    codes = hourly.get("weather_code") or []

    hours = []
    for index in range(start, min(start + count, len(times))):
        if index >= len(temps) or temps[index] is None:
            continue
        chance = chances[index] if index < len(chances) and chances[index] is not None else 0
        code = codes[index] if index < len(codes) and codes[index] is not None else 3
        hours.append(Hour(
            time=datetime.fromisoformat(times[index]),
            temp_c=float(temps[index]),
            rain_chance=int(chance),
            condition=condition_for(code),
        ))
    return hours


def fetch_async(on_done, on_error, city: str | None = None,
                latitude: float | None = None, longitude: float | None = None,
                place: str | None = None) -> None:
    """Fetch off the UI thread.

    Coordinates win when we have them (a search hit or a GeoClue fix); otherwise
    the city name is geocoded first. Callbacks run on the worker thread, so the
    caller hops back via GLib.idle_add.
    """

    def work():
        try:
            if latitude is not None and longitude is not None:
                on_done(fetch(latitude, longitude, place or city or "Current location"))
            else:
                lat, lon, name = geocode(city)
                on_done(fetch(lat, lon, name))
        except Exception as error:  # network, DNS, bad city - all non-fatal
            on_error(error)

    threading.Thread(target=work, daemon=True, name="horizon-fetch").start()


def to_display(celsius: float, units: str) -> int:
    return round(celsius * 9 / 5 + 32) if units == "F" else round(celsius)
