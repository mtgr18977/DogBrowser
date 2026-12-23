"""Profiles: separate farejadas, history, settings and logins, each in its own window and process.

The default profile keeps the folder Dog always used. The others live in profiles/<id> inside it, and the
list is profiles.json. Every open profile is a process of its own, so changes start from the file, under a lock.
"""

from __future__ import annotations

import fcntl
import json
import os
import re
import shutil
import uuid
from collections.abc import Iterator
from contextlib import contextmanager
from dataclasses import asdict, dataclass
from pathlib import Path

from .text import fold

DEFAULT_ID = "Default"
MAX_NAME = 40
_VALID_ID = re.compile(r"[A-Za-z0-9][A-Za-z0-9_-]{0,63}", re.ASCII)


@dataclass(frozen=True)
class Profile:
    id: str
    name: str
    emoji: str = ""

    @property
    def display_name(self) -> str:
        return f"{self.emoji} {self.name}" if self.emoji else self.name

    @property
    def is_default(self) -> bool:
        return self.id == DEFAULT_ID

    def sync_folder(self, chosen: Path) -> Path:
        """Where to sync inside the folder the user chose: the places Windows and Mac use, one per profile."""
        if not self.is_default and chosen.parent.name == "Perfis" and chosen.parent.parent.name == "DogBrowser":
            return chosen
        folder = chosen if chosen.name == "DogBrowser" else chosen / "DogBrowser"
        if self.is_default:
            return folder
        safe = re.sub(r'[<>:"/\\|?*\x00-\x1f]', "_", self.name).strip().rstrip(".")
        return folder / "Perfis" / (safe or "Perfil")


def _clean(name: str) -> str:
    return " ".join(name.split())[:MAX_NAME].strip() or "Perfil"


class Profiles:
    def __init__(self, data_root: Path, cache_root: Path):
        self.data_root, self.cache_root = data_root, cache_root
        self._file = data_root / "profiles.json"

    @property
    def all(self) -> list[Profile]:
        try:
            raw = json.loads(self._file.read_text("utf-8"))
        except (OSError, ValueError):
            raw = []  # a broken file must not lock anyone out of the default profile
        found: dict[str, Profile] = {}
        for item in raw if isinstance(raw, list) else []:
            if not isinstance(item, dict):
                continue
            id = item.get("id")
            # The id becomes the name of a folder that "Apagar um perfil" deletes.
            if isinstance(id, str) and _VALID_ID.fullmatch(id):
                found.setdefault(id, Profile(id, _clean(str(item.get("name") or "")), str(item.get("emoji") or "")))
        default = found.pop(DEFAULT_ID, Profile(DEFAULT_ID, "Pessoal"))
        return [default, *found.values()]

    def find(self, text: str) -> Profile | None:
        """By id, or by name when only one profile has it."""
        profiles = self.all
        if match := next((p for p in profiles if p.id == text), None):
            return match
        named = [p for p in profiles if fold(p.name) == fold(text)]
        return named[0] if len(named) == 1 else None

    def data_dir(self, profile: Profile) -> Path:
        return self.data_root if profile.is_default else self.data_root / "profiles" / profile.id

    def cache_dir(self, profile: Profile) -> Path:
        return self.cache_root if profile.is_default else self.cache_root / "profiles" / profile.id

    def create(self, name: str, emoji: str = "") -> Profile:
        name = _clean(name)
        slug = re.sub(r"[^a-z0-9]+", "-", fold(name)).strip("-")[:24].rstrip("-")
        profile = Profile(f"{slug or 'perfil'}-{uuid.uuid4().hex[:6]}", name, emoji.strip())
        with self._changing() as profiles:
            profiles.append(profile)
        return profile

    def rename(self, id: str, name: str, emoji: str = "") -> Profile:
        profile = Profile(id, _clean(name), emoji.strip())
        with self._changing() as profiles:
            profiles[[p.id for p in profiles].index(id)] = profile
        return profile

    def delete(self, profile: Profile) -> None:
        """Deletes its folders, then its place in the list. The caller makes sure that it is not open."""
        if profile.is_default:
            raise ValueError("O perfil padrão não pode ser apagado.")
        for folder in (self.cache_dir(profile), self.data_dir(profile)):
            if folder.exists():
                shutil.rmtree(folder)
        with self._changing() as profiles:
            profiles[:] = [p for p in profiles if p.id != profile.id]

    @contextmanager
    def _changing(self) -> Iterator[list[Profile]]:
        with open(self.data_root / "profiles.lock", "w") as lock:
            fcntl.flock(lock, fcntl.LOCK_EX)
            profiles = self.all
            yield profiles
            temp = self._file.with_suffix(".tmp")
            temp.write_text(json.dumps([asdict(p) for p in profiles], ensure_ascii=False, indent=2), encoding="utf-8")
            os.replace(temp, self._file)
