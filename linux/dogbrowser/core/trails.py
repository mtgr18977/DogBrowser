"""The Farejadas tree: a port of TrailStore.cs / TrailStore.swift with the same rules.

It is the only source of truth for navigation (there are no tabs). Every change is written
to the repository before listeners hear about it. Not thread-safe: use from the main thread.
"""

from __future__ import annotations

import uuid
from bisect import bisect_right
from collections.abc import Callable
from dataclasses import dataclass
from enum import IntEnum

from . import stamp
from .text import fold
from .urls import is_web, normalize, web_or_none

DEFAULT_TRAILHEAD_TITLE = "Minha farejada"


class Kind(IntEnum):
    PAGE = 0
    TRAILHEAD = 1  # a farejada: a named starting point that holds pages
    FOLDER = 2


KIND_JSON = {Kind.PAGE: "page", Kind.TRAILHEAD: "trailhead", Kind.FOLDER: "folder"}


@dataclass(eq=False)
class Node:
    id: int = 0
    uid: str = ""  # stable across computers; ids are local
    parent_id: int | None = None
    sort_key: float = 0.0  # fractional, so a move rewrites one row
    kind: Kind = Kind.PAGE
    title: str = ""
    url: str | None = None
    favicon_url: str | None = None
    emoji: str | None = None
    note: str | None = None
    created_at: int = 0
    updated_at: int = 0
    last_visited_at: int | None = None
    closed_at: int | None = None
    scroll_y: float = 0.0

    @property
    def is_open(self) -> bool:
        return self.closed_at is None

    @property
    def display_title(self) -> str:
        text = self.title if self.title.strip() else (self.url or "")
        return f"{self.emoji} {text}" if self.emoji else text

    @property
    def last_used(self) -> int:
        return self.last_visited_at or self.created_at


@dataclass
class RemoteNode:
    """A node as in the sync file: known by its uid, its parent by the parent's uid."""

    uid: str
    parent_uid: str | None = None
    sort_key: float = 0.0
    kind: Kind = Kind.PAGE
    title: str = ""
    url: str | None = None
    emoji: str | None = None
    note: str | None = None
    favicon_url: str | None = None
    created_at: int = 0
    closed_at: int | None = None
    updated_at: int = 0


@dataclass(frozen=True)
class SearchHit:
    node: Node
    path: list[str]


class MoveError(ValueError):
    pass


