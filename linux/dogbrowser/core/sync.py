"""Sync through a folder some cloud client mirrors ("dogbrowser-sync/1", the same files as Windows and Mac).

Each computer writes only its own dog-<device>.json (its whole tree) and reads everyone else's.
"""

from __future__ import annotations

import json
import os
from collections.abc import Callable
from dataclasses import dataclass
from pathlib import Path

from . import stamp
from .sites import POPUP_JSON, PopupPolicy, SiteRule, SiteRules
from .store import Store
from .trails import KIND_JSON, Kind, RemoteNode, TrailStore

FORMAT = "dogbrowser-sync/1"
MAX_FILE_BYTES = 64 * 1024 * 1024
_SYNCED_KEYS = {"adblock.enabled", "search.template"}
_SYNCED_PREFIXES = ("appearance.", "reader.")
_KIND_FROM = {**{v: k for k, v in KIND_JSON.items()}, **{int(k): k for k in Kind}}
_POPUP_FROM = {**{v.lower(): k for k, v in POPUP_JSON.items()}, **{int(k): k for k in PopupPolicy}}


def is_synced_setting(key: str) -> bool:
    return key in _SYNCED_KEYS or key.startswith(_SYNCED_PREFIXES)


@dataclass
class SyncResult:
    devices: int = 0
    unreadable: int = 0
    nodes: int = 0
    rules: int = 0
    settings: int = 0

    @property
    def changed(self) -> bool:
        return self.nodes + self.rules + self.settings > 0


def _enum(table: dict, value, default):
    return table.get(value.lower() if isinstance(value, str) else value, default)


def _text(value) -> str | None:
    return value if isinstance(value, str) else None


def _keys(value):
    """Property names with a lower-case first letter: .NET accepts both spellings, so we do too."""
    if isinstance(value, dict):
        return {k[:1].lower() + k[1:]: _keys(v) for k, v in value.items()}
    return [_keys(v) for v in value] if isinstance(value, list) else value


def _required(text) -> int:
    ticks = stamp.parse(text)
    if ticks is None:
        raise ValueError(f"not a date: {text!r}")
    return ticks


def _parse(data: bytes) -> dict | None:
    """The document with its rows as our own types, or None if the file is not a sync file."""
    try:
        doc = _keys(json.loads(data))
        if doc.get("format") != FORMAT or not doc.get("deviceId"):
            return None
        return {
            "deviceId": str(doc["deviceId"]),
            "nodes": [
                RemoteNode(
                    uid=str(n["uid"]),
                    parent_uid=_text(n.get("parentUid")),
                    sort_key=float(n.get("sortKey") or 0),
                    kind=_enum(_KIND_FROM, n.get("kind"), Kind.PAGE),
                    title=_text(n.get("title")) or "",
                    url=_text(n.get("url")),
                    emoji=_text(n.get("emoji")),
                    note=_text(n.get("note")),
                    favicon_url=_text(n.get("faviconUrl")),
                    created_at=stamp.parse(n.get("createdAt")) or 0,
                    closed_at=_required(n["closedAt"]) if n.get("closedAt") else None,
                    updated_at=stamp.parse(n.get("updatedAt")) or 0,
                )
                for n in doc.get("nodes") or []
            ],
            "tombstones": {str(t["uid"]): _required(t["deletedAt"]) for t in doc.get("tombstones") or []},
            "rules": [
                SiteRule(
                    str(r["domain"]),
                    r.get("linksInPlace") is True,
                    r.get("adblockPaused") is True,
                    _enum(_POPUP_FROM, r.get("popupPolicy"), PopupPolicy.AUTO),
                    stamp.parse(r.get("updatedAt")) or 0,
                )
                for r in doc.get("siteRules") or []
            ],
            "settings": [
                (str(s["key"]), str(s["value"]), stamp.parse(s.get("updatedAt")) or 0)
                for s in doc.get("settings") or []
            ],
        }
    except (ValueError, TypeError, KeyError, AttributeError, RecursionError):
        return None


class FolderSync:
    def __init__(self, folder: str | Path, device_id: str, device_name: str, trails: TrailStore, sites: SiteRules,
                 store: Store, on_setting: Callable[[str], None] = lambda key: None):  # fmt: skip
        self.folder = Path(folder)
        self.device_id, self.device_name = device_id, device_name
        self._trails, self._sites, self._store, self._on_setting = trails, sites, store, on_setting

    @property
    def own_file(self) -> Path:
        return self.folder / f"dog-{self.device_id}.json"

    def pull(self) -> SyncResult:
        """Merges every other computer's file into this one."""
        result = SyncResult()
        for file in sorted(self.folder.glob("dog-*.json")):
            if file.name.lower() == self.own_file.name.lower():
                continue
            try:
                # A real file is a few MB at most; a huge one is skipped instead of filling memory.
                doc = _parse(file.read_bytes()) if file.stat().st_size <= MAX_FILE_BYTES else None
            except OSError:
                doc = None
            if doc is None or doc["deviceId"] == self.device_id:
                result.unreadable += 1  # still being written by the cloud client, or not ours
                continue
            result.devices += 1
            result.nodes += self._trails.apply_remote(doc["nodes"], doc["tombstones"])
            result.rules += self._sites.merge(doc["rules"])
            local = self._store.settings()
            for key, value, at in doc["settings"]:
                if is_synced_setting(key) and (key not in local or local[key][1] < at):
                    self._store.set(key, value, updated_at=at)
                    self._on_setting(key)
                    result.settings += 1
        return result

    def push(self) -> None:
        """Writes this computer's file, replacing the old one in one step so readers never see half of it."""
        self.folder.mkdir(parents=True, exist_ok=True)
        iso = stamp.to_iso
        nodes = []
        for n in self._trails.export():
            row = {
                "uid": n.uid, "parentUid": n.parent_uid, "sortKey": n.sort_key, "kind": KIND_JSON[n.kind],
                "title": n.title, "url": n.url, "emoji": n.emoji, "note": n.note, "faviconUrl": n.favicon_url,
                "createdAt": iso(n.created_at), "closedAt": iso(n.closed_at) if n.closed_at else None,
                "updatedAt": iso(n.updated_at),
            }  # fmt: skip
            nodes.append({k: v for k, v in row.items() if v is not None})
        doc = {
            "format": FORMAT,
            "deviceId": self.device_id,
            "deviceName": self.device_name,
            "writtenAt": iso(stamp.now()),
            "nodes": nodes,
            "tombstones": [{"uid": u, "deletedAt": iso(at)} for u, at in self._store.load_tombstones().items()],
            "siteRules": [
                {"domain": r.domain, "linksInPlace": r.links_in_place, "adblockPaused": r.adblock_paused,
                 "popupPolicy": POPUP_JSON[r.popup_policy], "updatedAt": iso(r.updated_at)}
                for r in self._sites.user_rules
            ],
            "settings": [
                {"key": k, "value": v, "updatedAt": iso(at)}
                for k, (v, at) in self._store.settings().items() if is_synced_setting(k)
            ],
        }  # fmt: skip
        temp = self.folder / f".dog-{self.device_id}.tmp"
        temp.write_text(json.dumps(doc, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
        os.replace(temp, self.own_file)
