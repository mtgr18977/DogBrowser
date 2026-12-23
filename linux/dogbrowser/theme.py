"""Colors, icons and the style sheet. Light, dark, or whatever the desktop uses."""

from __future__ import annotations

import os
import shutil
from functools import cache

from PySide6.QtCore import QByteArray, QObject, QProcess, QRectF, Qt, Signal
from PySide6.QtGui import QColor, QGuiApplication, QIcon, QPainter, QPalette, QPixmap
from PySide6.QtSvg import QSvgRenderer

from .core.appearance import Palette, palette

# 16x16, drawn with 1.4 px strokes.
_ICONS = {
    "back": '<path d="M13 8H3.5M7.5 3.5 3 8l4.5 4.5"/>',
    "reload": '<path d="M13 8a5 5 0 1 1-1.6-3.7M13 2.5v3h-3"/>',
    "stop": '<path d="m4 4 8 8M12 4l-8 8"/>',
    "book": '<path d="M8 4.2C6.6 3.2 4.6 3 2.5 3.2v9C4.6 12 6.6 12.2 8 13.2c1.4-1 3.4-1.2 5.5-1v-9C11.4 3 9.4 3.2 8 4.2zM8 4.2v9"/>',
    "plus": '<path d="M8 3v10M3 8h10"/>',
    "search": '<circle cx="7" cy="7" r="4"/><path d="m10 10 3.5 3.5"/>',
    "undo": '<path d="M3 6.5h6.5a3.5 3.5 0 0 1 0 7H6M6 3.5l-3 3 3 3"/>',
    "shield": '<path d="M8 2 3 4v4c0 3 2.2 5 5 6 2.8-1 5-3 5-6V4z"/>',
    "clock": '<circle cx="8" cy="8" r="5.5"/><path d="M8 5v3.2l2 1.3"/>',
    "download": '<path d="M8 2.5v7.5M4.8 7 8 10.2 11.2 7M3 13.3h10"/>',
    "menu": '<path d="M3 4.5h10M3 8h10M3 11.5h10"/>',
    "lock": '<rect x="4" y="7" width="8" height="6" rx="1.2"/><path d="M5.7 7V5.3a2.3 2.3 0 0 1 4.6 0V7"/>',
    "key": '<circle cx="5.5" cy="10.5" r="2.7"/><path d="m7.5 8.5 5.5-5.5M10.3 5.7l1.9 1.9"/>',
    "folder": '<path d="M2.5 4.5c0-.6.4-1 1-1h2.8l1.4 1.5h4.8c.6 0 1 .4 1 1v6c0 .6-.4 1-1 1h-9c-.6 0-1-.4-1-1z"/>',
    "globe": '<circle cx="8" cy="8" r="5.5"/><path d="M2.5 8h11M8 2.5c3.2 3.4 3.2 7.6 0 11M8 2.5c-3.2 3.4-3.2 7.6 0 11"/>',
    "mask": '<path d="M2 5.5c2-.9 4-.9 6 .3 2-1.2 4-1.2 6-.3 0 3.6-1.3 5.5-3.3 5.5-1.4 0-2-1.5-2.7-1.5s-1.3 1.5-2.7 1.5c-2 0-3.3-1.9-3.3-5.5zM4.8 7.7h1.2M10 7.7h1.2"/>',
    "right": '<path d="m6.2 4.2 3.8 3.8-3.8 3.8"/>',
    "down": '<path d="m4.2 6.2 3.8 3.8 3.8-3.8"/>',
}
_PAW = (
    '<g fill="{c}" stroke="none"><ellipse cx="4" cy="7" rx="1.3" ry="1.7"/><ellipse cx="6.7" cy="4.3" rx="1.3" ry="1.8"/>'
    '<ellipse cx="9.9" cy="4.3" rx="1.3" ry="1.8"/><ellipse cx="12.5" cy="7" rx="1.3" ry="1.7"/>'
    '<path d="M8.250 7.6c-1.9 0-3.7 2.2-3.7 3.9 0 2.3 2.4 1.4 3.7 1.4s3.7.9 3.7-1.4c0-1.7-1.8-3.9-3.7-3.9z"/></g>'
)


