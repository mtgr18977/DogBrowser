"""Themes, accents and reading-mode colors: the same palette as on Windows and Mac."""

from __future__ import annotations

from dataclasses import dataclass

ACCENTS = {  # id: (name, on light, on dark)
    "caramelo": ("Caramelo", "#A35A22", "#E7A465"),
    "oceano": ("Oceano", "#2463C7", "#7DAEF5"),
    "floresta": ("Floresta", "#23754F", "#6CCB9C"),
    "lavanda": ("Lavanda", "#6C4BC0", "#B39AF0"),
    "cereja": ("Cereja", "#B83A52", "#F28AA0"),
    "grafite": ("Grafite", "#4E5563", "#AEB5C2"),
}
DEFAULT_ACCENT = "caramelo"
THEMES = {"system": "Sistema", "light": "Claro", "dark": "Escuro"}


@dataclass(frozen=True)
class Palette:
    dark: bool
    window: str
    page: str
    text: str
    muted: str
    field: str
    divider: str
    hover: str
    accent: str = ""
    selected: str = ""


_LIGHT = Palette(False, "#EFF1F4", "#FFFFFF", "#1B1B1A", "#62625E", "#FFFFFF", "#E2E2DE", "#E6E7EA")
_DARK = Palette(True, "#202024", "#151517", "#EDEDEB", "#A1A19C", "#2A2A2E", "#313135", "#2A2A2E")


def _rgb(color: str) -> tuple[int, int, int]:
    return int(color[1:3], 16), int(color[3:5], 16), int(color[5:7], 16)


def mix(color: str, background: str, alpha: float) -> str:
    """color laid over background at the given opacity."""
    return "#" + "".join(
        f"{int(a * alpha + b * (1 - alpha) + 0.5):02X}" for a, b in zip(_rgb(color), _rgb(background), strict=True)
    )


def contrast(a: str, b: str) -> float:
    """WCAG contrast ratio, from 1 to 21."""

    def luminance(color: str) -> float:
        ch = [c / 255 for c in _rgb(color)]
        ch = [c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4 for c in ch]
        return 0.2126 * ch[0] + 0.7152 * ch[1] + 0.0722 * ch[2]

    lo, hi = sorted((luminance(a), luminance(b)))
    return (hi + 0.05) / (lo + 0.05)


def palette(dark: bool, accent_id: str | None) -> Palette:
    base = _DARK if dark else _LIGHT
    accent = ACCENTS.get((accent_id or "").lower(), ACCENTS[DEFAULT_ACCENT])[2 if dark else 1]
    selected = mix(accent, base.window, 0.17 if dark else 0.11)
    return Palette(**{**base.__dict__, "accent": accent, "selected": selected})


# ---- reading mode ----

READER_CHOICES = {
    "theme": ("auto", "light", "sepia", "dark"),
    "font": ("serif", "sans"),
    "width": ("narrow", "medium", "wide"),
}
READER_DEFAULTS = {"theme": "auto", "font": "serif", "width": "medium"}
READER_MIN_SIZE, READER_MAX_SIZE, READER_DEFAULT_SIZE = 14, 32, 20
_LINE_CH = {"narrow": 56, "medium": 68, "wide": 84}
_READER_COLORS = {
    "light": ("#FFFFFF", "#1B1B1A", "#62625E", "#E2E2DE", "#F4F4F2"),
    "sepia": ("#F5EDDC", "#3A2E22", "#6B5A45", "#E2D6BE", "#EDE2CB"),
    "dark": ("#151517", "#E4E4E1", "#A1A19C", "#313135", "#202024"),
}


def reader_prefs(values: dict) -> dict:
    """The four choices with anything unknown replaced by the default."""
    prefs = {}
    for name, choices in READER_CHOICES.items():
        value = str(values.get(name) or "").lower()
        prefs[name] = value if value in choices else READER_DEFAULTS[name]
    try:
        size = int(values.get("size"))
    except (TypeError, ValueError):
        size = READER_DEFAULT_SIZE
    prefs["size"] = max(READER_MIN_SIZE, min(size, READER_MAX_SIZE))
    return prefs


def reader_config(prefs: dict, app_dark: bool, accent_id: str | None) -> dict:
    """What reader.js expects (see Reader/reader.js in the Windows app)."""

    def colors(theme: str) -> dict:
        if theme == "auto":
            theme = "dark" if app_dark else "light"
        dark = theme == "dark"
        bg, text, muted, divider, surface = _READER_COLORS[theme]
        accent = link = palette(dark, accent_id).accent
        alpha = 0.05
        while contrast(link, bg) < 4.5 and alpha <= 1:
            link = mix("#FFFFFF" if dark else "#000000", accent, alpha)
            alpha += 0.05
        return {
            "dark": dark,
            "bg": bg,
            "text": text,
            "muted": muted,
            "link": link,
            "divider": divider,
            "surface": surface,
        }

    return {
        "prefs": prefs,
        "colors": {t: colors(t) for t in READER_CHOICES["theme"]},
        "lineCh": _LINE_CH,
        "minSize": READER_MIN_SIZE,
        "maxSize": READER_MAX_SIZE,
    }
