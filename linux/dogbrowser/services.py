"""Around the browser: sync timing, the .conf link, updates, being the default browser, and other profiles."""

from __future__ import annotations

import hashlib
import json
import logging
import os
import re
import shlex
import shutil
import socket
import sys
import time
from dataclasses import replace
from pathlib import Path

from PySide6.QtCore import QFileSystemWatcher, QLockFile, QObject, QProcess, QTimer, QUrl, Signal
from PySide6.QtNetwork import QNetworkAccessManager, QNetworkReply, QNetworkRequest

from . import __version__
from .core import conf
from .core.profiles import Profile, Profiles
from .core.store import Store
from .core.sync import FolderSync

log = logging.getLogger(__name__)

RELEASE_API = "https://api.github.com/repos/mtgr18977/dogbrowser/releases/latest"
PACKAGE = "DogBrowser-linux-x86_64.pkg.tar.zst"
DESKTOP_FILE = "dogbrowser.desktop"
INSTALLED_AT = Path("/usr/lib/dogbrowser")


class SyncController(QObject):
    """Pulls at start, when another computer's file changes and every 5 minutes; pushes 3 s after a local change."""

    merged = Signal()
    settings_changed = Signal()

    def __init__(self, device_id: str, trails, sites, store, parent=None):
        super().__init__(parent)
        self._device_id, self._trails, self._sites, self._store = device_id, trails, sites, store
        self.sync: FolderSync | None = None
        self.error: str | None = None
        self.devices = 0
        self._watcher = QFileSystemWatcher(self)
        self._push_timer = QTimer(self, singleShot=True, interval=3000, timeout=self.push)
        self._pull_timer = QTimer(self, singleShot=True, interval=2000, timeout=self.pull)
        self._periodic = QTimer(self, interval=300_000, timeout=self.sync_now)
        self._watcher.directoryChanged.connect(lambda _: self._pull_timer.start())

    def start(self) -> None:
        if folder := self._store.get("sync.folder"):
            self.enable(folder)

    def enable(self, folder: str) -> None:
        self._stop()
        self._store.set("sync.folder", folder)
        self.sync = FolderSync(folder, self._device_id, socket.gethostname(), self._trails, self._sites, self._store,
                               lambda key: self.settings_changed.emit())  # fmt: skip
        self.sync_now()
        self._watcher.addPath(folder)
        self._periodic.start()

    def disable(self) -> None:
        self._stop()
        self._store.set("sync.folder", "")

    def _stop(self) -> None:
        for t in (self._push_timer, self._pull_timer, self._periodic):
            t.stop()
        if paths := self._watcher.directories():
            self._watcher.removePaths(paths)
        self.sync = None

    def schedule_push(self) -> None:
        if self.sync:
            self._push_timer.start()

    def sync_now(self) -> None:
        self.pull()
        self.push()

    def pull(self) -> None:
        if self.sync:
            result = self.sync.pull()
            self.devices = result.devices
            if result.changed:
                self.merged.emit()
                self.schedule_push()  # pass it on, so a third computer gets it

    def push(self) -> None:
        if self.sync:
            try:
                self.sync.push()
                self.error = None
            except OSError as e:
                self.error = e.strerror or str(e)
                log.warning("sync: %s", e)

    def finish(self) -> None:
        """At exit: write what is still waiting."""
        if self._push_timer.isActive():
            self.push()


