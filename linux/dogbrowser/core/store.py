"""dog.db: SQLite with the same schema (version 3) as Windows and Mac, one file per profile."""

from __future__ import annotations

import logging
import sqlite3
from collections.abc import Callable
from dataclasses import dataclass
from enum import IntEnum
from pathlib import Path

from . import stamp
from .sites import PopupPolicy, SiteRule
from .text import fold
from .trails import Kind, Node
from .urls import is_web

log = logging.getLogger(__name__)

SCHEMA_VERSION = 3
MERGE_WINDOW = 30 * 60 * stamp.TICKS_PER_SECOND

# What a private window does not take from its profile: it neither syncs, nor writes a .conf, nor updates Dog.
_NOT_PRIVATE = ("sync.", "conf.", "update.")

_MIGRATIONS = {
    1: """
    CREATE TABLE IF NOT EXISTS nodes (
        id INTEGER PRIMARY KEY, parent_id INTEGER NULL, sort_key REAL NOT NULL, kind INTEGER NOT NULL,
        title TEXT NOT NULL DEFAULT '', url TEXT NULL, favicon TEXT NULL, emoji TEXT NULL, note TEXT NULL,
        created_at TEXT NOT NULL, last_visited_at TEXT NULL, closed_at TEXT NULL, scroll_y REAL NOT NULL DEFAULT 0);
    CREATE INDEX IF NOT EXISTS ix_nodes_parent ON nodes(parent_id, sort_key);
    CREATE TABLE IF NOT EXISTS window_state (
        window_id INTEGER NOT NULL, node_id INTEGER NOT NULL, expanded INTEGER NOT NULL DEFAULT 0,
        is_current INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (window_id, node_id));
    CREATE TABLE IF NOT EXISTS site_rules (
        domain TEXT PRIMARY KEY COLLATE NOCASE, links_in_place INTEGER NOT NULL DEFAULT 0,
        adblock_paused INTEGER NOT NULL DEFAULT 0, popup_policy INTEGER NOT NULL DEFAULT 0);
    CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL);
    """,
    2: """
    ALTER TABLE nodes ADD COLUMN uid TEXT NULL;
    ALTER TABLE nodes ADD COLUMN updated_at TEXT NULL;
    CREATE UNIQUE INDEX IF NOT EXISTS ix_nodes_uid ON nodes(uid);
    ALTER TABLE site_rules ADD COLUMN updated_at TEXT NULL;
    ALTER TABLE settings ADD COLUMN updated_at TEXT NULL;
    CREATE TABLE IF NOT EXISTS tombstones (uid TEXT PRIMARY KEY, deleted_at TEXT NOT NULL);
    """,
    3: """
    CREATE TABLE IF NOT EXISTS history (
        id INTEGER PRIMARY KEY, url TEXT NOT NULL, title TEXT NOT NULL DEFAULT '',
        visited_at TEXT NOT NULL, visit_count INTEGER NOT NULL DEFAULT 1);
    CREATE INDEX IF NOT EXISTS ix_history_visited ON history(visited_at);
    CREATE INDEX IF NOT EXISTS ix_history_url ON history(url);
    CREATE TABLE IF NOT EXISTS downloads (
        id INTEGER PRIMARY KEY, url TEXT NOT NULL, path TEXT NOT NULL, total_bytes INTEGER NOT NULL DEFAULT 0,
        received_bytes INTEGER NOT NULL DEFAULT 0, state INTEGER NOT NULL, started_at TEXT NOT NULL, error TEXT NULL);
    """,
}

_NODE_COLUMNS = (
    "id, parent_id, sort_key, kind, title, url, favicon, emoji, note, created_at, "
    "last_visited_at, closed_at, scroll_y, uid, updated_at"
)


@dataclass(frozen=True)
class Visit:
    id: int
    url: str
    title: str
    visited_at: int
    count: int