@cache
def pixmap(name: str, color: str, size: int = 16, scale: float = 2.0) -> QPixmap:
    body = _PAW.format(c=color) if name == "paw" else _ICONS[name]
    svg = (
        f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16" fill="none" stroke="{color}" '
        f'stroke-width="1.4" stroke-linecap="round" stroke-linejoin="round">{body}</svg>'
    )
    pm = QPixmap(round(size * scale), round(size * scale))
    pm.setDevicePixelRatio(scale)
    pm.fill(Qt.GlobalColor.transparent)
    painter = QPainter(pm)
    QSvgRenderer(QByteArray(svg.encode())).render(painter, QRectF(0, 0, size, size))
    painter.end()
    return pm


def icon(name: str, color: str, disabled: str | None = None) -> QIcon:
    result = QIcon(pixmap(name, color))
    if disabled:
        result.addPixmap(pixmap(name, disabled), QIcon.Mode.Disabled)
    return result


def swatch(color: str) -> QIcon:
    pm = QPixmap(32, 32)
    pm.setDevicePixelRatio(2)
    pm.fill(Qt.GlobalColor.transparent)
    painter = QPainter(pm)
    painter.setRenderHint(QPainter.RenderHint.Antialiasing)
    painter.setBrush(QColor(color))
    painter.setPen(Qt.PenStyle.NoPen)
    painter.drawEllipse(2, 2, 12, 12)
    painter.end()
    return QIcon(pm)


def style_sheet(p: Palette) -> str:
    return f"""
    * {{ outline: 0; }}
    QWidget {{ color: {p.text}; }}
    QMainWindow, QDialog, QMessageBox, QInputDialog, #sidebar, #topbar, #panel, #body {{ background: {p.window}; }}
    #pageFrame {{ background: {p.page}; border: 1px solid {p.divider}; }}
    QLabel, QCheckBox {{ background: transparent; }}
    #muted {{ color: {p.muted}; }}
    #heading {{ color: {p.muted}; font-weight: 600; }}
    #panelTitle {{ font-weight: 600; }}
    #empty {{ background: {p.page}; color: {p.muted}; }}
    #line {{ background: {p.divider}; }}
    #askBar, #notice {{ background: {p.selected}; border-radius: 6px; }}
    QLineEdit, QPlainTextEdit {{ background: {p.field}; border: 1px solid {p.divider}; border-radius: 6px; padding: 6px 8px;
        selection-background-color: {p.accent}; selection-color: {p.window}; }}
    QLineEdit:focus {{ border-color: {p.accent}; }}
    QToolButton {{ background: transparent; border: 0; border-radius: 6px; padding: 6px; }}
    QToolButton:hover, QToolButton:pressed, QToolButton:checked {{ background: {p.hover}; }}
    QToolButton:focus {{ border: 1px solid {p.accent}; padding: 5px; }}
    QToolButton::menu-indicator {{ image: none; }}
    QPushButton {{ background: {p.field}; border: 1px solid {p.divider}; border-radius: 6px; padding: 5px 12px; }}
    QPushButton:hover {{ background: {p.hover}; }}
    QPushButton:disabled {{ color: {p.muted}; }}
    QPushButton:focus, QPushButton:default {{ border-color: {p.accent}; }}
    QListView {{ background: transparent; border: 0; }}
    QListView QLineEdit {{ padding: 1px 4px; border-radius: 4px; }}
    QMenu {{ background: {p.field}; border: 1px solid {p.divider}; border-radius: 8px; padding: 5px; }}
    QMenu::item {{ padding: 6px 26px 6px 12px; border-radius: 5px; }}
    QMenu::item:selected {{ background: {p.selected}; }}
    QMenu::item:disabled {{ color: {p.muted}; }}
    QMenu::icon {{ padding-left: 8px; }}
    QMenu::separator {{ height: 1px; background: {p.divider}; margin: 5px 8px; }}
    QToolTip {{ background: {p.field}; color: {p.text}; border: 1px solid {p.divider}; padding: 4px 6px; }}
    QProgressBar {{ background: {p.divider}; border: 0; border-radius: 1px; max-height: 3px; }}
    QProgressBar::chunk {{ background: {p.accent}; border-radius: 1px; }}
    QSplitter::handle {{ background: transparent; }}
    QScrollBar:vertical {{ background: transparent; width: 8px; margin: 0; }}
    QScrollBar::handle:vertical {{ background: {p.divider}; border-radius: 4px; min-height: 28px; }}
    QScrollBar::handle:vertical:hover {{ background: {p.muted}; }}
    QScrollBar::add-line, QScrollBar::sub-line, QScrollBar::add-page, QScrollBar::sub-page {{ background: none; height: 0; }}
    """


