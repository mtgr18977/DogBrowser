"""The side panel with the history or the downloads, next to the Farejadas."""

from __future__ import annotations

import os
from datetime import datetime

from PySide6.QtCore import QObject, QSize, Qt, QTimer, QUrl, Signal
from PySide6.QtGui import QDesktopServices
from PySide6.QtWebEngineCore import QWebEngineDownloadRequest
from PySide6.QtWidgets import (
    QFrame,
    QHBoxLayout,
    QLabel,
    QLineEdit,
    QListWidget,
    QListWidgetItem,
    QMenu,
    QProgressBar,
    QPushButton,
    QToolButton,
    QVBoxLayout,
    QWidget,
)  # fmt: skip

from .core import stamp
from .core.store import Download, DownloadState, Store
from .core.urls import host_of
from .theme import Theme, icon


def size_text(n: int) -> str:
    size = float(n)
    for unit in ("B", "KB", "MB", "GB"):
        if size < 1024 or unit == "GB":
            break
        size /= 1024
    return f"{size:.0f} {unit}" if unit == "B" else f"{size:.1f} {unit}".replace(".", ",")


def day_text(day: datetime, today: datetime) -> str:
    days = (today.date() - day.date()).days
    return {0: "Hoje", 1: "Ontem"}.get(days, day.strftime("%d/%m/%Y"))


class ElidedLabel(QLabel):
    """A one-line label that shortens its text instead of widening the panel."""

    def __init__(self, text: str = "", name: str = "", mode=Qt.TextElideMode.ElideRight):
        super().__init__()
        self._full, self._mode = "", mode
        self.setObjectName(name)
        self.setTextFormat(Qt.TextFormat.PlainText)
        self.setMinimumWidth(20)
        self.set_text(text)

    def set_text(self, text: str) -> None:
        self._full = text.replace("\n", " ")
        self.setToolTip(text)
        self._fit()

    def _fit(self) -> None:
        self.setText(self.fontMetrics().elidedText(self._full, self._mode, max(0, self.width() - 2)))

    def resizeEvent(self, e) -> None:
        super().resizeEvent(e)
        self._fit()

    def sizeHint(self) -> QSize:
        return QSize(self.fontMetrics().horizontalAdvance(self._full) + 4, super().sizeHint().height())

    def minimumSizeHint(self) -> QSize:
        return QSize(20, super().minimumSizeHint().height())


class SidePanel(QFrame):
    closed = Signal()

    def __init__(self, title: str, theme: Theme, parent=None):
        super().__init__(parent)
        self.setObjectName("panel")
        self.theme = theme
        self.layout_ = QVBoxLayout(self)
        self.layout_.setContentsMargins(4, 10, 8, 8)
        self.header = QHBoxLayout()
        label = QLabel(title)
        label.setObjectName("panelTitle")
        self.header.addWidget(label, 1)
        self.close_button = QToolButton(toolTip="Fechar", clicked=self.closed.emit)
        self.header.addWidget(self.close_button)
        self.layout_.addLayout(self.header)
        theme.changed.connect(self.restyle)

    def restyle(self) -> None:
        self.close_button.setIcon(icon("stop", self.theme.palette.muted))

    def keyPressEvent(self, e) -> None:
        if e.key() == Qt.Key.Key_Escape:
            self.closed.emit()
        else:
            super().keyPressEvent(e)


