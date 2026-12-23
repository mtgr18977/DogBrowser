"""The ad blocker: Brave's adblock-rust (native/dogblock, the library Windows uses) through ctypes.

The compiled engine is cached, so starting takes no recompiling. Lists are downloaded once a
day in a worker thread, and the new engine is swapped in when it is ready.
"""

from __future__ import annotations

import ctypes
import json
import logging
import os
import threading
import time
import urllib.request
from collections.abc import Callable
from dataclasses import dataclass
from pathlib import Path

from .resources import data_file

log = logging.getLogger(__name__)

ALLOW, BLOCK, REDIRECT = 0, 1, 2
REFRESH_SECONDS = 24 * 3600
# Bump when the native library changes in a way that breaks serialized engines.
ENGINE_FORMAT = "dogblock-0.1/adblock-0.13"


@dataclass(frozen=True)
class FilterList:
    id: str
    urls: tuple[str, ...]
    trusted: bool = False  # may use scriptlets that require trust (uBlock Origin's own lists)


LISTS = (
    FilterList("easylist.txt", (
        "https://easylist.to/easylist/easylist.txt",
        "https://raw.githubusercontent.com/easylist/easylist/gh-pages/easylist.txt")),
    FilterList("easyprivacy.txt", (
        "https://easylist.to/easylist/easyprivacy.txt",
        "https://raw.githubusercontent.com/easylist/easylist/gh-pages/easyprivacy.txt")),
    FilterList("ublock-filters.txt", (
        "https://ublockorigin.github.io/uAssets/filters/filters.txt",
        "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/filters.txt"), trusted=True),
    FilterList("ublock-quick-fixes.txt", (
        "https://ublockorigin.github.io/uAssets/filters/quick-fixes.txt",
        "https://raw.githubusercontent.com/uBlockOrigin/uAssets/master/filters/quick-fixes.txt"), trusted=True),
)  # fmt: skip
# Brave's resources and uBlock Origin's scriptlets run inside pages, so they ship with the app,
# at the versions fixed in the build, and are never downloaded.
RESOURCES = ("resources.json", "scriptlets.json")


def _load_library() -> ctypes.CDLL:
    lib = ctypes.CDLL(str(data_file("libdogblock.so")))
    ptr, text = ctypes.c_void_p, ctypes.c_char_p
    signatures = {
        "dog_engine_new": (ptr, [text, text]),
        "dog_engine_deserialize": (ptr, [text, ctypes.c_size_t]),
        "dog_engine_serialize": (ptr, [ptr, ctypes.POINTER(ctypes.c_size_t)]),
        "dog_buffer_free": (None, [ptr, ctypes.c_size_t]),
        "dog_engine_free": (None, [ptr]),
        "dog_string_free": (None, [ptr]),
        "dog_engine_use_resources_json": (ctypes.c_bool, [ptr, text]),
        "dog_engine_check": (ctypes.c_int32, [ptr, text, text, text, ctypes.POINTER(ptr)]),
        "dog_engine_url_cosmetic_resources": (ptr, [ptr, text]),
        "dog_engine_hidden_class_id_selectors": (ptr, [ptr, text, text, text]),
    }
    for name, (result, args) in signatures.items():
        f = getattr(lib, name)
        f.restype, f.argtypes = result, args
    return lib


def _c(text: str) -> bytes:
    return text.replace("\0", "").encode("utf-8", "replace")


class Engine:
    """A compiled set of lists. Freed when the last reference goes, so a swap never pulls it from under a check."""

    _lib: ctypes.CDLL | None = None

    def __init__(self, handle: int | None):
        if not handle:
            raise ValueError("the ad-block engine could not be created")
        self._handle = handle

    @classmethod
    def lib(cls) -> ctypes.CDLL:
        if Engine._lib is None:
            Engine._lib = _load_library()
        return Engine._lib

    @classmethod
    def from_rules(cls, rules: str, trusted: str = "") -> Engine:
        return cls(cls.lib().dog_engine_new(_c(rules), _c(trusted)))

    @classmethod
    def deserialize(cls, data: bytes) -> Engine:
        return cls(cls.lib().dog_engine_deserialize(data, len(data)))

    def __del__(self):
        if handle := getattr(self, "_handle", None):
            self._lib.dog_engine_free(handle)

    def _take(self, pointer: int | None) -> str:
        if not pointer:
            return ""
        try:
            return ctypes.string_at(pointer).decode("utf-8", "replace")
        finally:
            self._lib.dog_string_free(pointer)

    def serialize(self) -> bytes:
        size = ctypes.c_size_t()
        pointer = self._lib.dog_engine_serialize(self._handle, ctypes.byref(size))
        if not pointer:
            return b""
        try:
            return ctypes.string_at(pointer, size.value)
        finally:
            self._lib.dog_buffer_free(pointer, size)

    def use_resources(self, resources_json: str) -> bool:
        return self._lib.dog_engine_use_resources_json(self._handle, _c(resources_json))

    def check(self, url: str, page: str, kind: str) -> tuple[int, str]:
        """(ALLOW, BLOCK or REDIRECT, the data: URL to answer with)."""
        redirect = ctypes.c_void_p()
        code = self._lib.dog_engine_check(self._handle, _c(url), _c(page), _c(kind), ctypes.byref(redirect))
        return code, self._take(redirect.value)

    def cosmetic(self, url: str) -> dict:
        """hide_selectors, procedural_actions, exceptions, injected_script and generichide for a page."""
        return json.loads(self._take(self._lib.dog_engine_url_cosmetic_resources(self._handle, _c(url))) or "{}")

    def generic_selectors(self, classes: list[str], ids: list[str], exceptions: list[str]) -> list[str]:
        args = [_c(json.dumps(a)) for a in (classes, ids, exceptions)]
        return json.loads(self._take(self._lib.dog_engine_hidden_class_id_selectors(self._handle, *args)) or "[]")


