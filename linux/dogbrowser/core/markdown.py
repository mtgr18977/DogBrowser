"""A part of the tree as a nested Markdown list, and back. The same format as Windows."""

from __future__ import annotations

import re

from .trails import Node, TrailStore
from .urls import is_web

_ITEM = re.compile(r"^([ \t]*)(?:[-*+]|\d+[.)])\s+(?:\[[ xX]\]\s+)?(.+)$")
_LINK = re.compile(r"^\[((?:\\.|[^\]\\])*)\]\(<?([^)\s>]+)>?\)")


def export(trails: TrailStore, node: Node, depth: int = 0) -> str:
    title = node.display_title.replace("[", "\\[").replace("]", "\\]")
    url = (node.url or "").replace(")", "%29").replace(" ", "%20")
    line = "  " * depth + (f"- [{title}]({url})\n" if url else f"- {title}\n")
    return line + "".join(export(trails, child, depth + 1) for child in trails.children(node.id))


def add_to_tree(trails: TrailStore, text: str, title: str) -> Node | None:
    """A new farejada from a list: items with a link become pages, the others folders. None without a list."""
    items = [m.groups() for m in map(_ITEM.match, text.splitlines()) if m]
    if not items:
        return None
    head = trails.create_trailhead(title)
    path: list[tuple[int, int]] = []  # indent and node id, from the top to the last item
    for space, content in items:
        indent, content = len(space.expandtabs(4)), content.strip()
        while path and path[-1][0] >= indent:
            path.pop()
        parent = path[-1][1] if path else head.id
        link = _LINK.match(content)
        name = _unescape(link[1] if link else content)
        if link and is_web(link[2]):
            node = trails.add_child(parent, link[2], name)
        elif is_web(content) and " " not in content:
            node = trails.add_child(parent, content)
        else:  # also [title](file:...): the title stays, the address does not
            node = trails.create_folder(name, parent)
        path.append((indent, node.id))
    return head


def _unescape(text: str) -> str:
    return text.replace("\\[", "[").replace("\\]", "]")