class ConfLink(QObject):
    """Keeps Dog and one .conf file in step: reads the file when it changes, writes it 1.5 s after a change here."""

    applied = Signal(list)  # the file changed settings here; its warnings

    def __init__(self, store, sites, parent=None, profile_name: str = ""):
        super().__init__(parent)
        self._store, self._sites = store, sites
        self.profile_name = profile_name
        self._reading = False
        self.error: str | None = None
        self._watcher = QFileSystemWatcher(self)
        self._read_timer = QTimer(self, singleShot=True, interval=500, timeout=self.read_if_changed)
        self._write_timer = QTimer(self, singleShot=True, interval=1500, timeout=self.write)
        self._watcher.fileChanged.connect(lambda _: self._read_timer.start())
        self._watcher.directoryChanged.connect(lambda _: self._read_timer.start())
        store.setting_written = self._setting_written

    @property
    def path(self) -> Path | None:
        text = self._store.get("conf.path")
        return Path(text) if text else None

    def start(self) -> None:
        if self.path:
            self._watch()
            self.read_if_changed()

    def link(self, path: Path) -> list[str]:
        """Loads the file if it has settings, or creates it. Raises OSError or ValueError and links nothing."""
        warnings: list[str] = []
        text = path.read_text("utf-8-sig") if path.exists() else ""
        if text.strip():
            data = conf.parse(text)
            if not data.settings and not data.sites:  # some other file: the next change here would overwrite it
                raise ValueError("o arquivo não tem configurações do Dog")
            warnings = self.apply(data)
        else:
            self._export(path)
        self._store.set("conf.path", str(path))
        self._store.set("conf.syncedAt", path.stat().st_mtime_ns)
        self.error = None
        self._watch()
        return warnings

    def unlink(self) -> None:
        self._write_timer.stop()
        self._store.set("conf.path", "")
        self.error = None
        self._watch()

    def apply(self, data: conf.ConfData) -> list[str]:
        """Takes the settings and site rules of a .conf, touching only what is different."""
        self._reading = True
        try:
            for key, value in data.settings.items():
                if self._store.get(key) != value:
                    self._store.set(key, value)
            known = {r.domain: replace(r, updated_at=0) for r in self._sites.user_rules}
            for rule in data.sites:
                if known.get(rule.domain) != rule:
                    self._sites.set(rule)
        finally:
            self._reading = False
        return data.warnings

    def read_if_changed(self) -> None:
        path = self.path
        if not path:
            return
        self._watch()  # editors replace the file, which ends the watch on the old one
        try:
            modified = str(path.stat().st_mtime_ns)
            if modified == self._store.get("conf.syncedAt"):
                return
            data = conf.parse(path.read_text("utf-8-sig"))
        except FileNotFoundError:
            return  # a folder that is not mounted now, or an editor half way through saving
        except (OSError, ValueError) as e:
            self._failed(e)
            return
        self.error = None
        self._write_timer.stop()  # the file is newer than what was waiting
        self._store.set("conf.syncedAt", modified)
        self.applied.emit(self.apply(data))

    def changed(self) -> None:
        """A setting or a site rule changed here."""
        if self.path and not self._reading:
            self._write_timer.start()

    def _setting_written(self, key: str) -> None:
        if key in conf.SETTING_KEYS:
            self.changed()

    def write(self) -> None:
        path = self.path
        if not path:
            return
        try:
            self._export(path)
            self._store.set("conf.syncedAt", path.stat().st_mtime_ns)
            self.error = None
        except OSError as e:
            self._failed(e)  # the next change tries again

    def text(self) -> str:
        return conf.export(self._store.get, self._sites.user_rules, self.profile_name)

    def _export(self, path: Path) -> None:
        path = path.resolve()  # a dotfiles link stays a link
        temp = path.with_name(path.name + ".tmp")
        try:
            temp.write_text(self.text(), encoding="utf-8")
            os.replace(temp, path)
        finally:
            temp.unlink(missing_ok=True)

    def _failed(self, e: Exception) -> None:
        self.error = getattr(e, "strerror", None) or str(e)
        log.warning("conf: %s", e)

    def _watch(self) -> None:
        if old := self._watcher.files() + self._watcher.directories():
            self._watcher.removePaths(old)
        if self.path:
            real = self.path.resolve()
            self._watcher.addPaths([str(p) for p in (real.parent, real) if p.exists()])

    def finish(self) -> None:
        """At exit: write what is still waiting."""
        if self._write_timer.isActive():
            self.write()


def _version(text: str) -> tuple[int, ...]:
    return tuple(int(n) for n in re.findall(r"\d+", text)[:3])


