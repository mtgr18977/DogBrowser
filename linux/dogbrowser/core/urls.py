"""Addresses: what is safe to open, when two are the same page, and what the user meant by typing one."""

from __future__ import annotations

import os
import re
from pathlib import Path
from urllib.parse import quote, urlsplit

TRACKING_PARAMS = {
    "fbclid", "gclid", "dclid", "gbraid", "wbraid", "msclkid", "mc_cid", "mc_eid",
    "igshid", "yclid", "_hsenc", "_hsmi", "ref_src", "si",
}  # fmt: skip
DEFAULT_SEARCH_TEMPLATE = "https://duckduckgo.com/?q={0}"
PAGE_EXTENSIONS = (".htm", ".html", ".shtml", ".xht", ".xhtml")

_HOST = re.compile(
    r"^([^\W_][\w-]*\.)+[^\W\d_]{2,}(:\d+)?([/?#].*)?$|^\d{1,3}(\.\d{1,3}){3}(:\d+)?([/?#].*)?$", re.IGNORECASE
)
_LOCALHOST = re.compile(r"^(localhost|127\.0\.0\.1)(:\d+)?([/?#].*)?$", re.IGNORECASE)
_INTERNAL_SCHEMES = {
    "http", "https", "file", "javascript", "vbscript", "data", "blob", "about", "chrome", "devtools", "qrc",
    "view-source", "filesystem", "ws", "wss",
}  # fmt: skip


def _split(url: str | None):
    """urlsplit that returns None for text it rejects (bad port, broken IPv6)."""
    try:
        parts = urlsplit((url or "").strip())
        _ = parts.port
        return parts
    except ValueError:
        return None


def is_web(url: str | None) -> bool:
    """An absolute http(s) address with a host. Pages, sync and imports may only open these."""
    p = _split(url)
    return p is not None and p.scheme in ("http", "https") and bool(p.hostname)


def is_web_or_blank(url: str | None) -> bool:
    return is_web(url) or (url or "").strip().lower().startswith("about:blank")


def web_or_none(url: str | None) -> str | None:
    return url if is_web_or_blank(url) else None


def is_external_app(url: str | None) -> bool:
    """mailto:, zoommtg:, msteams:... another app opens it, after asking the user."""
    p = _split(url)
    return p is not None and len(p.scheme) > 1 and p.scheme not in _INTERNAL_SCHEMES


def is_valid_search_template(template: str | None) -> bool:
    return bool(template) and "{0}" in template and is_web(template.replace("{0}", "dog"))


def normalize(url: str | None) -> str | None:
    """The key that finds a page already open: no scheme, www, fragment or tracking parameters."""
    if not is_web(url):
        return None
    p = _split(url)
    host = p.hostname.removeprefix("www.")
    path = p.path.rstrip("/") or "/"
    port = "" if p.port in (None, 80 if p.scheme == "http" else 443) else f":{p.port}"
    kept = []
    for pair in p.query.split("&"):
        name = pair.split("=", 1)[0].lower()
        if pair and not name.startswith("utm_") and name not in TRACKING_PARAMS:
            kept.append(pair)
    return f"{host}{port}{path}{'?' + '&'.join(kept) if kept else ''}"


def same_page(a: str | None, b: str | None) -> bool:
    key = normalize(a)
    return key is not None and key == normalize(b)


def host_of(url: str | None) -> str | None:
    """The host used for site rules: lower case, no "www."."""
    p = _split(url)
    return (p.hostname or "").removeprefix("www.") or None if p else None


def from_typed(text: str, search_template: str | None = None) -> str:
    """The text itself if it is an address, https:// + text if it looks like a host, otherwise a search."""
    text = text.strip()
    if not text:
        return "about:blank"
    if " " not in text:
        if text.lower().startswith(("http://", "https://", "file://", "about:")):
            return text
        if _LOCALHOST.match(text):
            return "http://" + text
        if _HOST.match(text):
            return "https://" + text
    template = search_template if is_valid_search_template(search_template) else DEFAULT_SEARCH_TEMPLATE
    return template.replace("{0}", quote(text, safe="-._~"))


def from_args(args: list[str]) -> str | None:
    """The address another app (or the shell) asked Dog to open: a web link or a local page."""
    for raw in args:
        a = raw.strip()
        if is_web(a):
            return a
        path = a.removeprefix("file://") if a.startswith("file:///") else a
        if path.lower().endswith(PAGE_EXTENSIONS):
            if a.startswith("file:///"):
                return a
            if os.path.isfile(path):
                return Path(path).resolve().as_uri()
    return None
