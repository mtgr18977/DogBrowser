"""Bookmarks from Chromium browsers and from the HTML file every browser exports, copied into the tree."""

from __future__ import annotations

import html
import json
import re
from dataclasses import dataclass, field
from pathlib import Path

from .trails import Node, TrailStore
from .urls import is_web

# Folders under ~/.config.
_BROWSERS = (
    ("Chromium", "chromium"),
    ("Google Chrome", "google-chrome"),
    ("Brave", "BraveSoftware/Brave-Browser"),
    ("Microsoft Edge", "microsoft-edge"),
    ("Vivaldi", "vivaldi"),
)
_ROOTS = (("bookmark_bar", "Barra de favoritos"), ("other", "Outros favoritos"), ("synced", "Favoritos do celular"))
_HTML_TOKEN = re.compile(
    r'<DT>\s*<H3[^>]*>(?P<folder>.*?)</H3>|<A\s[^>]*?HREF="(?P<href>[^"]*)"[^>]*>(?P<title>.*?)</A>'
    r"|(?P<open><DL[^>]*>)|(?P<close></DL>)",
    re.IGNORECASE | re.DOTALL,
)


@dataclass
class Bookmark:
    title: str
    url: str | None = None  # None for a folder
    children: list[Bookmark] = field(default_factory=list)

    @property
    def links(self) -> int:
        return 1 if self.url else sum(c.links for c in self.children)


@dataclass(frozen=True)
class Source:
    """A browser profile on this computer that has bookmarks."""

    browser: str
    profile: str
    path: Path


def find_sources(config_dir: Path) -> list[Source]:
    found = []
    for browser, folder in _BROWSERS:
        root = config_dir / folder
        names = _profile_names(root / "Local State")
        profiles = [root / "Default", *sorted(root.glob("Profile *"))]
        found += [
            Source(browser, names.get(p.name) or p.name, p / "Bookmarks")
            for p in profiles
            if (p / "Bookmarks").is_file()
        ]
    return found


def _profile_names(local_state: Path) -> dict[str, str]:
    try:
        profiles = json.loads(local_state.read_text("utf-8"))["profile"]["info_cache"]
        return {folder: str(p.get("name") or "") for folder, p in profiles.items()}
    except (OSError, ValueError, KeyError, TypeError, AttributeError):
        return {}  # the folder names will do


def parse_file(path: Path) -> list[Bookmark]:
    """Raises OSError if the file cannot be read and ValueError if it is not a bookmarks file."""
    text = path.read_text("utf-8-sig", errors="replace")
    return parse_chromium(text) if text.lstrip().startswith("{") else parse_html(text)


def parse_chromium(text: str) -> list[Bookmark]:
    """The top folders (bar, other, mobile) that have something in them."""
    try:
        roots = json.loads(text)["roots"]
        folders = [Bookmark(title, children=_chromium_children(roots.get(key) or {})) for key, title in _ROOTS]
    except (KeyError, TypeError, AttributeError, RecursionError) as e:
        raise ValueError("o arquivo não é de favoritos") from e
    return [f for f in folders if f.children]


def _chromium_children(folder: dict) -> list[Bookmark]:
    items = []
    for node in folder.get("children") or []:
        title = str(node.get("name") or "")
        if node.get("type") == "url":
            if is_web(node.get("url")):
                items.append(Bookmark(title, node["url"]))
        elif children := _chromium_children(node):
            items.append(Bookmark(title, children=children))
    return items


def parse_html(text: str) -> list[Bookmark]:
    """The Netscape format that Chrome, Firefox and Safari export."""
    current: list[Bookmark] = []
    stack: list[tuple[str, list[Bookmark]]] = []
    folder = ""
    for m in _HTML_TOKEN.finditer(text):
        if m["folder"] is not None:
            folder = _plain(m["folder"])
        elif m["href"] is not None:
            url = html.unescape(m["href"])
            if is_web(url):
                current.append(Bookmark(_plain(m["title"]), url))
        elif m["open"]:
            stack.append((folder, current))
            current, folder = [], ""
        elif stack:
            items = current
            title, current = stack.pop()
            if not stack and not title:  # the outermost list is the file itself
                current += items
            elif items:
                current.append(Bookmark(title, children=items))
    while stack:  # a file cut short
        items = current
        title, current = stack.pop()
        current += [Bookmark(title, children=items)] if title and items else items
    return current


def _plain(text: str) -> str:
    return html.unescape(re.sub(r"<[^>]+>", "", text)).strip()


def add_to_tree(trails: TrailStore, bookmarks: list[Bookmark], title: str) -> Node | None:
    """A new farejada with the same folders, or None if there is nothing to add."""
    if not sum(b.links for b in bookmarks):
        return None
    head = trails.create_trailhead(title)
    if len(bookmarks) == 1 and not bookmarks[0].url:  # only the bookmarks bar: no extra level
        bookmarks = bookmarks[0].children
    _add(trails, head.id, bookmarks)
    return head


def _add(trails: TrailStore, parent_id: int, items: list[Bookmark]) -> None:
    for b in items:
        if b.url:
            trails.add_child(parent_id, b.url, b.title)
        elif b.links:
            _add(trails, trails.create_folder(b.title or "Pasta", parent_id).id, b.children)