class HistoryPanel(SidePanel):
    opened = Signal(str)

    def __init__(self, store: Store, theme: Theme, parent=None):
        super().__init__("Histórico", theme, parent)
        self.store = store
        clear = QPushButton("Limpar")
        menu = QMenu(clear)
        menu.addAction("Última hora", lambda: self._clear(stamp.now() - 3600 * stamp.TICKS_PER_SECOND))
        menu.addAction("Hoje", lambda: self._clear(self._midnight()))
        menu.addAction("Tudo", lambda: self._clear(0))
        clear.setMenu(menu)
        self.header.insertWidget(1, clear)
        self.search = QLineEdit(placeholderText="Buscar no histórico", clearButtonEnabled=True)
        self.search.textChanged.connect(self.refresh)
        self.layout_.addWidget(self.search)
        self.list = QListWidget(horizontalScrollBarPolicy=Qt.ScrollBarPolicy.ScrollBarAlwaysOff)
        self.list.itemActivated.connect(self._open)
        self.list.itemClicked.connect(self._open)
        self.list.setContextMenuPolicy(Qt.ContextMenuPolicy.CustomContextMenu)
        self.list.customContextMenuRequested.connect(self._menu)
        self.layout_.addWidget(self.list, 1)
        self.restyle()

    @staticmethod
    def _midnight() -> int:
        now = datetime.now()
        since = now - now.replace(hour=0, minute=0, second=0, microsecond=0)
        return stamp.now() - int(since.total_seconds() * stamp.TICKS_PER_SECOND)

    def refresh(self) -> None:
        self.list.clear()
        today, last_day = datetime.now().astimezone(), None
        for v in self.store.history(self.search.text()):
            when = stamp.to_local(v.visited_at)
            if (day := day_text(when, today)) != last_day:
                last_day = day
                header = QListWidgetItem(day, self.list)
                header.setFlags(Qt.ItemFlag.NoItemFlags)
                header.setSizeHint(QSize(0, 34))
            item = QListWidgetItem(self.list)
            item.setData(Qt.ItemDataRole.UserRole, v)
            item.setData(Qt.ItemDataRole.AccessibleTextRole, v.title or v.url)
            item.setToolTip(f"{v.title}\n{v.url}")
            item.setSizeHint(QSize(0, 46))
            box = QWidget(objectName="historyRow")
            col = QVBoxLayout(box)
            col.setContentsMargins(6, 4, 6, 4)
            col.setSpacing(0)
            col.addWidget(ElidedLabel(v.title or v.url))
            col.addWidget(ElidedLabel(f"{when:%H:%M} · {host_of(v.url) or v.url}", "muted"))
            box.setAttribute(Qt.WidgetAttribute.WA_TransparentForMouseEvents)
            self.list.setItemWidget(item, box)
        if last_day is None:
            QListWidgetItem("Nada encontrado." if self.search.text() else "Nenhuma visita ainda.", self.list).setFlags(
                Qt.ItemFlag.NoItemFlags
            )

    def _open(self, item: QListWidgetItem) -> None:
        if visit := item.data(Qt.ItemDataRole.UserRole):
            self.opened.emit(visit.url)

    def _menu(self, pos) -> None:
        item = self.list.itemAt(pos)
        visit = item.data(Qt.ItemDataRole.UserRole) if item else None
        if visit:
            menu = QMenu(self)
            menu.addAction("Abrir", lambda: self.opened.emit(visit.url))
            menu.addAction("Apagar do histórico", lambda: (self.store.delete_visit(visit.id), self.refresh()))
            menu.exec(self.list.mapToGlobal(pos))

    def _clear(self, since: int) -> None:
        self.store.clear_history(since)
        self.refresh()


class DownloadManager(QObject):
    """Follows Chromium's downloads and keeps the list in dog.db."""

    changed = Signal()
    started = Signal(str)
    finished = Signal(str)

    def __init__(self, store: Store, folder: str, parent=None):
        super().__init__(parent)
        self.store, self.folder = store, folder
        store.end_interrupted_downloads()
        self.items: list[Download] = store.downloads()
        self.live: dict[int, QWebEngineDownloadRequest] = {}
        self._tick = QTimer(self, singleShot=True, interval=250, timeout=self.changed.emit)

    def add(self, request: QWebEngineDownloadRequest) -> None:
        if request.isSavePageDownload() and request.state() != request.DownloadState.DownloadRequested:
            return
        os.makedirs(self.folder, exist_ok=True)
        request.setDownloadDirectory(self.folder)  # Chromium then picks a name that does not overwrite
        d = Download(0, request.url().toString()[:2000], self._path(request), max(request.totalBytes(), 0), 0,
                     DownloadState.IN_PROGRESS, stamp.now())  # fmt: skip
        self.store.save_download(d)
        self.items.insert(0, d)
        self.live[d.id] = request
        request.stateChanged.connect(lambda _: self._update(d, request))
        request.isPausedChanged.connect(lambda: self._update(d, request))
        request.receivedBytesChanged.connect(lambda: self._progress(d, request))
        request.accept()
        self.changed.emit()
        self.started.emit(os.path.basename(d.path))

    @staticmethod
    def _path(request) -> str:
        return os.path.join(request.downloadDirectory(), request.downloadFileName())

    def _progress(self, d: Download, request) -> None:
        d.received, d.total = request.receivedBytes(), max(request.totalBytes(), 0)
        if not self._tick.isActive():
            self._tick.start()

    def _update(self, d: Download, request) -> None:
        s = request.DownloadState
        state = request.state()
        d.path, d.received, d.total = self._path(request), request.receivedBytes(), max(request.totalBytes(), 0)
        if state == s.DownloadCompleted:
            d.state = DownloadState.COMPLETED
        elif state == s.DownloadCancelled:
            d.state, d.error = DownloadState.INTERRUPTED, "Cancelado"
        elif state == s.DownloadInterrupted:
            d.state, d.error = DownloadState.INTERRUPTED, request.interruptReasonString() or "Falhou"
        else:
            d.state = DownloadState.PAUSED if request.isPaused() else DownloadState.IN_PROGRESS
        self.store.save_download(d)
        if d.state >= DownloadState.COMPLETED:
            self.live.pop(d.id, None)
        if d.state == DownloadState.COMPLETED:
            self.finished.emit(os.path.basename(d.path))
        self.changed.emit()

    def clear(self) -> None:
        self.store.clear_downloads()
        self.items = [d for d in self.items if d.id in self.live]
        self.changed.emit()