class TrailStore:
    def __init__(self, repo, clock: Callable[[], int] = stamp.now):
        self._repo = repo
        self._clock = clock
        self._nodes: dict[int, Node] = {}
        self._children: dict[int | None, list[Node]] = {}
        self._urls: dict[str, set[int]] = {}
        self._listeners: list[Callable[[str, Node | None], None]] = []
        fix = []
        for n in repo.load_nodes():
            if not n.uid:
                n.uid = uuid.uuid4().hex
                n.updated_at = n.updated_at or n.created_at
                fix.append(n)
            self._nodes[n.id] = n
        self._next_id = max(self._nodes, default=0) + 1
        fix += [n for n in self._rebuild() if n not in fix]
        if fix:
            repo.upsert_nodes(fix)

    def listen(self, f: Callable[[str, Node | None], None]) -> None:
        """f(change, node), with change one of added, updated, moved, closed, reopened, deleted, reloaded."""
        self._listeners.append(f)

    # ---- reading ----

    def get(self, id: int | None) -> Node | None:
        return self._nodes.get(id)

    def children(self, parent_id: int | None, include_closed: bool = False) -> list[Node]:
        return [n for n in self._children.get(parent_id, ()) if include_closed or n.is_open]

    def descendants(self, id: int, include_closed: bool = True) -> list[Node]:
        result, stack = [], self.children(id, include_closed)[::-1]
        while stack:
            n = stack.pop()
            result.append(n)
            stack += self.children(n.id, include_closed)[::-1]
        return result

    def ancestors(self, id: int | None) -> list[Node]:
        """From the parent up to the root."""
        result, n = [], self.get(id)
        while n and (n := self.get(n.parent_id)) and len(result) < 10_000:
            result.append(n)
        return result

    def open_pages(self) -> list[Node]:
        """Every open page, in sidebar order."""
        return [
            n
            for root in self.children(None)
            for n in [root, *self.descendants(root.id, include_closed=False)]
            if n.kind == Kind.PAGE
        ]

    def next_page(self, id: int | None, backwards: bool = False) -> Node | None:
        pages = self.open_pages()
        if not pages:
            return None
        i = next((i for i, n in enumerate(pages) if n.id == id), None)
        if i is None:
            return pages[-1 if backwards else 0]
        return pages[(i + (-1 if backwards else 1)) % len(pages)] if len(pages) > 1 else None

    def parent_page(self, id: int | None) -> Node | None:
        node = self.get(id)
        p = self.get(node.parent_id) if node else None
        return p if p and p.kind == Kind.PAGE and p.is_open else None

    def trailhead_of(self, id: int | None) -> Node | None:
        node = self.get(id)
        if node is None:
            return None
        return next((n for n in [node, *self.ancestors(id)] if n.kind == Kind.TRAILHEAD), None)

    def find_open(self, url: str | None, excluding: int | None = None) -> Node | None:
        ids = self._urls.get(normalize(url) or "", ())
        found = [self._nodes[i] for i in ids if i != excluding and self._nodes[i].is_open]
        return max(found, key=lambda n: n.last_used, default=None)

    def search(self, query: str, limit: int = 60) -> list[SearchHit]:
        """By title or address, closed pages too. Every word must appear; accents and case are ignored."""
        words = fold(query).split()
        hits = []
        for n in self._nodes.values() if words else ():
            if not n.is_open and n.kind != Kind.PAGE:
                continue
            title, url = fold(n.display_title), fold((n.url or "").split("://", 1)[-1])
            score = (10 if n.is_open else 0) + (1 if n.kind != Kind.PAGE else 0)
            for w in words:
                if title.startswith(w) or " " + w in title:
                    score += 4
                elif w in title:
                    score += 3
                elif url.startswith((w, "www." + w)):
                    score += 2
                elif w in url:
                    score += 1
                else:
                    break
            else:
                hits.append((score, n.last_used, n))
        hits.sort(key=lambda h: h[:2], reverse=True)
        return [SearchHit(n, [a.display_title for a in reversed(self.ancestors(n.id))]) for _, _, n in hits[:limit]]

    # ---- adding and editing ----

    def ensure_trailhead(self) -> Node:
        """The first open farejada, created if there is none."""
        heads = [n for n in self._nodes.values() if n.kind == Kind.TRAILHEAD and n.is_open]
        return min(heads, key=lambda n: n.sort_key) if heads else self.create_trailhead(DEFAULT_TRAILHEAD_TITLE)

    def create_trailhead(self, title: str, folder_id: int | None = None) -> Node:
        return self._insert(Node(kind=Kind.TRAILHEAD, title=title), folder_id)

    def create_folder(self, title: str, parent_id: int | None = None) -> Node:
        return self._insert(Node(kind=Kind.FOLDER, title=title), parent_id)

    def add_child(self, parent_id: int, url: str, title: str = "") -> Node:
        """A page as the last child: the trail grows in the order you browse."""
        return self._insert(Node(url=url, title=title), self._nodes[parent_id].id)

    def add_sibling(self, sibling_id: int, url: str, title: str = "") -> Node:
        """A page right after another, under the same parent (a side trail)."""
        return self._insert(Node(url=url, title=title), self._nodes[sibling_id].parent_id, after=sibling_id)

    def update_page(
        self, id: int, url: str | None = None, title: str | None = None, favicon: str | None = None
    ) -> None:
        """The web view moved in place, or learned its title or icon."""
        n = self.get(id)
        if n is None:
            return
        changed = False
        if url is not None and url != n.url:
            self._unindex(n)
            n.url = url
            self._index(n)
            changed = True
        if title is not None and title != n.title:
            n.title = title
            changed = True
        if changed:  # the icon alone is not worth syncing
            n.updated_at = self._clock()
        if favicon is not None and favicon != n.favicon_url:
            n.favicon_url = favicon
            changed = True
        if changed:
            self._save("updated", n)

    def mark_visited(self, id: int) -> None:
        if n := self.get(id):
            n.last_visited_at = self._clock()
            self._repo.upsert_nodes([n])

    def set_scroll(self, id: int, y: float) -> None:
        n = self.get(id)
        if n and abs(n.scroll_y - y) >= 0.5:
            n.scroll_y = y
            self._repo.upsert_nodes([n])

    def rename(self, id: int, title: str) -> None:
        if n := self.get(id):
            n.title, n.updated_at = title.strip(), self._clock()
            self._save("updated", n)

    def set_emoji(self, id: int, emoji: str | None) -> None:
        if n := self.get(id):
            n.emoji, n.updated_at = (emoji or "").strip() or None, self._clock()
            self._save("updated", n)

    def move(self, id: int, parent_id: int | None, index: int) -> None:
        """Moves a node under parent_id, at index among its open siblings."""
        n = self.get(id)
        if n is None:
            return
        if parent_id is not None:
            if parent_id not in self._nodes:
                raise MoveError("the parent does not exist")
            if parent_id == id or any(a.id == id for a in self.ancestors(parent_id)):
                raise MoveError("a node cannot be moved inside itself")
        self._children[n.parent_id].remove(n)
        siblings = self._children.get(parent_id, [])
        open_ = self.children(parent_id)
        index = max(0, min(index, len(open_)))
        position = siblings.index(open_[index]) if index < len(open_) else len(siblings)
        n.parent_id, n.sort_key, n.updated_at = parent_id, self._key_at(position, parent_id), self._clock()
        self._attach(n)
        self._save("moved", n)

    # ---- closing ----

    def focus_after_close(self, id: int) -> Node | None:
        """The previous open sibling (its last open descendant), else the next one, else the parent."""
        n = self.get(id)
        if n is None:
            return None
        siblings = self.children(n.parent_id)
        i = next((i for i, s in enumerate(siblings) if s.id == id), None)
        if i:
            current = siblings[i - 1]
            while kids := self.children(current.id):
                current = kids[-1]
            return current
        if i is not None and i + 1 < len(siblings):
            return siblings[i + 1]
        return self.get(n.parent_id)

    def close(self, id: int) -> list[Node]:
        """Closes a node and every open node below it. They stay in the store, for undo."""
        n = self.get(id)
        if n is None or not n.is_open:
            return []
        at = self._clock()
        closed = [n, *self.descendants(id, include_closed=False)]
        for c in closed:
            self._unindex(c)
            c.closed_at = c.updated_at = at
        self._repo.upsert_nodes(closed)
        self._notify("closed", n)
        return closed

    def recently_closed(self, limit: int = 20) -> list[Node]:
        """Roots of closed subtrees, newest first."""
        roots = [
            n
            for n in self._nodes.values()
            if not n.is_open and not ((p := self.get(n.parent_id)) and p.closed_at == n.closed_at)
        ]
        return sorted(roots, key=lambda n: n.closed_at, reverse=True)[:limit]

    def reopen_last(self) -> Node | None:
        last = self.recently_closed(1)
        return self.reopen(last[0].id) if last else None

    def reopen(self, id: int) -> Node | None:
        """Reopens a node, what was closed together with it, and any closed ancestors."""
        n = self.get(id)
        if n is None or n.is_open:
            return n
        back = [n]
        back += [d for d in self.descendants(id) if d.closed_at == n.closed_at]
        back += [a for a in self.ancestors(id) if not a.is_open]
        at = self._clock()
        for b in back:
            b.closed_at, b.updated_at = None, at
            self._index(b)
        self._repo.upsert_nodes(back)
        self._notify("reopened", n)
        return n

    def delete(self, id: int) -> None:
        """Removes a subtree for good, leaving tombstones so other computers delete it too."""
        n = self.get(id)
        if n is None:
            return
        doomed = [n, *self.descendants(id)]
        self._children[n.parent_id].remove(n)
        for d in doomed:
            self._unindex(d)
            del self._nodes[d.id]
            self._children.pop(d.id, None)
        self._repo.delete_nodes([d.id for d in doomed])
        at = self._clock()
        self._repo.add_tombstones({d.uid: at for d in doomed})
        self._notify("deleted", n)

    def purge_closed(self, before: int) -> int:
        """Deletes subtrees closed before the cutoff."""

        def expired(n: Node | None) -> bool:
            return n is not None and n.closed_at is not None and n.closed_at < before

        roots = [n for n in self._nodes.values() if expired(n) and not expired(self.get(n.parent_id))]
        # An old page may hold something still open or closed later (from sync): keep those subtrees.
        roots = [r for r in roots if all(expired(d) for d in self.descendants(r.id))]
        for r in roots:
            self.delete(r.id)
        return len(roots)

    # ---- sync ----

    def export(self) -> list[RemoteNode]:
        return [
            RemoteNode(
                uid=n.uid,
                parent_uid=p.uid if (p := self.get(n.parent_id)) else None,
                sort_key=n.sort_key,
                kind=n.kind,
                title=n.title,
                url=n.url,
                emoji=n.emoji,
                note=n.note,
                favicon_url=n.favicon_url,
                created_at=n.created_at,
                closed_at=n.closed_at,
                updated_at=n.updated_at,
            )
            for n in self._nodes.values()
        ]

    def apply_remote(self, remote: list[RemoteNode], tombstones: dict[str, int]) -> int:
        """Merges another computer's tree: for each node the most recent change wins.

        A move that would put a node inside itself is ignored. Returns how many local nodes changed.
        """
        by_uid = {n.uid: n for n in self._nodes.values()}
        local_tombs = self._repo.load_tombstones()
        changed: dict[int, Node] = {}
        parents: list[tuple[Node, str | None]] = []

        for r in remote:
            if not r.uid or local_tombs.get(r.uid, -1) >= r.updated_at:
                continue
            n = by_uid.get(r.uid)
            if n is not None and r.updated_at <= n.updated_at:
                continue
            if n is None:
                n = Node(id=self._next_id, uid=r.uid)
                self._next_id += 1
                self._nodes[n.id] = by_uid[r.uid] = n
            # Another computer's file is outside input: keep web addresses only.
            n.url = web_or_none(r.url)
            if n.favicon_url is None and is_web(r.favicon_url):
                n.favicon_url = r.favicon_url
            n.kind, n.title, n.emoji, n.note, n.sort_key = r.kind, r.title, r.emoji, r.note, r.sort_key
            n.created_at, n.closed_at, n.updated_at = r.created_at, r.closed_at, r.updated_at
            parents.append((n, r.parent_uid))
            changed[n.id] = n

        for n, parent_uid in parents:
            p = by_uid.get(parent_uid) if parent_uid else None
            if p and (p is n or any(a is n for a in self.ancestors(p.id))):
                continue
            n.parent_id = p.id if p else None

        deleted = []
        new_tombs = {uid: at for uid, at in tombstones.items() if local_tombs.get(uid, -1) < at}
        for uid, at in tombstones.items():
            n = by_uid.get(uid)
            if n and n.id in self._nodes and n.updated_at <= at:
                del self._nodes[n.id]
                changed.pop(n.id, None)
                deleted.append(n.id)

        if new_tombs:
            self._repo.add_tombstones(new_tombs)
        if not changed and not deleted:
            return 0
        changed.update({o.id: o for o in self._rebuild()})
        self._repo.upsert_nodes(list(changed.values()))
        self._repo.delete_nodes(deleted)
        self._notify("reloaded", None)
        return len(changed) + len(deleted)

    # ---- internals ----

    def _rebuild(self) -> list[Node]:
        """Rebuilds the child lists and the address index. Nodes with no parent left become roots and are returned."""
        self._children, self._urls = {}, {}
        orphans = []
        for n in self._nodes.values():
            if n.parent_id is not None and n.parent_id not in self._nodes:
                n.parent_id = None
                orphans.append(n)
            self._children.setdefault(n.parent_id, []).append(n)
            self._index(n)
        for siblings in self._children.values():
            siblings.sort(key=lambda n: n.sort_key)
        return orphans

    def _insert(self, n: Node, parent_id: int | None, after: int | None = None) -> Node:
        n.id, n.uid, n.parent_id = self._next_id, uuid.uuid4().hex, parent_id
        self._next_id += 1
        n.created_at = n.updated_at = self._clock()
        siblings = self._children.get(parent_id, [])
        position = next((i + 1 for i, s in enumerate(siblings) if s.id == after), len(siblings))
        n.sort_key = self._key_at(position, parent_id)
        self._nodes[n.id] = n
        self._attach(n)
        self._index(n)
        self._save("added", n)
        return n

    def _attach(self, n: Node) -> None:
        siblings = self._children.setdefault(n.parent_id, [])
        siblings.insert(bisect_right(siblings, n.sort_key, key=lambda s: s.sort_key), n)

    def _key_at(self, position: int, parent_id: int | None) -> float:
        siblings = self._children.get(parent_id, [])
        if not siblings:
            return 1.0
        if position <= 0:
            return siblings[0].sort_key - 1
        if position >= len(siblings):
            return siblings[-1].sort_key + 1
        if siblings[position].sort_key - siblings[position - 1].sort_key < 1e-9:
            at = self._clock()
            for i, s in enumerate(siblings):
                s.sort_key, s.updated_at = float(i + 1), at
            self._repo.upsert_nodes(siblings)
        return (siblings[position - 1].sort_key + siblings[position].sort_key) / 2

    def _index(self, n: Node) -> None:
        if n.kind == Kind.PAGE and n.is_open and (key := normalize(n.url)):
            self._urls.setdefault(key, set()).add(n.id)

    def _unindex(self, n: Node) -> None:
        self._urls.get(normalize(n.url) or "", set()).discard(n.id)

    def _save(self, change: str, n: Node) -> None:
        self._repo.upsert_nodes([n])
        self._notify(change, n)

    def _notify(self, change: str, n: Node | None) -> None:
        for f in self._listeners:
            f(change, n)