class DownloadState(IntEnum):
    IN_PROGRESS = 0
    PAUSED = 1
    COMPLETED = 2
    INTERRUPTED = 3  # failed, cancelled, or cut short when Dog closed


@dataclass
class Download:
    id: int
    url: str
    path: str
    total: int
    received: int
    state: DownloadState
    started_at: int
    error: str | None = None


def _iso(ticks: int | None) -> str | None:
    return stamp.to_iso(ticks) if ticks else None


class Store:
    def __init__(self, path: str | Path = ":memory:"):
        if str(path) != ":memory:":
            Path(path).parent.mkdir(parents=True, exist_ok=True)
        self._db = sqlite3.connect(path, isolation_level=None)
        self._db.executescript("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=OFF;")
        version = self._db.execute("PRAGMA user_version").fetchone()[0]
        for v in range(version + 1, SCHEMA_VERSION + 1):
            # One transaction per step: a crash half way does not leave a schema that fails to upgrade.
            self._db.executescript(f"BEGIN; {_MIGRATIONS[v]} PRAGMA user_version = {v}; COMMIT;")
        self.setting_written: Callable[[str], None] = lambda key: None

    @classmethod
    def private(cls, path: Path) -> Store:
        """For a private window: only in memory, starting with the settings and site rules of the profile at path."""
        store = cls()
        if not path.exists():
            return store
        try:
            source = sqlite3.connect(f"{path.absolute().as_uri()}?mode=ro", uri=True)
            try:
                settings = source.execute("SELECT key, value FROM settings").fetchall()
                rules = source.execute(
                    "SELECT domain, links_in_place, adblock_paused, popup_policy FROM site_rules"
                ).fetchall()
            finally:
                source.close()
        except sqlite3.Error as e:  # better the standard settings than no private window
            log.warning("private window: %s", e)
            return store
        store._many(
            "INSERT INTO settings (key, value) VALUES (?, ?)",
            [s for s in settings if not s[0].startswith(_NOT_PRIVATE)],
        )
        store._many(
            "INSERT INTO site_rules (domain, links_in_place, adblock_paused, popup_policy) VALUES (?, ?, ?, ?)", rules
        )
        return store

    def close(self) -> None:
        self._db.close()

    def _many(self, sql: str, rows) -> None:
        self._db.execute("BEGIN")
        try:
            self._db.executemany(sql, rows)
            self._db.execute("COMMIT")
        except BaseException:
            self._db.execute("ROLLBACK")
            raise

    # ---- nodes ----

    def load_nodes(self) -> list[Node]:
        nodes = []
        for r in self._db.execute(f"SELECT {_NODE_COLUMNS} FROM nodes"):
            nodes.append(
                Node(
                    id=r[0], parent_id=r[1], sort_key=r[2], kind=Kind(r[3]) if r[3] in (0, 1, 2) else Kind.PAGE,
                    title=r[4], url=r[5], favicon_url=r[6], emoji=r[7], note=r[8],
                    created_at=stamp.parse(r[9]) or 0, last_visited_at=stamp.parse(r[10]),
                    closed_at=stamp.parse(r[11]), scroll_y=r[12], uid=r[13] or "", updated_at=stamp.parse(r[14]) or 0,
                )
            )  # fmt: skip
        return nodes

    def upsert_nodes(self, nodes: list[Node]) -> None:
        names = [c.strip() for c in _NODE_COLUMNS.split(",")]
        updates = ", ".join(f"{c}=excluded.{c}" for c in names[1:])
        self._many(
            f"INSERT INTO nodes ({_NODE_COLUMNS}) VALUES ({', '.join('?' * len(names))}) "
            f"ON CONFLICT(id) DO UPDATE SET {updates}",
            [
                (n.id, n.parent_id, n.sort_key, int(n.kind), n.title, n.url, n.favicon_url, n.emoji, n.note,
                 stamp.to_iso(n.created_at), _iso(n.last_visited_at), _iso(n.closed_at), n.scroll_y,
                 n.uid or None, _iso(n.updated_at))
                for n in nodes
            ],
        )  # fmt: skip

    def delete_nodes(self, ids: list[int]) -> None:
        self._many("DELETE FROM nodes WHERE id = ?", [(i,) for i in ids])
        self._many("DELETE FROM window_state WHERE node_id = ?", [(i,) for i in ids])

    def load_tombstones(self) -> dict[str, int]:
        return {uid: stamp.parse(at) or 0 for uid, at in self._db.execute("SELECT uid, deleted_at FROM tombstones")}

    def add_tombstones(self, tombstones: dict[str, int]) -> None:
        self._many(
            "INSERT INTO tombstones (uid, deleted_at) VALUES (?, ?) "
            "ON CONFLICT(uid) DO UPDATE SET deleted_at = MAX(deleted_at, excluded.deleted_at)",
            [(uid, stamp.to_iso(at)) for uid, at in tombstones.items() if uid],
        )

    def purge_tombstones(self, before: int) -> None:
        self._db.execute("DELETE FROM tombstones WHERE deleted_at < ?", (stamp.to_iso(before),))

    # ---- window state ----

    def load_window(self) -> tuple[set[int], int | None]:
        """The expanded node ids and the current one."""
        rows = self._db.execute("SELECT node_id, expanded, is_current FROM window_state WHERE window_id = 1").fetchall()
        return {r[0] for r in rows if r[1]}, next((r[0] for r in rows if r[2]), None)

    def save_window(self, expanded: set[int], current: int | None) -> None:
        self._db.execute("DELETE FROM window_state WHERE window_id = 1")
        ids = expanded | ({current} if current is not None else set())
        self._many(
            "INSERT INTO window_state (window_id, node_id, expanded, is_current) VALUES (1, ?, ?, ?)",
            [(i, int(i in expanded), int(i == current)) for i in ids],
        )

    # ---- site rules and settings ----

    def load_site_rules(self) -> list[SiteRule]:
        return [
            SiteRule(
                d,
                bool(links),
                bool(paused),
                PopupPolicy(p) if p in (0, 1, 2) else PopupPolicy.AUTO,
                stamp.parse(u) or 0,
            )
            for d, links, paused, p, u in self._db.execute(
                "SELECT domain, links_in_place, adblock_paused, popup_policy, updated_at FROM site_rules"
            )
        ]

    def save_site_rule(self, r: SiteRule) -> None:
        self._db.execute(
            "INSERT INTO site_rules (domain, links_in_place, adblock_paused, popup_policy, updated_at) "
            "VALUES (?, ?, ?, ?, ?) ON CONFLICT(domain) DO UPDATE SET links_in_place=excluded.links_in_place, "
            "adblock_paused=excluded.adblock_paused, popup_policy=excluded.popup_policy, updated_at=excluded.updated_at",
            (r.domain, int(r.links_in_place), int(r.adblock_paused), int(r.popup_policy), _iso(r.updated_at)),
        )

    def get(self, key: str, default: str | None = None) -> str | None:
        row = self._db.execute("SELECT value FROM settings WHERE key = ?", (key,)).fetchone()
        return row[0] if row else default

    def get_bool(self, key: str, default: bool = True) -> bool:
        return {"true": True, "false": False}.get((self.get(key) or "").lower(), default)

    def set(self, key: str, value: str | bool | int, updated_at: int | None = None) -> None:
        text = str(value).lower() if isinstance(value, bool) else str(value)
        self._db.execute(
            "INSERT INTO settings (key, value, updated_at) VALUES (?, ?, ?) "
            "ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_at = excluded.updated_at",
            (key, text, stamp.to_iso(updated_at if updated_at is not None else stamp.now())),
        )
        self.setting_written(key)

    def settings(self) -> dict[str, tuple[str, int]]:
        """Every setting with its value and when it last changed."""
        rows = self._db.execute("SELECT key, value, updated_at FROM settings")
        return {k: (v, stamp.parse(u) or 0) for k, v, u in rows}

    # ---- history (this computer only) ----

    def add_visit(self, url: str, title: str = "", at: int | None = None) -> None:
        """Visits to the same address within 30 minutes share one entry."""
        if not is_web(url):
            return
        at = at or stamp.now()
        last = self._db.execute(
            "SELECT id, visited_at FROM history WHERE url = ? ORDER BY visited_at DESC LIMIT 1", (url,)
        ).fetchone()
        if last and at - (stamp.parse(last[1]) or 0) < MERGE_WINDOW:
            self._db.execute(
                "UPDATE history SET visited_at = ?, visit_count = visit_count + 1, "
                "title = CASE WHEN ? = '' THEN title ELSE ? END WHERE id = ?",
                (stamp.to_iso(at), title, title, last[0]),
            )
        else:
            self._db.execute(
                "INSERT INTO history (url, title, visited_at) VALUES (?, ?, ?)", (url, title, stamp.to_iso(at))
            )

    def set_visit_title(self, url: str, title: str) -> None:
        if title.strip():
            self._db.execute(
                "UPDATE history SET title = ? WHERE id = "
                "(SELECT id FROM history WHERE url = ? ORDER BY visited_at DESC LIMIT 1)",
                (title, url),
            )

    def history(self, query: str = "", limit: int = 300) -> list[Visit]:
        """Newest first. Every word must appear in the title or address; accents and case are ignored."""
        words = fold(query).split()
        found = []
        # Filtered here, not in SQL: SQLite's LIKE does not fold accents.
        for r in self._db.execute(
            "SELECT id, url, title, visited_at, visit_count FROM history ORDER BY visited_at DESC LIMIT ?",
            (20_000 if words else limit,),
        ):
            text = fold(f"{r[2]} {r[1]}")
            if all(w in text for w in words):
                found.append(Visit(r[0], r[1], r[2], stamp.parse(r[3]) or 0, r[4]))
                if len(found) == limit:
                    break
        return found

    def delete_visit(self, id: int) -> None:
        self._db.execute("DELETE FROM history WHERE id = ?", (id,))

    def clear_history(self, since: int = 0) -> None:
        self._db.execute("DELETE FROM history WHERE visited_at >= ?", (stamp.to_iso(since),))

    def purge_history(self, before: int) -> None:
        self._db.execute("DELETE FROM history WHERE visited_at < ?", (stamp.to_iso(before),))

    # ---- downloads ----

    def save_download(self, d: Download) -> None:
        cur = self._db.execute(
            "INSERT INTO downloads (id, url, path, total_bytes, received_bytes, state, started_at, error) "
            "VALUES (?, ?, ?, ?, ?, ?, ?, ?) ON CONFLICT(id) DO UPDATE SET path=excluded.path, "
            "total_bytes=excluded.total_bytes, received_bytes=excluded.received_bytes, state=excluded.state, "
            "error=excluded.error",
            (d.id or None, d.url, d.path, d.total, d.received, int(d.state), stamp.to_iso(d.started_at), d.error),
        )
        if not d.id:
            d.id = cur.lastrowid

    def downloads(self, limit: int = 100) -> list[Download]:
        return [
            Download(r[0], r[1], r[2], r[3], r[4], DownloadState(r[5]) if r[5] in (0, 1, 2, 3) else DownloadState.INTERRUPTED,
                     stamp.parse(r[6]) or 0, r[7])
            for r in self._db.execute(
                "SELECT id, url, path, total_bytes, received_bytes, state, started_at, error "
                "FROM downloads ORDER BY id DESC LIMIT ?", (limit,))
        ]  # fmt: skip

    def clear_downloads(self) -> None:
        """Forgets finished downloads. The files stay."""
        self._db.execute("DELETE FROM downloads WHERE state >= 2")

    def end_interrupted_downloads(self) -> None:
        """At start: whatever was in progress ended with the last run."""
        self._db.execute("UPDATE downloads SET state = 3, error = 'O Dog foi fechado' WHERE state < 2")