class DownloadsPanel(SidePanel):
    def __init__(self, manager: DownloadManager, theme: Theme, parent=None):
        super().__init__("Downloads", theme, parent)
        self.manager = manager
        self.header.insertWidget(1, QPushButton("Limpar lista", clicked=manager.clear))
        self.list = QListWidget(horizontalScrollBarPolicy=Qt.ScrollBarPolicy.ScrollBarAlwaysOff)
        self.list.setSelectionMode(QListWidget.SelectionMode.NoSelection)
        self.list.setVerticalScrollMode(QListWidget.ScrollMode.ScrollPerPixel)
        self.layout_.addWidget(self.list, 1)
        self._rows: dict[int, tuple[QLabel, QProgressBar]] = {}
        self._shape: list[tuple] = []
        manager.changed.connect(lambda: self.isVisible() and self.refresh())
        self.restyle()

    def refresh(self) -> None:
        items = self.manager.items
        shape = [(d.id, d.state) for d in items]
        if shape != self._shape or not items:
            self._shape = shape
            self._build(items)
        for d in items:
            label, bar = self._rows[d.id]
            label.set_text(self._status(d))
            bar.setRange(0, 1000 if d.total else 0)
            bar.setValue(int(1000 * d.received / d.total) if d.total else 0)

    @staticmethod
    def _status(d: Download) -> str:
        site = host_of(d.url) or "arquivo"
        if d.state == DownloadState.COMPLETED:
            missing = "" if os.path.exists(d.path) else " · não está mais na pasta"
            return f"{size_text(d.total or d.received)} · {site}{missing}"
        if d.state == DownloadState.INTERRUPTED:
            return f"{d.error or 'Interrompido'} · {site}"
        done = size_text(d.received) + (f" de {size_text(d.total)}" if d.total else "")
        return ("Pausado · " if d.state == DownloadState.PAUSED else "") + f"{done} · {site}"

    def _build(self, items: list[Download]) -> None:
        self.list.clear()
        self._rows.clear()
        if not items:
            QListWidgetItem("Nenhum download ainda.", self.list).setFlags(Qt.ItemFlag.NoItemFlags)
        for d in items:
            box = QWidget()
            col = QVBoxLayout(box)
            col.setContentsMargins(6, 8, 6, 8)
            col.setSpacing(4)
            col.addWidget(ElidedLabel(os.path.basename(d.path), mode=Qt.TextElideMode.ElideMiddle))
            status, bar = ElidedLabel("", "muted"), QProgressBar(textVisible=False)
            col.addWidget(status)
            active = d.state < DownloadState.COMPLETED
            bar.setVisible(active)
            col.addWidget(bar)
            buttons = QHBoxLayout()
            request = self.manager.live.get(d.id)
            if request is not None:
                paused = d.state == DownloadState.PAUSED
                buttons.addWidget(QPushButton("Continuar" if paused else "Pausar",
                                              clicked=request.resume if paused else request.pause))  # fmt: skip
                buttons.addWidget(QPushButton("Cancelar", clicked=request.cancel))
            elif d.state == DownloadState.COMPLETED and os.path.exists(d.path):
                path = d.path
                buttons.addWidget(QPushButton("Abrir", clicked=lambda _=False, p=path: self._open(p)))
                buttons.addWidget(
                    QPushButton("Mostrar na pasta", clicked=lambda _=False, p=path: self._open(os.path.dirname(p)))
                )
            buttons.addStretch(1)
            if buttons.count() > 1:
                col.addLayout(buttons)
            item = QListWidgetItem(self.list)
            item.setSizeHint(QSize(0, box.sizeHint().height()))
            self.list.setItemWidget(item, box)
            self._rows[d.id] = (status, bar)

    @staticmethod
    def _open(path: str) -> None:
        QDesktopServices.openUrl(QUrl.fromLocalFile(path))