def _download(url: str) -> str:
    request = urllib.request.Request(url, headers={"User-Agent": "DogBrowser"})
    with urllib.request.urlopen(request, timeout=60) as response:
        return response.read().decode("utf-8")


class Adblocker:
    def __init__(self, cache: Path, enabled: bool, on_change: Callable[[], None] = lambda: None):
        """on_change is called from the worker thread when a new engine is in use."""
        self.enabled = enabled
        self.engine: Engine | None = None
        self.error: str | None = None
        self._cache = cache
        self._on_change = on_change
        self._busy = threading.Lock()

    def start(self) -> None:
        """Loads the cached engine now, and refreshes it in the background if it is old. Off means no downloads."""
        if not self.enabled:
            return
        if self.engine is None:
            self._load_cached()
        if self.engine is None or time.time() - self.updated_at > REFRESH_SECONDS:
            threading.Thread(target=self.refresh, name="adblock-lists", daemon=True).start()

    @property
    def updated_at(self) -> float:
        try:
            return (self._cache / "engine.dat").stat().st_mtime
        except OSError:
            return 0.0

    def _load_cached(self) -> None:
        try:
            if (self._cache / "engine.version").read_text() != ENGINE_FORMAT:
                return
            engine = Engine.deserialize((self._cache / "engine.dat").read_bytes())
        except (OSError, ValueError):
            return
        self._load_resources(engine)
        self.engine = engine

    def refresh(self) -> None:
        if not self._busy.acquire(blocking=False):
            return
        try:
            self._cache.mkdir(parents=True, exist_ok=True)
            texts = [(source, self._fetch(source)) for source in LISTS]
            if not any(text for _, text in texts):
                raise OSError("nenhuma lista de bloqueio pôde ser baixada")
            # Older versions downloaded this file every day.
            (self._cache / "resources.json").unlink(missing_ok=True)
            engine = Engine.from_rules(
                "\n".join(t for s, t in texts if t and not s.trusted), "\n".join(t for s, t in texts if t and s.trusted)
            )
            self._load_resources(engine)
            self._write("engine.dat", engine.serialize())
            self._write("engine.version", ENGINE_FORMAT.encode())
            self.engine, self.error = engine, None
            self._on_change()
        except (OSError, ValueError) as e:
            self.error = str(e)
            log.warning("ad-block lists: %s", e)
        finally:
            self._busy.release()

    def _write(self, name: str, data: bytes) -> None:
        temp = self._cache / f"{name}.{os.getpid()}.tmp"  # a private window shares this folder with its profile
        temp.write_bytes(data)
        os.replace(temp, self._cache / name)

    def _fetch(self, source: FilterList) -> str | None:
        """The list from the network, or the last copy that downloaded."""
        for url in source.urls:
            try:
                if text := _download(url):
                    self._write(source.id, text.encode())
                    return text
            except (OSError, ValueError) as e:
                log.info("%s: %s", url, e)
        try:
            return (self._cache / source.id).read_text("utf-8")
        except OSError:
            return None

    def _load_resources(self, engine: Engine) -> None:
        """Scriptlets and redirect bodies are not part of a serialized engine. Each call replaces them all, so merge."""
        merged = []
        for name in RESOURCES:
            try:
                merged += json.loads(data_file(name).read_text("utf-8"))
            except (OSError, ValueError) as e:
                log.info("ad-block resources: %s", e)
        if merged:
            engine.use_resources(json.dumps(merged))