class Updater(QObject):
    """Asks GitHub for a new release once a day. Installing is pacman's job, in a terminal the user sees."""

    available = Signal(str)  # version
    message = Signal(str)

    def __init__(self, store, download_dir: Path, parent=None):
        super().__init__(parent)
        self._store, self._dir = store, download_dir
        self._net = QNetworkAccessManager(self)
        self._asset: dict | None = None
        self._version = ""

    def start(self) -> None:
        try:
            last = float(self._store.get("update.lastCheckUnix") or 0)
        except ValueError:
            last = 0.0
        if self._store.get_bool("update.auto") and INSTALLED_AT.exists() and time.time() - last > 86_400:
            self.check(quiet=True)

    def _get(self, url: str) -> QNetworkReply:
        request = QNetworkRequest(QUrl(url))
        request.setHeader(QNetworkRequest.KnownHeaders.UserAgentHeader, "DogBrowser/" + __version__)
        return self._net.get(request)

    def check(self, quiet: bool = False) -> None:
        reply = self._get(RELEASE_API)
        reply.finished.connect(lambda: self._checked(reply, quiet))

    def _checked(self, reply: QNetworkReply, quiet: bool) -> None:
        reply.deleteLater()
        try:
            if reply.error() != QNetworkReply.NetworkError.NoError:
                raise ValueError(reply.errorString())
            release = json.loads(reply.readAll().data())
            version = str(release["tag_name"]).lstrip("v")
            asset = next((a for a in release["assets"] if a["name"] == PACKAGE), None)
        except (ValueError, KeyError, TypeError) as e:
            if not quiet:
                self.message.emit(f"Não deu para procurar atualizações: {e}")
            return
        self._store.set("update.lastCheckUnix", int(time.time()))
        if asset and _version(version) > _version(__version__):
            self._asset, self._version = asset, version
            self.available.emit(version)
        elif not quiet:
            self.message.emit(f"O Dog já está na versão mais nova ({__version__}).")

    def download(self) -> None:
        """Downloads the package, checks it against the SHA-256 GitHub publishes, and opens pacman."""
        url, digest = str(self._asset.get("browser_download_url")), str(self._asset.get("digest") or "")
        if not url.startswith("https://github.com/") or not digest.startswith("sha256:"):
            self.message.emit("O release não traz a verificação do arquivo. Baixe pela página de releases.")
            return
        self.message.emit("Baixando a atualização…")
        reply = self._get(url)
        reply.finished.connect(lambda: self._downloaded(reply, digest.removeprefix("sha256:")))

    def _downloaded(self, reply: QNetworkReply, sha256: str) -> None:
        reply.deleteLater()
        data = reply.readAll().data()
        if reply.error() != QNetworkReply.NetworkError.NoError:
            self.message.emit(f"O download falhou: {reply.errorString()}")
            return
        if hashlib.sha256(data).hexdigest() != sha256:
            self.message.emit("O arquivo baixado não confere com o do GitHub. Nada foi instalado.")
            return
        self._dir.mkdir(parents=True, exist_ok=True)
        path = self._dir / PACKAGE
        path.write_bytes(data)
        command = f"sudo pacman -U {shlex.quote(str(path))}"
        terminal = shutil.which("xdg-terminal-exec")
        script = command + ' && echo "Pronto. Feche e abra o Dog Browser." ; read -rp "Enter fecha esta janela. "'
        if terminal and QProcess.startDetached(terminal, ["bash", "-c", script])[0]:
            self.message.emit(f"Confirme a versão {self._version} no terminal que abriu.")
        else:
            self.message.emit(f"Para instalar, rode no terminal: {command}")


def is_default_browser() -> bool:
    p = QProcess()
    p.start("xdg-settings", ["check", "default-web-browser", DESKTOP_FILE])
    return p.waitForFinished(3000) and p.readAllStandardOutput().data().strip() == b"yes"


def make_default_browser() -> bool:
    p = QProcess()
    p.start("xdg-settings", ["set", "default-web-browser", DESKTOP_FILE])
    p.waitForFinished(5000)
    return is_default_browser()


def profile_lock(data_dir: Path) -> QLockFile:
    """Held by the Dog that has this profile open. Only a dead process makes it stale, never its age."""
    lock = QLockFile(str(data_dir / "dog.lock"))
    lock.setStaleLockTime(0)
    return lock


def relaunch(profiles: Profiles, profile: Profile, private: bool = False) -> tuple[str, list[str]]:
    """The command that starts this same Dog again, for a profile or for a private window with its settings."""
    program, *args = sys.orig_argv[: len(sys.orig_argv) - len(sys.argv) + 1]
    if profiles.cache_root.parent == profiles.data_root:  # only --data-dir puts one inside the other
        args += ["--data-dir", str(profiles.data_root)]
    return program, [*args, "--profile", profile.id, *["--incognito"] * private]


def open_profile(profiles: Profiles, profile: Profile, private: bool = False) -> bool:
    """If the profile is already open, its window comes forward. A private window is always a new one."""
    started, _ = QProcess.startDetached(*relaunch(profiles, profile, private))
    return started


def has_passwords(profiles: Profiles, profile: Profile) -> bool:
    """Whether it ever saved one. Asking the keyring instead could make it want its password for nothing."""
    path = profiles.data_dir(profile) / "dog.db"
    if not path.exists():
        return False
    store = Store(path)
    try:
        return store.get_bool("passwords.used", False)
    finally:
        store.close()


def delete_profile(profiles: Profiles, profile: Profile) -> None:
    """Raises OSError if it is open or a folder cannot be deleted."""
    folder = profiles.data_dir(profile)
    lock = profile_lock(folder)
    if folder.exists() and not lock.tryLock(100):
        raise OSError(f"Feche a janela do perfil {profile.name} e tente de novo.")
    profiles.delete(profile)