class Theme(QObject):
    """The palette in use. changed fires when the user or the desktop switches theme."""

    changed = Signal()

    def __init__(self, app, mode: str = "system", accent: str | None = None):
        super().__init__(app)
        self._app, self.mode, self.accent = app, mode, accent
        self._gsettings_scheme: str | None = None
        self._watch: QProcess | None = None
        if shutil.which("gsettings") and "KDE" not in os.environ.get("XDG_CURRENT_DESKTOP", ""):
            # Omarchy, GNOME and most Wayland desktops keep light/dark here. "monitor" reports each change.
            args = ["org.gnome.desktop.interface", "color-scheme"]
            get = QProcess()
            get.start("gsettings", ["get", *args])
            if get.waitForFinished(2000) and get.exitCode() == 0:
                self._gsettings_scheme = get.readAllStandardOutput().data().decode().strip(" '\n")
                self._watch = QProcess(self)
                self._watch.readyReadStandardOutput.connect(self._scheme_changed)
                self._watch.start("gsettings", ["monitor", *args])
                app.aboutToQuit.connect(self.stop)
        # What the desktop reported before we asked for a scheme of our own.
        self._qt_dark = QGuiApplication.styleHints().colorScheme() == Qt.ColorScheme.Dark
        self.palette = self._apply()

    def stop(self) -> None:
        if self._watch:
            self._watch.kill()
            self._watch.waitForFinished(1000)
            self._watch = None

    def set(self, mode: str, accent: str | None) -> None:
        if (mode, accent) != (self.mode, self.accent):
            self.mode, self.accent = mode, accent
            self._refresh()

    @property
    def dark(self) -> bool:
        if self.mode in ("light", "dark"):
            return self.mode == "dark"
        if self._gsettings_scheme is not None:
            return self._gsettings_scheme == "prefer-dark"
        return self._qt_dark

    def _scheme_changed(self) -> None:
        lines = self._watch.readAllStandardOutput().data().decode().strip().splitlines()
        if lines:
            self._gsettings_scheme = lines[-1].rpartition(":")[2].strip(" '")
            if self.mode == "system":
                self._refresh()

    def _refresh(self) -> None:
        self.palette = self._apply()
        self.changed.emit()

    def _apply(self) -> Palette:
        p = palette(self.dark, self.accent)
        # Web pages read prefers-color-scheme from here.
        QGuiApplication.styleHints().setColorScheme(Qt.ColorScheme.Dark if p.dark else Qt.ColorScheme.Light)
        q = QPalette(QColor(p.window))
        for role, color in (
            (QPalette.ColorRole.Base, p.field),
            (QPalette.ColorRole.Text, p.text),
            (QPalette.ColorRole.WindowText, p.text),
            (QPalette.ColorRole.ButtonText, p.text),
            (QPalette.ColorRole.PlaceholderText, p.muted),
            (QPalette.ColorRole.Highlight, p.accent),
            (QPalette.ColorRole.HighlightedText, p.window),
            (QPalette.ColorRole.Link, p.accent),
        ):
            q.setColor(role, QColor(color))
        self._app.setPalette(q)
        self._app.setStyleSheet(style_sheet(p))
        return p
