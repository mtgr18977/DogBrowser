"""Starts Dog, or hands the address to the Dog that is already open."""

from __future__ import annotations

import argparse
import logging
import os
import signal
import sys
from pathlib import Path

from PySide6.QtCore import QLibraryInfo, QLocale, QProcess, QTimer, QTranslator
from PySide6.QtGui import QIcon
from PySide6.QtNetwork import QLocalServer, QLocalSocket
from PySide6.QtWidgets import QApplication

from . import __version__
from .core import widevine
from .core.profiles import DEFAULT_ID, Profiles
from .core.urls import from_args, from_typed
from .resources import data_file
from .services import profile_lock

FLAGS = "QTWEBENGINE_CHROMIUM_FLAGS"


def _dir(variable: str, fallback: str) -> Path:
    base = os.environ.get(variable, "")
    return Path(base if os.path.isabs(base) else Path.home() / fallback) / "dogbrowser"


def _refuse(text: str) -> int:
    """Says why nothing opened, also to who started Dog from a key or a menu."""
    print(text, file=sys.stderr)
    QProcess.startDetached("notify-send", ["--app-name=Dog Browser", "--icon=dogbrowser", "--", "Dog Browser", text])
    return 2


def _hand_over(socket_path: str, url: str | None) -> bool:
    """True if a running Dog took the address."""
    socket = QLocalSocket()
    socket.connectToServer(socket_path)
    if not socket.waitForConnected(2000):
        return False
    socket.write((url or "").encode() + b"\n")
    return socket.waitForBytesWritten(2000)


def _listen(socket_path: str, window) -> QLocalServer:
    server = QLocalServer(window)
    server.setSocketOptions(QLocalServer.SocketOption.UserAccessOption)
    QLocalServer.removeServer(socket_path)  # left by a crash: the lock file says nobody is using it

    def connected() -> None:
        socket = server.nextPendingConnection()
        socket.disconnected.connect(socket.deleteLater)

        def read() -> None:
            if socket.canReadLine():
                url = from_args([socket.readLine().data().decode("utf-8", "replace").strip()])
                if url:
                    window.open_url(url)
                window.activateWindow()
                window.raise_()

        socket.readyRead.connect(read)
        read()

    server.newConnection.connect(connected)
    server.listen(socket_path)
    return server


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="dogbrowser", description="Dog Browser: navegação em farejadas, sem abas.")
    parser.add_argument("url", nargs="*", help="endereço ou página .html para abrir")
    parser.add_argument("--profile", metavar="NOME", help="abre outro perfil, pelo nome ou pelo id")
    parser.add_argument("--data-dir", type=Path, help="usa outra pasta para dados e cache")
    parser.add_argument("--debug", action="store_true", help="mostra mensagens no terminal")
    parser.add_argument("--version", action="version", version=f"Dog Browser {__version__}")
    # The name Chromium uses, which is also what Omarchy's private-browser key passes.
    parser.add_argument("--incognito", action="store_true", help="abre uma janela anônima")
    parser.add_argument("--smoke-test", metavar="ARQUIVO", help=argparse.SUPPRESS)
    parser.add_argument("--screenshots", metavar="PASTA", help=argparse.SUPPRESS)
    args = parser.parse_args(argv)
    logging.basicConfig(level=logging.DEBUG if args.debug else logging.WARNING, format="%(name)s: %(message)s")

    root = args.data_dir.absolute() if args.data_dir else _dir("XDG_DATA_HOME", ".local/share")
    cache_root = root / "cache" if args.data_dir else _dir("XDG_CACHE_HOME", ".cache")
    root.mkdir(parents=True, exist_ok=True, mode=0o700)
    cache_root.mkdir(parents=True, exist_ok=True, mode=0o700)
    profiles = Profiles(root, cache_root)
    profile = profiles.find(args.profile or DEFAULT_ID)
    if not profile:  # never the default in its place: a link for work would open with the personal logins
        return _refuse(f"O Dog não tem um perfil chamado {args.profile}. Nada foi aberto.")
    data, cache = profiles.data_dir(profile), profiles.cache_dir(profile)
    data.mkdir(parents=True, exist_ok=True, mode=0o700)
    cache.mkdir(parents=True, exist_ok=True, mode=0o700)

    has_display = os.environ.get("WAYLAND_DISPLAY") or os.environ.get("DISPLAY")
    if has_display and "KDE" not in os.environ.get("XDG_CURRENT_DESKTOP", ""):
        # The GTK integration is what lets pages see our light/dark choice (prefers-color-scheme),
        # and it brings the desktop's own file dialogs and fonts.
        os.environ["QT_QPA_PLATFORMTHEME"] = "gtk3"

    module = widevine.find(Path.home())
    os.environ[FLAGS] = widevine.with_flag(os.environ.get(FLAGS, ""), module)  # read when the engine starts

    from .web import register_scheme

    register_scheme()
    app = QApplication(sys.argv[:1])
    app.setApplicationName("dogbrowser")
    app.setApplicationDisplayName("Dog Browser")
    app.setDesktopFileName("dogbrowser")
    app.setWindowIcon(QIcon(str(data_file("dogbrowser.png"))))
    app.setStyle("Fusion")
    for name in ("qtbase", "qtwebengine"):
        translator = QTranslator(app)
        folder = QLibraryInfo.path(QLibraryInfo.LibraryPath.TranslationsPath)
        if translator.load(QLocale("pt_BR"), name, "_", folder):
            app.installTranslator(translator)

    url = from_args(args.url) or (from_typed(" ".join(args.url)) if args.url else None)
    socket_path, lock = str(data / "dog.sock"), profile_lock(data)
    # A private window writes nothing here, so it does not need the profile for itself. Each one starts clean.
    if not args.incognito and not lock.tryLock(100):
        if _hand_over(socket_path, url):
            return 0
        print("O Dog já está aberto, mas não respondeu.", file=sys.stderr)
        return 1

    from .window import MainWindow

    window = MainWindow(profiles, profile, private=args.incognito)
    server = None if args.incognito else _listen(socket_path, window)
    window.show()
    if args.smoke_test or args.screenshots:
        from . import tours

        tours.start(window, args.smoke_test, args.screenshots)
    else:
        QTimer.singleShot(0, lambda: window.start(url))

    # Ctrl+C in the terminal closes the window in order. Python only sees signals between Qt events.
    signal.signal(signal.SIGINT, lambda *_: window.close())
    signal.signal(signal.SIGTERM, lambda *_: window.close())
    heartbeat = QTimer(interval=500)
    heartbeat.timeout.connect(lambda: None)
    heartbeat.start()

    code = app.exec()
    if server:
        server.close()
    window.shutdown()
    window.deleteLater()
    app.processEvents()
    window.store.close()
    lock.unlock()  # does nothing if this window never held it
    return code
