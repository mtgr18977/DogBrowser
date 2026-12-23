"""Finds the Widevine module (DRM, for Netflix and Spotify) that another browser already installed.

Widevine belongs to Google and may not be redistributed, so Dog neither ships nor downloads it.
Qt WebEngine looks for it too, but in fewer places, and takes the first one instead of the newest:
services refuse modules that are too old.
"""

from __future__ import annotations

import json
import re
from dataclasses import dataclass
from pathlib import Path

LIBRARY = "libwidevinecdm.so"
_IN_CHROMIUM = f"_platform_specific/linux_x64/{LIBRARY}"

# Folders with a WidevineCdm inside: what each browser downloads, then what the packages install.
_CHROMIUM_PROFILES = (
    "google-chrome",
    "google-chrome-beta",
    "chromium",
    "BraveSoftware/Brave-Browser",
    "BraveSoftware/Brave-Origin",
    "vivaldi",
    "microsoft-edge",
)
_CHROMIUM_SYSTEM = (
    "opt/google/chrome",
    "opt/google/chrome-beta",
    "usr/lib/chromium",
    "opt/microsoft/msedge",
    "opt/vivaldi",
)
# Firefox and its relatives keep one copy per profile.
_FIREFOX = (".mozilla/firefox", ".config/mozilla/firefox", ".zen", ".config/zen", ".librewolf")

# Sites that do not play without it. Only used to explain why, never to block.
_SITES = (
    "netflix.com",
    "open.spotify.com",
    "primevideo.com",
    "disneyplus.com",
    "hbomax.com",
    "max.com",
    "globoplay.globo.com",
    "tv.apple.com",
    "listen.tidal.com",
    "deezer.com",
)


@dataclass(frozen=True)
class Module:
    path: Path
    version: str  # "" if the manifest does not say


def needs_widevine(host: str | None) -> bool:
    return bool(host) and any(host == s or host.endswith("." + s) for s in _SITES)


def _version(library: Path) -> str:
    """From the manifest beside the library (Firefox) or at the top of WidevineCdm (Chromium)."""
    for folder in (library.parent, *library.parents[1:3]):
        try:
            version = json.loads((folder / "manifest.json").read_text("utf-8")).get("version")
        except (OSError, ValueError, AttributeError):
            continue
        if isinstance(version, str) and re.fullmatch(r"\d+(\.\d+)*", version):
            return version
    return ""


def _candidates(home: Path, root: Path):
    folders = [home / ".config" / p / "WidevineCdm" for p in _CHROMIUM_PROFILES]
    folders += [root / p / "WidevineCdm" for p in _CHROMIUM_SYSTEM]
    for folder in folders:
        yield folder / _IN_CHROMIUM
        yield from folder.glob("*/" + _IN_CHROMIUM)
    yield root / "usr/lib/chromium" / LIBRARY
    for folder in _FIREFOX:
        yield from (home / folder).glob(f"*/gmp-widevinecdm/*/{LIBRARY}")


def find(home: Path, root: Path = Path("/")) -> Module | None:
    """The newest module on this computer."""
    found = []
    for path in _candidates(home, root):
        try:
            if path.is_file():
                found.append(Module(path, _version(path)))
        except OSError:
            continue
    return max(found, key=lambda m: [int(n) for n in m.version.split(".") if n], default=None)


def with_flag(flags: str, module: Module | None) -> str:
    """Chromium's flags plus the module, unless the user already chose one."""
    if module is None or "--widevine-path" in flags:
        return flags
    flag = f"--widevine-path={module.path}"
    return f'{flags} "{flag}"'.strip() if " " in flag else f"{flags} {flag}".strip()
