"""The browser window: the Farejadas on the left, the page on the right, and every action."""

from __future__ import annotations

import os
import time
import uuid
from dataclasses import replace
from pathlib import Path

from PySide6.QtCore import QEvent, QPoint, QStandardPaths, Qt, QTimer, QUrl
from PySide6.QtGui import QActionGroup, QDesktopServices, QKeySequence, QShortcut
from PySide6.QtPrintSupport import QPrintDialog, QPrinter
from PySide6.QtWebEngineCore import QWebEngineNewWindowRequest, QWebEnginePage, QWebEnginePermission, QWebEngineSettings
from PySide6.QtWidgets import (
    QApplication,
    QDialog,
    QFileDialog,
    QFrame,
    QGridLayout,
    QHBoxLayout,
    QInputDialog,
    QLabel,
    QLineEdit,
    QMainWindow,
    QMenu,
    QMessageBox,
    QPushButton,
    QSplitter,
    QStackedWidget,
    QToolButton,
    QVBoxLayout,
    QWidget,
)  # fmt: skip

from . import __version__, services
from .core import bookmarks, conf, markdown, stamp, widevine
from .core.appearance import ACCENTS, THEMES
from .core.logins import Keyring
from .core.profiles import Profile, Profiles
from .core.router import Action, Origin, Request, Router
from .core.sites import PopupPolicy, SiteRule, SiteRules
from .core.store import Store
from .core.trails import Kind, Node, TrailStore
from .core.urls import (
    DEFAULT_SEARCH_TEMPLATE,
    from_typed,
    host_of,
    is_external_app,
    is_valid_search_template,
    is_web,
    is_web_or_blank,
)  # fmt: skip
from .dialogs import BookmarksDialog, PasswordsDialog, ProfileDialog, ShareScreenDialog
from .panels import DownloadManager, DownloadsPanel, ElidedLabel, HistoryPanel, size_text
from .passwords import Passwords, Vault
from .sidebar import TreeModel, TreeView
from .theme import Theme, icon, pixmap, swatch
from .web import PageView, Pool, Popup, Web

REPO_URL = "https://github.com/mtgr18977/dogbrowser"

SHORTCUTS = [
    ("Ctrl+L, Ctrl+T", "Endereço ou busca (Enter abre página nova, Shift+Enter abre na atual)"),
    ("Ctrl+Shift+N", "Nova farejada"),
    ("Ctrl+Shift+P", "Nova janela anônima"),
    ("Ctrl+W", "Fechar a página e as de baixo"),
    ("Ctrl+Shift+T", "Reabrir o que foi fechado"),
    ("Ctrl+Tab, Ctrl+Shift+Tab", "Próxima página, página anterior"),
    ("Alt+←, Alt+→", "Voltar, avançar"),
    ("Alt+↑", "Ir para a página de origem"),
    ("Ctrl+R, F5", "Recarregar (com Ctrl+Shift+R, sem o cache)"),
    ("Ctrl+F", "Buscar na página"),
    ("Ctrl+Shift+F", "Buscar nas farejadas"),
    ("Ctrl+Shift+B", "Mostrar ou esconder a barra lateral"),
    ("F9", "Modo de leitura"),
    ("Ctrl+Shift+L", "Preencher o login guardado"),
    ("Ctrl+H, Ctrl+J", "Histórico, downloads"),
    ("Ctrl++, Ctrl+-, Ctrl+0", "Zoom"),
    ("Ctrl+P", "Imprimir ou salvar em PDF"),
    ("F11, F12", "Tela cheia, ferramentas de desenvolvedor"),
    ("F2, Del", "Na árvore: renomear, fechar"),
    ("Ctrl+clique", "Abrir o link em segundo plano"),
    ("Shift+clique", "Abrir o link ao lado da página atual"),
    ("Alt+clique", "Abrir de novo, mesmo que já esteja aberto"),
]

EMPTY = "Digite um endereço ou uma busca para começar esta farejada."
EMPTY_PRIVATE = (
    "Janela anônima\n\nAo fechar esta janela, o Dog esquece as farejadas, o histórico, os cookies e os logins dela. "
    "Os arquivos baixados ficam.\n\nOs sites, a rede que você usa e o seu provedor de internet ainda podem ver "
    "o que você acessa."
)

POPUP_POLICIES = {
    PopupPolicy.AUTO: "Automático",
    PopupPolicy.ALWAYS_PAGE: "Sempre como página",
    PopupPolicy.ALWAYS_POPUP: "Sempre como janela",
}

_P = QWebEnginePermission.PermissionType
_PERMISSIONS = {
    _P.MediaAudioCapture: "usar o microfone",
    _P.MediaVideoCapture: "usar a câmera",
    _P.MediaAudioVideoCapture: "usar a câmera e o microfone",
    _P.DesktopVideoCapture: "ver a sua tela",
    _P.DesktopAudioVideoCapture: "ver a sua tela e ouvir o som",
    _P.MouseLock: "prender o ponteiro do mouse",
    _P.Notifications: "mostrar notificações",
    _P.Geolocation: "saber onde você está",
    _P.ClipboardReadWrite: "ler a área de transferência",
    _P.LocalFontsAccess: "ver as fontes instaladas",
}
_SCREEN = (_P.DesktopVideoCapture, _P.DesktopAudioVideoCapture)


def _menu_text(text: str) -> str:
    return text.replace("&", "&&")  # a single one would underline the next letter


class AddressBox(QLineEdit):
    def __init__(self, submit, parent=None):
        super().__init__(parent, placeholderText="Endereço ou busca")
        self._submit = submit

    def keyPressEvent(self, e) -> None:
        if e.key() in (Qt.Key.Key_Return, Qt.Key.Key_Enter) and self.text().strip():
            self._submit(self.text(), bool(e.modifiers() & Qt.KeyboardModifier.ShiftModifier))
        elif e.key() == Qt.Key.Key_Escape:
            self.clear()
            self._submit("", False)
        else:
            super().keyPressEvent(e)


class AskBar(QFrame):
    """A question from a page, above it: the page keeps working while it waits."""

    def __init__(self, parent=None):
        super().__init__(parent, objectName="askBar")
        row = QHBoxLayout(self)
        row.setContentsMargins(12, 8, 8, 8)
        self._label = QLabel(wordWrap=True, textFormat=Qt.TextFormat.PlainText)
        row.addWidget(self._label, 1)
        self._yes, self._no = QPushButton(), QPushButton("Não")
        self._never = QPushButton()
        self._never.clicked.connect(self._answer_never)
        self._yes.clicked.connect(lambda: self._answer(True))
        self._no.clicked.connect(lambda: self._answer(False))
        row.addWidget(self._never)
        row.addWidget(self._no)
        row.addWidget(self._yes)
        self._queue: list[tuple[object, str, str, object, tuple[str, object] | None]] = []
        self.hide()

    def ask(self, owner, text: str, yes: str, answer, never: tuple[str, object] | None = None) -> None:
        if sum(q[0] is owner for q in self._queue) >= 3:
            answer(False)  # a page asking over and over
            return
        self._queue.append((owner, text, yes, answer, never))
        self._show()

    def drop(self, owner) -> None:
        """The page went away: nobody is waiting for the answer."""
        self._queue = [q for q in self._queue if q[0] is not owner]
        self._show()

    def _show(self) -> None:
        if self._queue:
            self._label.setText(self._queue[0][1])
            self._yes.setText(self._queue[0][2])
            never = self._queue[0][4]
            self._never.setText(never[0] if never else "")
            self._never.setVisible(bool(never))
        self.setVisible(bool(self._queue))

    def _answer(self, ok: bool) -> None:
        _, _, _, answer, _ = self._queue.pop(0)
        self._show()
        answer(ok)

    def _answer_never(self) -> None:
        never = self._queue.pop(0)[4]
        self._show()
        never[1]()


class MainWindow(QMainWindow):
    def __init__(self, profiles: Profiles, profile: Profile, private: bool = False):
        super().__init__()
        self.profiles, self.profile, self.private = profiles, profile, private
        data_dir, cache_dir = profiles.data_dir(profile), profiles.cache_dir(profile)
        self.resize(1280, 820)
        self.store = s = Store.private(data_dir / "dog.db") if private else Store(data_dir / "dog.db")
        self.trails = TrailStore(s)
        self.sites = SiteRules(s.load_site_rules(), self._save_site_rule)
        self.conf_link = services.ConfLink(s, self.sites, self, profile.name)
        self.router = Router(self.trails, self.sites)
        if not s.get("sync.deviceId"):
            s.set("sync.deviceId", uuid.uuid4().hex[:12])
        self.trails.purge_closed(stamp.now() - 30 * stamp.DAY)
        s.purge_tombstones(stamp.now() - 90 * stamp.DAY)
        s.purge_history(stamp.now() - 90 * stamp.DAY)

        self.theme = Theme(QApplication.instance(), s.get("appearance.theme", "system"), s.get("appearance.accent"))
        self.web = Web(data_dir, cache_dir, s, self.sites, self.theme, self, private)
        self.pool = Pool(self._make_view, self._drop_view)
        folder = QStandardPaths.writableLocation(QStandardPaths.StandardLocation.DownloadLocation)
        self.downloads = DownloadManager(s, folder or str(Path.home()), self)
        self.sync = services.SyncController(s.get("sync.deviceId"), self.trails, self.sites, s, self)
        self.updater = services.Updater(s, cache_dir / "update", self)
        self._devtools: QWidget | None = None
        self._passwords_dialog: PasswordsDialog | None = None
        self._share_dialog: ShareScreenDialog | None = None
        self.has_widevine = "--widevine-path=" in os.environ.get("QTWEBENGINE_CHROMIUM_FLAGS", "")
        self._widevine_explained = False
        self._window_was_fullscreen = False
        self._sidebar_before_fullscreen = True

        self._build()
        self.passwords = Passwords(Vault(Keyring(profile.id), self), s, self.ask_bar, self, private)
        self.passwords.form_changed.connect(lambda v: v is self.view and self._refresh_page_info())
        self.passwords.vault.failed.connect(self.notify)
        self._show_profile()
        self._shortcuts()
        self.theme.changed.connect(self._restyle)
        self._restyle()

        expanded, current = s.load_window()
        self.tree_model.expanded = {i for i in expanded if self.trails.get(i)}
        self.trails.ensure_trailhead()
        node = self.trails.get(current)
        self.current_id = node.id if node and node.is_open else self.trails.ensure_trailhead().id
        self._save_timer = QTimer(self, singleShot=True, interval=500, timeout=self._save_window)
        self._rebuild_timer = QTimer(self, singleShot=True, interval=0, timeout=self._rebuild)
        self.trails.listen(self._tree_changed)
        self.web.profile.downloadRequested.connect(self.downloads.add)
        self.downloads.started.connect(
            lambda name: (self.show_panel(self.downloads_panel), self.notify(f"Baixando {name}"))
        )
        self.downloads.finished.connect(lambda name: self.notify(f"{name} chegou na pasta Downloads"))
        self.sync.merged.connect(self._rules_changed)
        self.sync.settings_changed.connect(self._settings_changed)
        self.conf_link.applied.connect(self._conf_applied)
        self.updater.message.connect(self.notify)
        self.updater.available.connect(
            lambda v: self.notify(
                f"A versão {v} do Dog está disponível.", "Atualizar", self.updater.download, keep=True
            )
        )
        self._rebuild()
        self.conf_link.start()

    def start(self, url: str | None = None) -> None:
        """After the window is on screen: the ad blocker first, so the first page is already filtered."""
        self.web.blocker.start()
        self.sync.start()
        if not self.private:
            self.updater.start()
        if url:
            self.open_url(url)
        else:
            self.select(self.current_id)
            if self.current.kind != Kind.PAGE:
                self.focus_address()

    # ---- layout ----

    def _build(self) -> None:
        self.tree_model = TreeModel(self.trails, self._icon_for, self)
        self.tree = TreeView(self.tree_model, self.theme)
        self.tree.opened.connect(self._open_from_tree)
        self.tree.toggled.connect(self.toggle_expanded)
        self.tree.close_requested.connect(self.close_node)
        self.tree.menu_requested.connect(self._node_menu)

        self.address = AddressBox(self._address_submitted)
        self.search = QLineEdit(placeholderText="Buscar nas farejadas", clearButtonEnabled=True)
        self.search.textChanged.connect(self._search_changed)
        self.search.installEventFilter(self)
        self.search.hide()
        self._buttons: dict[QToolButton, str] = {}

        side = QWidget(objectName="sidebar")
        col = QVBoxLayout(side)
        col.setContentsMargins(10, 10, 4, 8)
        col.setSpacing(6)
        col.addWidget(self.address)
        head = QHBoxLayout()
        head.setContentsMargins(6, 6, 0, 0)
        head.addWidget(QLabel("Farejadas", objectName="heading"))
        self.private_mark = QLabel(toolTip="Janela anônima")
        head.addWidget(self.private_mark)
        if not self.private:
            self.private_mark.hide()
        self.profile_label = ElidedLabel(name="muted")
        head.addWidget(self.profile_label, 1)
        head.addWidget(self._button("search", "Buscar nas farejadas (Ctrl+Shift+F)", self.toggle_search))
        head.addWidget(self._button("plus", "Nova farejada (Ctrl+Shift+N)", self.new_trailhead))
        col.addLayout(head)
        col.addWidget(self.search)
        col.addWidget(self.tree, 1)

        self.notice = QFrame(objectName="notice")
        self.notice.hide()
        row = QHBoxLayout(self.notice)
        row.setContentsMargins(10, 6, 6, 6)
        self.notice_text = QLabel(wordWrap=True, textFormat=Qt.TextFormat.PlainText)
        self.notice_button = QPushButton()
        row.addWidget(self.notice_text, 1)
        row.addWidget(self.notice_button)
        self._notice_timer = QTimer(self, singleShot=True, timeout=self.notice.hide)
        self._notice_action = None
        self.notice_button.clicked.connect(self._notice_clicked)
        col.addWidget(self.notice)

        foot = QHBoxLayout()
        foot.setSpacing(2)
        foot.addWidget(self._button("undo", "Reabrir o que foi fechado (Ctrl+Shift+T)", self.reopen))
        self.shield = self._button("shield", "", self._shield_menu)
        self.shield.setToolButtonStyle(Qt.ToolButtonStyle.ToolButtonTextBesideIcon)
        foot.addWidget(self.shield)
        foot.addStretch(1)
        foot.addWidget(self._button("clock", "Histórico (Ctrl+H)", lambda: self.toggle_panel(self.history_panel)))
        foot.addWidget(self._button("download", "Downloads (Ctrl+J)", lambda: self.toggle_panel(self.downloads_panel)))
        self.menu_button = self._button("menu", "Menu", self._main_menu)
        foot.addWidget(self.menu_button)
        col.addLayout(foot)
        self.sidebar = side

        self.history_panel = HistoryPanel(self.store, self.theme)
        self.history_panel.opened.connect(self.open_url)
        self.downloads_panel = DownloadsPanel(self.downloads, self.theme)
        self.panels = QStackedWidget()
        for panel in (self.history_panel, self.downloads_panel):
            self.panels.addWidget(panel)
            panel.closed.connect(self.panels.hide)
        self.panels.hide()

        self.topbar = QWidget(objectName="topbar")
        bar = QHBoxLayout(self.topbar)
        bar.setContentsMargins(4, 6, 10, 4)
        bar.setSpacing(2)
        self.back_button = self._button("back", "Voltar (Alt+←)", self.go_back)
        self.reload_button = self._button("reload", "Recarregar (Ctrl+R)", self.reload_or_stop)
        self.reader_button = self._button("book", "Modo de leitura (F9)", self.toggle_reader)
        self.lock = QLabel()
        self.site = QLabel(objectName="muted", textFormat=Qt.TextFormat.PlainText)
        self.page_title = ElidedLabel()
        self.key_button = self._button("key", "Preencher o login (Ctrl+Shift+L)", self.fill_login)
        for w in (self.back_button, self.reload_button, self.reader_button, self.key_button):
            bar.addWidget(w)
        bar.addStretch(1)
        bar.addWidget(self.lock)
        bar.addSpacing(4)
        bar.addWidget(self.site)
        bar.addSpacing(8)
        bar.addWidget(self.page_title)
        bar.addStretch(1)

        self.ask_bar = AskBar()
        self.find_bar = self._build_find_bar()
        self.empty = QLabel(EMPTY_PRIVATE if self.private else EMPTY, objectName="empty", wordWrap=True, margin=48)
        self.empty.setAlignment(Qt.AlignmentFlag.AlignCenter)
        self.pages = QStackedWidget()
        self.pages.addWidget(self.empty)
        self.page_frame = QFrame(objectName="pageFrame")
        frame = QVBoxLayout(self.page_frame)
        frame.setContentsMargins(1, 1, 1, 1)
        frame.addWidget(self.pages)
        body = QWidget(objectName="body")
        self.body_layout = QVBoxLayout(body)
        self.body_layout.setContentsMargins(0, 0, 8, 8)
        self.body_layout.setSpacing(6)
        for w in (self.topbar, self.ask_bar, self.find_bar):
            self.body_layout.addWidget(w)
        self.body_layout.addWidget(self.page_frame, 1)

        self.splitter = QSplitter(childrenCollapsible=False, handleWidth=5)
        for w in (side, self.panels, body):
            self.splitter.addWidget(w)
        side.setMinimumWidth(200)
        side.setMaximumWidth(640)
        self.panels.setMinimumWidth(260)
        self.panels.setMaximumWidth(520)
        self.splitter.setStretchFactor(2, 1)
        self._apply_sidebar_width()
        self._width_timer = QTimer(self, singleShot=True, interval=500, timeout=self._save_sidebar_width)
        self.splitter.splitterMoved.connect(lambda *_: self._width_timer.start())
        self.setCentralWidget(self.splitter)

    def _button(self, icon_name: str, tip: str, action) -> QToolButton:
        b = QToolButton(toolTip=tip, accessibleName=tip.split(" (")[0])
        b.setFocusPolicy(Qt.FocusPolicy.TabFocus)
        b.clicked.connect(lambda _=False: action())
        self._buttons[b] = icon_name
        return b

    def _build_find_bar(self) -> QWidget:
        bar = QWidget()
        row = QHBoxLayout(bar)
        row.setContentsMargins(4, 0, 0, 0)
        self.find_text = QLineEdit(placeholderText="Buscar na página")
        self.find_text.textChanged.connect(lambda _: self.find_next())
        self.find_text.installEventFilter(self)
        self.find_count = QLabel(objectName="muted")
        row.addWidget(self.find_text, 1)
        row.addWidget(self.find_count)
        row.addWidget(QPushButton("Anterior", clicked=lambda: self.find_next(backwards=True)))
        row.addWidget(QPushButton("Próxima", clicked=lambda: self.find_next()))
        row.addWidget(self._button("stop", "Fechar a busca", self.close_find))
        bar.hide()
        return bar

    def _restyle(self) -> None:
        p = self.theme.palette
        for b, name in self._buttons.items():
            b.setIcon(icon(name, p.text, p.divider))
        self.private_mark.setPixmap(pixmap("mask", p.accent, 16, self.devicePixelRatioF()))
        self._refresh_page_info()
        self.tree.viewport().update()
        for view in self.pool.views.values():
            view.web_page.setBackgroundColor(p.page)
            view.web_page.refresh_color_scheme()
            view.refresh_reader()

    def _shortcuts(self) -> None:
        for keys, action in {
            "Ctrl+L Ctrl+T": self.focus_address,
            "Ctrl+Shift+N": self.new_trailhead,
            "Ctrl+Shift+P": self.open_private_window,
            "Ctrl+W": lambda: self.close_node(self.current_id),
            "Ctrl+Shift+T": self.reopen,
            "Ctrl+Tab Ctrl+PgDown": self.next_page,
            "Ctrl+Shift+Tab Ctrl+PgUp": lambda: self.next_page(backwards=True),
            "Alt+Left": self.go_back,
            "Alt+Right": self.go_forward,
            "Alt+Up": self.go_to_parent,
            "Ctrl+R F5": self.reload,
            "Ctrl+Shift+R": lambda: self.reload(bypass_cache=True),
            "Ctrl+F": self.open_find,
            "Ctrl+Shift+F": self.toggle_search,
            "Ctrl+Shift+B": self.toggle_sidebar,
            "F9": self.toggle_reader,
            "Ctrl+Shift+L": self.fill_login,
            "Ctrl+H": lambda: self.toggle_panel(self.history_panel),
            "Ctrl+J": lambda: self.toggle_panel(self.downloads_panel),
            "Ctrl++ Ctrl+=": lambda: self.zoom(1.1),
            "Ctrl+-": lambda: self.zoom(1 / 1.1),
            "Ctrl+0": lambda: self.zoom(None),
            "Ctrl+P": self.print_page,
            "F1": self.show_shortcuts,
            "F11": self.toggle_window_fullscreen,
            "F12": self.toggle_devtools,
            "Ctrl+Q": self.close,
        }.items():
            for key in keys.split():
                QShortcut(QKeySequence(key), self, activated=action)
        # Only while a video fills the screen; otherwise Esc belongs to the page.
        self._escape = QShortcut(QKeySequence("Esc"), self, activated=self._leave_page_fullscreen, enabled=False)

    def eventFilter(self, watched, event) -> bool:
        if event.type() == QEvent.Type.KeyPress:
            enter = event.key() in (Qt.Key.Key_Return, Qt.Key.Key_Enter)
            if watched is self.find_text:
                if event.key() == Qt.Key.Key_Escape:
                    self.close_find()
                    return True
                if enter:
                    self.find_next(backwards=bool(event.modifiers() & Qt.KeyboardModifier.ShiftModifier))
                    return True
            elif watched is self.search:
                if event.key() == Qt.Key.Key_Escape:
                    self.toggle_search()
                    return True
                if event.key() == Qt.Key.Key_Down or enter:
                    if enter and self.tree_model.rows:
                        i = max(self.tree.currentIndex().row(), 0)
                        self._open_from_tree(self.tree_model.rows[min(i, len(self.tree_model.rows) - 1)].id)
                    else:
                        self.tree.setFocus()
                    return True
        return super().eventFilter(watched, event)

    # ---- the tree ----

    @property
    def current(self) -> Node:
        return self.trails.get(self.current_id)

    @property
    def view(self) -> PageView | None:
        return self.pool.get(self.current_id)

    def _icon_for(self, id: int):
        node = self.trails.get(id)
        return self.web.icon(node.favicon_url) if node else None

    def _tree_changed(self, change: str, node: Node | None) -> None:
        if change == "added" and node.parent_id is not None:
            self.tree_model.expanded.add(node.parent_id)
        if change == "reloaded":  # another computer may have closed or deleted what is open here
            for id in [i for i in self.pool.views if not (n := self.trails.get(i)) or not n.is_open]:
                self.pool.drop(id)
            if not self.current or not self.current.is_open:
                self.select(self.trails.ensure_trailhead().id)
        self._rebuild_timer.start()
        self.sync.schedule_push()

    def _rebuild(self) -> None:
        self.tree_model.current = self.current_id
        self.tree_model.rebuild()
        self._refresh_page_info()

    def _open_from_tree(self, id: int) -> None:
        node = self.trails.get(id)
        if node and not node.is_open:
            self.trails.reopen(id)
        self.select(id)
        if self.search.isVisible():
            self.toggle_search()
        if self.view:
            self.view.setFocus()

    def select(self, id: int) -> None:
        """Shows a node; a page gets its live view."""
        node = self.trails.get(id)
        if node is None or not node.is_open:
            return
        if self.view and self.current_id != id:
            self._leave_page_fullscreen()
            self.view.save_scroll()
        self.current_id = id
        self.tree_model.expanded.update(a.id for a in self.trails.ancestors(id))
        if node.kind == Kind.PAGE:
            view = self.pool.ensure(node)
            self.pages.setCurrentWidget(view)
            self.trails.mark_visited(id)
        else:
            self.pages.setCurrentWidget(self.empty)
        self.close_find()
        self._rebuild()
        self.tree.show_node(id)
        self._save_timer.start()

    def toggle_expanded(self, id: int) -> None:
        self.tree_model.expanded ^= {id}
        self._rebuild()
        self.tree.show_node(id)
        self._save_timer.start()

    def _save_window(self) -> None:
        self.store.save_window({i for i in self.tree_model.expanded if self.trails.get(i)}, self.current_id)

    def close_node(self, id: int) -> None:
        inside = id == self.current_id or any(a.id == id for a in self.trails.ancestors(self.current_id))
        following = self.trails.focus_after_close(id) if inside else None
        closed = self.trails.close(id)
        if not closed:
            return
        if inside:
            self.select(following.id if following else self.trails.ensure_trailhead().id)
        for n in closed:
            self.pool.drop(n.id)
        text = "Fechada." if len(closed) == 1 else f"{len(closed)} itens fechados."
        self.notify(text, "Desfazer", self.reopen)

    def reopen(self) -> None:
        if node := self.trails.reopen_last():
            self.select(node.id)
        else:
            self.notify("Não há nada para reabrir.")

    def new_trailhead(self) -> None:
        self._new_named(self.trails.create_trailhead("Nova farejada"))

    def _new_named(self, node: Node) -> None:
        self.sidebar.show()
        self.select(node.id)
        self.tree.setFocus()
        self.tree.edit_node(node.id)

    def next_page(self, backwards: bool = False) -> None:
        if node := self.trails.next_page(self.current_id, backwards):
            self.select(node.id)

    def go_to_parent(self) -> None:
        if node := self.trails.parent_page(self.current_id):
            self.select(node.id)

    def toggle_search(self) -> None:
        show = not self.search.isVisible()
        self.sidebar.show()
        self.search.setVisible(show)
        if show:
            self.search.setFocus()
        else:
            self.search.clear()
            self.tree.show_node(self.current_id)

    def _search_changed(self, text: str) -> None:
        self.tree_model.query = text
        self._rebuild()

    # ---- opening pages ----

    def _address_submitted(self, text: str, in_place: bool) -> None:
        self.address.clear()
        if not text.strip():
            if self.view:
                self.view.setFocus()
            return
        url = from_typed(text, self.store.get("search.template"))
        if in_place and self.view:
            self.view.open(url)
            self.view.setFocus()
        else:
            self.open_url(url)

    def open_url(self, url: str) -> None:
        """A typed address, a history entry or a link from another app: a page at the end of the current farejada."""
        head = self.trails.trailhead_of(self.current_id)
        node = self.router.apply(self.router.decide(Request(url, Origin.TYPED, trailhead_id=head.id if head else None)))
        self.select(node.id)
        if self.view:
            self.view.setFocus()

    def _make_view(self, node: Node) -> PageView:
        view = PageView(node.id, self.web, self.trails, self.pages)
        view.web_page.setBackgroundColor(self.theme.palette.page)
        view.link_requested.connect(self._link_requested)
        view.window_requested.connect(self._window_requested)
        view.external_requested.connect(self._external_requested)
        view.state_changed.connect(lambda v: v.node_id == self.current_id and self._refresh_page_info())
        view.state_changed.connect(lambda v: self._rebuild_timer.start())
        view.loadFinished.connect(lambda ok, v=view: ok and self._explain_widevine(v))
        view.close_requested.connect(lambda v: self.close_node(v.node_id))
        view.reader_prefs_changed.connect(self._save_reader_prefs)
        view.login_message.connect(self.passwords.message)
        view.loadStarted.connect(lambda v=view: self.passwords.load_started(v))
        page = view.web_page
        page.fullScreenRequested.connect(lambda r, v=view: self._page_fullscreen(v, r))
        page.permissionRequested.connect(lambda p, v=view: self._permission_requested(v, p))
        # Popups do not get this: they have no place to ask.
        page.settings().setAttribute(QWebEngineSettings.WebAttribute.ScreenCaptureEnabled, True)
        page.desktopMediaRequested.connect(lambda r, v=view: self._share_requested(v, r))
        page.findTextFinished.connect(self._found)
        page.printRequested.connect(lambda v=view: v is self.view and self.print_page())
        self.pages.addWidget(view)
        return view

    def _drop_view(self, view: PageView) -> None:
        if self._share_dialog and self._share_dialog.view is view:
            self._share_dialog.reject()
        self.ask_bar.drop(view)
        self.passwords.forget(view)
        if self._devtools and self._devtools.property("node") == view.node_id:
            self.toggle_devtools()
        self.pages.removeWidget(view)
        view.dropped = True
        view.blockSignals(True)
        view.deleteLater()

    def _link_requested(self, view: PageView, url: str, mods: dict) -> None:
        decision = self.router.decide(
            Request(url, Origin.LINK, source_id=view.node_id, shift=mods["shift"], alt=mods["alt"])
        )
        if decision.action == Action.STAY:
            view.setUrl(QUrl(url))
            return
        node = self.router.apply(decision)
        # A background page may add pages, but not take the screen.
        self._show_or_load(node, background=mods["ctrl"] or view is not self.view)

    def _show_or_load(self, node: Node, background: bool) -> None:
        if background:
            self.pool.ensure(node)
            self.notify(f"Aberta em segundo plano: {node.display_title}", "Ver", lambda: self.select(node.id))
        else:
            self.select(node.id)

    def _window_requested(self, view: PageView, request: QWebEngineNewWindowRequest) -> None:
        url = request.requestedUrl().toString(QUrl.ComponentFormattingOption.FullyEncoded)
        if not request.isUserInitiated():
            self.notify("Uma janela que ninguém pediu foi bloqueada.")
            return
        if is_external_app(url):
            self._external_requested(view, url)
            return
        if not is_web_or_blank(url):
            return
        kinds = QWebEngineNewWindowRequest.DestinationType
        decision = self.router.decide(
            Request(url, Origin.NEW_WINDOW, source_id=view.node_id, sized=request.destination() == kinds.InNewDialog)
        )
        if decision.action == Action.POPUP:
            Popup(self.web, request, self).show()
            return
        node = self.router.apply(decision)
        background = request.destination() == kinds.InNewBackgroundTab or view is not self.view
        if decision.action != Action.FOCUS:  # keeps window.opener and form posts
            request.openIn(self.pool.ensure(node, load=False).web_page)
        self._show_or_load(node, background)

    def _external_requested(self, view: PageView, url: str) -> None:
        scheme = QUrl(url).scheme()
        site = host_of(view.address) or "Esta página"
        self.ask_bar.ask(view, f"{site} quer abrir um endereço {scheme}: em outro app.", "Abrir",
                         lambda ok: ok and QDesktopServices.openUrl(QUrl(url)))  # fmt: skip

    def _permission_requested(self, view: PageView, permission: QWebEnginePermission) -> None:
        if permission.permissionType() in _SCREEN and time.monotonic() - view.share_accepted < 60:
            view.share_accepted = float("-inf")  # good for this one time
            permission.grant()
            return
        site = host_of(permission.origin().toString()) or "Esta página"
        what = _PERMISSIONS.get(permission.permissionType(), "usar um recurso do computador")
        self.ask_bar.ask(view, f"{site} quer {what}.", "Permitir",
                         lambda ok: permission.grant() if ok else permission.deny())  # fmt: skip

    def _share_requested(self, view: PageView, request) -> None:
        """A page wants to see the screen: the choice of what to show is also the permission."""
        if view is not self.view or self._share_dialog:
            request.cancel()
            return
        site = host_of(view.address) or "Esta página"
        wayland = QApplication.platformName().startswith("wayland")
        self._share_dialog = dialog = ShareScreenDialog(site, request, wayland, self)
        dialog.view = view

        def finished(result: int) -> None:
            self._share_dialog = None
            if result == QDialog.DialogCode.Accepted:
                view.share_accepted = time.monotonic()

        dialog.finished.connect(finished)
        dialog.open()

    # ---- the page on screen ----

    def _refresh_page_info(self) -> None:
        if not hasattr(self, "current_id"):
            return
        view, node, p = self.view, self.current, self.theme.palette
        url = (view.address if view and view.address else node.url) or ""
        web, insecure = is_web(url), url.startswith("http:")
        self.lock.setPixmap(
            pixmap("lock", p.muted, 14, self.devicePixelRatioF())
            if web and not insecure
            else pixmap("lock", "transparent", 1)
        )
        self.lock.setVisible(web and not insecure)
        self.site.setText(("Não seguro · " if insecure else "") + (host_of(url) or "") if web else "")
        self.site.setVisible(web)
        self.page_title.set_text(node.display_title)
        self.setWindowTitle(f"{node.display_title} — {QApplication.applicationDisplayName()}")
        history = view.web_page.history() if view else None
        self.back_button.setEnabled(
            bool(history and history.canGoBack()) or self.trails.parent_page(node.id) is not None
        )
        loading = bool(view and view.loading)
        self._buttons[self.reload_button] = "stop" if loading else "reload"
        self.reload_button.setIcon(icon("stop" if loading else "reload", p.text, p.divider))
        self.reload_button.setToolTip("Parar" if loading else "Recarregar (Ctrl+R)")
        self.reload_button.setEnabled(view is not None)
        reading = bool(view and (view.reader_open or view.looks_readable))
        self.reader_button.setEnabled(reading)
        self.reader_button.setIcon(icon("book", p.accent if view and view.reader_open else p.text, p.divider))
        self.key_button.setVisible(bool(view and self.passwords.page(view).logins))
        paused = web and self.sites.rule_for(url).adblock_paused
        on = self.web.blocker.enabled and not paused
        self.shield.setIcon(icon("shield", p.accent if on else p.muted))
        self.shield.setText(str(view.blocked) if on and view and view.blocked else "")
        blocked = view.blocked if view else 0
        self.shield.setToolTip(
            "Bloqueador desligado" if not self.web.blocker.enabled else "Bloqueador pausado neste site" if paused
            else "1 item bloqueado nesta página" if blocked == 1 else f"{blocked} itens bloqueados nesta página"
        )  # fmt: skip

    def fill_login(self) -> None:
        logins = self.passwords.page(self.view).logins if self.view else []
        if not logins:
            self.notify("Não há login guardado para esta página.")
        elif len(logins) == 1:
            self.passwords.fill(self.view, logins[0])
        else:
            menu, view = QMenu(self), self.view
            for login in logins:
                menu.addAction(
                    _menu_text(login.username or "(sem usuário)"), lambda x=login: self.passwords.fill(view, x)
                )
            menu.exec(self.key_button.mapToGlobal(self.key_button.rect().bottomLeft()))

    def _show_passwords(self) -> None:
        if self._passwords_dialog is None:  # kept: the keyring may answer after it closes
            self._passwords_dialog = PasswordsDialog(self.passwords, self)
        self._passwords_dialog.refresh()
        self._passwords_dialog.exec()

    def go_back(self) -> None:
        if self.view and self.view.web_page.history().canGoBack():
            self.view.back()
        else:
            self.go_to_parent()

    def go_forward(self) -> None:
        if self.view:
            self.view.forward()

    def reload(self, bypass_cache: bool = False) -> None:
        if self.view:
            action = QWebEnginePage.WebAction.ReloadAndBypassCache if bypass_cache else QWebEnginePage.WebAction.Reload
            self.view.triggerPageAction(action)

    def reload_or_stop(self) -> None:
        if self.view and self.view.loading:
            self.view.stop()
        else:
            self.reload()

    def zoom(self, factor: float | None) -> None:
        if self.view:
            self.view.setZoomFactor(max(0.3, min(self.view.zoomFactor() * factor, 4.0)) if factor else 1.0)
            self.notify(f"Zoom: {self.view.zoomFactor():.0%}")

    def toggle_reader(self) -> None:
        if self.view:
            self.view.toggle_reader()

    def _save_reader_prefs(self, prefs: dict) -> None:
        for name, value in prefs.items():
            self.store.set("reader." + name, value)
        self.sync.schedule_push()
        for view in self.pool.views.values():
            view.refresh_reader()

    def print_page(self) -> None:
        if not self.view:
            return
        self._printer = QPrinter(QPrinter.PrinterMode.HighResolution)
        if QPrintDialog(self._printer, self).exec() == QDialog.DialogCode.Accepted:
            self.view.print(self._printer)

    def toggle_devtools(self) -> None:
        if self._devtools:
            self._devtools.close()
            self._devtools = None
        elif self.view:
            from PySide6.QtWebEngineWidgets import QWebEngineView

            tools = QWebEngineView()
            tools.setWindowTitle(f"Ferramentas de desenvolvedor — {QApplication.applicationDisplayName()}")
            tools.setProperty("node", self.current_id)
            tools.resize(1000, 640)
            tools.page().setInspectedPage(self.view.web_page)
            tools.show()
            self._devtools = tools

    def _page_fullscreen(self, view: PageView, request) -> None:
        if request.toggleOn() and view is not self.view:
            request.reject()
            return
        request.accept()
        self._set_bare(request.toggleOn())

    def _leave_page_fullscreen(self) -> None:
        if self._escape.isEnabled():
            if self.view:
                self.view.triggerPageAction(QWebEnginePage.WebAction.ExitFullScreen)
            self._set_bare(False)

    def _set_bare(self, bare: bool) -> None:
        """Full screen for a video: only the page."""
        if bare == self._escape.isEnabled():
            return
        self._escape.setEnabled(bare)
        if bare:
            self._sidebar_before_fullscreen = self.sidebar.isVisible()
            self._window_was_fullscreen = self.isFullScreen()
            self.panels.hide()
        self.sidebar.setVisible(not bare and self._sidebar_before_fullscreen)
        self.topbar.setVisible(not bare)
        margins = (0, 0, 0, 0) if bare else (0, 0, 8, 8)
        self.body_layout.setContentsMargins(*margins)
        self.page_frame.layout().setContentsMargins(*((0,) * 4 if bare else (1,) * 4))
        self.page_frame.setFrameShape(QFrame.Shape.NoFrame)
        if bare:
            self.showFullScreen()
        elif not self._window_was_fullscreen:
            self.showNormal()

    def toggle_window_fullscreen(self) -> None:
        if self.isFullScreen():
            self.showNormal()
        else:
            self.showFullScreen()

    # ---- find in page ----

    def open_find(self) -> None:
        if self.view:
            self.find_bar.show()
            self.find_text.setFocus()
            self.find_text.selectAll()

    def close_find(self) -> None:
        if self.find_bar.isVisible():
            self.find_bar.hide()
            for view in self.pool.views.values():
                view.findText("")
            if self.view:
                self.view.setFocus()

    def find_next(self, backwards: bool = False) -> None:
        if self.view:
            flags = QWebEnginePage.FindFlag.FindBackward if backwards else QWebEnginePage.FindFlag(0)
            self.view.findText(self.find_text.text(), flags)

    def _found(self, result) -> None:
        total = result.numberOfMatches()
        self.find_count.setText(
            f"{result.activeMatch()} de {total}" if total else "Nada" if self.find_text.text() else ""
        )

    # ---- sidebar, panels and notices ----

    def focus_address(self) -> None:
        self.sidebar.show()
        self.address.setFocus()
        self.address.selectAll()

    def toggle_sidebar(self) -> None:
        self.sidebar.setVisible(not self.sidebar.isVisible())

    def show_panel(self, panel) -> None:
        panel.refresh()
        self.panels.setCurrentWidget(panel)
        self.panels.show()

    def toggle_panel(self, panel) -> None:
        if self.panels.isVisible() and self.panels.currentWidget() is panel:
            self.panels.hide()
            return
        self.show_panel(panel)
        if panel is self.history_panel:
            panel.search.setFocus()

    def _apply_sidebar_width(self) -> None:
        try:
            width = max(200, min(int(self.store.get("layout.sidebarWidth") or 280), 640))
        except ValueError:
            width = 280
        self.splitter.setSizes([width, 320, max(400, self.width() - width)])

    def _save_sidebar_width(self) -> None:
        if self.sidebar.isVisible():
            self.store.set("layout.sidebarWidth", self.sidebar.width())

    def notify(self, text: str, button: str = "", action=None, keep: bool = False) -> None:
        self.notice_text.setText(text)
        self.notice_button.setText(button)
        self.notice_button.setVisible(bool(button))
        self._notice_action = action
        self.notice.show()
        if keep:
            self._notice_timer.stop()
        else:
            self._notice_timer.start(6000)

    def _notice_clicked(self) -> None:
        action = self._notice_action
        self.notice.hide()
        if action:
            action()

    # ---- menus ----

    def _node_menu(self, id: int, pos) -> None:
        menu = QMenu(self)
        node = self.trails.get(id)
        if node is None:
            menu.addAction("Nova farejada", self.new_trailhead)
            menu.addAction("Nova pasta", lambda: self._new_named(self.trails.create_folder("Nova pasta")))
            menu.exec(pos)
            return
        if not node.is_open:
            menu.addAction("Reabrir", lambda: self._open_from_tree(id))
            menu.addAction("Apagar de vez", lambda: self.trails.delete(id))
            menu.exec(pos)
            return
        menu.addAction("Renomear", lambda: self.tree.edit_node(id))
        menu.addAction("Escolher emoji…", lambda: self._choose_emoji(node))
        if node.url:
            menu.addAction("Copiar endereço", lambda: QApplication.clipboard().setText(node.url))
            menu.addAction("Editar endereço…", lambda: self._edit_address(node))
        menu.addAction(
            "Copiar como Markdown", lambda: QApplication.clipboard().setText(markdown.export(self.trails, node))
        )
        if node.kind == Kind.FOLDER:
            menu.addAction(
                "Nova farejada aqui", lambda: self._new_named(self.trails.create_trailhead("Nova farejada", id))
            )
        if host := host_of(node.url):
            menu.addSeparator()
            self._site_actions(menu, host)
        menu.addSeparator()
        menu.addAction("Fechar", lambda: self.close_node(id))
        menu.exec(pos)

    def _site_actions(self, menu: QMenu, host: str) -> None:
        rule = self.sites.rule_for(host)

        def change(**fields) -> None:
            self.sites.set(replace(rule, domain=host, **fields))
            self._rules_changed()
            self.sync.schedule_push()
            if self.view and host_of(self.view.address) == host:
                self.reload()

        windows = menu.addMenu(f"Janelas novas em {host}")
        choices = QActionGroup(windows)
        for policy, name in POPUP_POLICIES.items():
            a = windows.addAction(name, lambda p=policy: change(popup_policy=p))
            a.setCheckable(True)
            a.setChecked(rule.popup_policy == policy)
            choices.addAction(a)
        links = menu.addAction(
            f"Links ficam na mesma página em {host}", lambda: change(links_in_place=not rule.links_in_place)
        )
        links.setCheckable(True)
        links.setChecked(rule.links_in_place)
        pause = menu.addAction(f"Pausar o bloqueador em {host}", lambda: change(adblock_paused=not rule.adblock_paused))
        pause.setCheckable(True)
        pause.setChecked(rule.adblock_paused)
        pause.setEnabled(self.web.blocker.enabled)

    def _shield_menu(self) -> None:
        menu = QMenu(self)
        on = menu.addAction("Bloqueador de anúncios ligado", self.toggle_adblock)
        on.setCheckable(True)
        on.setChecked(self.web.blocker.enabled)
        if self.view and (host := host_of(self.view.address)):
            self._site_actions(menu, host)
        if self.web.blocker.enabled and self.web.blocker.engine is None:
            menu.addAction(
                "As listas ainda estão sendo baixadas" if not self.web.blocker.error else "As listas não baixaram"
            ).setEnabled(False)
        menu.exec(self._above(self.shield, menu))

    @staticmethod
    def _above(button: QToolButton, menu: QMenu):
        return button.mapToGlobal(QPoint(0, -menu.sizeHint().height()))

    def _main_menu(self) -> None:
        menu = QMenu(self)
        menu.addAction("Nova janela anônima\tCtrl+Shift+P", self.open_private_window)
        menu.addAction("Nova farejada", self.new_trailhead)
        menu.addAction("Nova pasta", lambda: self._new_named(self.trails.create_folder("Nova pasta")))
        menu.addAction("Importar favoritos…", self._import_bookmarks)
        menu.addAction("Importar farejada (Markdown da área de transferência)",
                       lambda: self.import_markdown(QApplication.clipboard().text()))  # fmt: skip
        menu.addSeparator()
        look = menu.addMenu("Aparência")
        modes, colors = QActionGroup(menu), QActionGroup(menu)
        for id, name in THEMES.items():
            a = modes.addAction(name)
            a.setCheckable(True)
            a.setChecked(self.theme.mode == id)
            a.triggered.connect(lambda _=False, i=id: self.set_appearance(mode=i))
            look.addAction(a)
        look.addSeparator()
        current = self.theme.accent if self.theme.accent in ACCENTS else "caramelo"
        for id, (name, light, dark) in ACCENTS.items():
            a = colors.addAction(swatch(dark if self.theme.dark else light), name + (" ✓" if id == current else ""))
            a.triggered.connect(lambda _=False, i=id: self.set_appearance(accent=i))
            look.addAction(a)
        menu.addAction("Endereço de busca…", self._choose_search)
        if self.private:
            menu.addSeparator()
        else:
            self._profile_items(menu)
        menu.addAction("Atalhos de teclado\tF1", self.show_shortcuts)
        menu.addAction("Sobre o Dog Browser", self._about)
        menu.addAction("Sair\tCtrl+Q", self.close)
        menu.exec(self._above(self.menu_button, menu))

    def _profile_items(self, menu: QMenu) -> None:
        """What belongs to the profile or to the computer, so a private window leaves it out."""
        self._profiles_menu(menu)

        sync = menu.addMenu("Sincronização")
        if self.sync.sync:
            state = self.sync.error or f"Pasta: {self.sync.sync.folder}"
            sync.addAction(state).setEnabled(False)
            sync.addAction("Sincronizar agora", self._sync_now)
            sync.addAction("Trocar a pasta…", self._choose_sync_folder)
            sync.addAction("Desligar", self.sync.disable)
        else:
            sync.addAction("Escolher a pasta…", self._choose_sync_folder)
        config = menu.addMenu("Arquivo de configurações")
        config.addAction("Exportar .conf…", self._export_conf)
        config.addAction("Importar .conf…", self._import_conf)
        config.addSeparator()
        if path := self.conf_link.path:
            state = f"{path.name}: {self.conf_link.error}" if self.conf_link.error else f"Ligado a {path}"
            config.addAction(state).setEnabled(False)
            config.addAction("Trocar o arquivo…", self._link_conf)
            config.addAction("Desligar do .conf", self.conf_link.unlink)
        else:
            config.addAction("Ligar a um .conf…", self._link_conf)
        menu.addSeparator()
        if not services.is_default_browser():
            menu.addAction("Tornar o Dog o navegador padrão", self._make_default)
        menu.addAction("Senhas…", self._show_passwords)
        menu.addAction("Netflix, Spotify e DRM…", self._show_widevine)
        updates = menu.addAction("Procurar atualizações ao abrir")
        updates.setCheckable(True)
        updates.setChecked(self.store.get_bool("update.auto"))
        updates.toggled.connect(lambda on: self.store.set("update.auto", on))
        menu.addAction("Procurar atualizações agora", self.updater.check)

    def _profiles_menu(self, parent: QMenu) -> None:
        profiles = self.profiles.all  # from the file: another window may have changed it
        menu = parent.addMenu(f"Perfil: {_menu_text(self.profile.display_name)}")
        for p in profiles:
            a = menu.addAction(_menu_text(p.display_name))
            a.setCheckable(True)
            a.setChecked(p.id == self.profile.id)
            a.setEnabled(p.id != self.profile.id)
            a.triggered.connect(lambda _=False, p=p: self.open_profile(p))
        menu.addSeparator()
        menu.addAction("Novo perfil…", self._new_profile)
        menu.addAction("Renomear este perfil…", self._rename_profile)
        if others := [p for p in profiles if not p.is_default and p.id != self.profile.id]:
            delete = menu.addMenu("Apagar um perfil")
            for p in others:
                delete.addAction(_menu_text(p.display_name), lambda p=p: self._delete_profile(p))

    def _show_profile(self) -> None:
        """Whether this window is private, and which profile it is once there is more than one."""
        many = len(self.profiles.all) > 1
        private = ["Anônima"] if self.private else []
        self.profile_label.set_text("".join(f"· {t} " for t in private + [self.profile.display_name] * many).strip())
        QApplication.setApplicationDisplayName(" · ".join(["Dog Browser", *private, *[self.profile.name] * many]))
        self._refresh_page_info()

    def open_profile(self, profile: Profile) -> None:
        if not services.open_profile(self.profiles, profile):
            self.notify(f"Não deu para abrir o perfil {profile.name}.")

    def open_private_window(self) -> None:
        if not services.open_profile(self.profiles, self.profile, private=True):
            self.notify("Não deu para abrir a janela anônima.")

    def _new_profile(self) -> None:
        dialog = ProfileDialog(parent=self)
        if dialog.exec() != QDialog.DialogCode.Accepted:
            return
        try:
            profile = self.profiles.create(dialog.name.text(), dialog.emoji.text())
        except OSError as e:
            QMessageBox.warning(self, "Novo perfil", f"Não deu para criar: {e.strerror}")
            return
        self._show_profile()
        self.open_profile(profile)

    def _rename_profile(self) -> None:
        dialog = ProfileDialog(self.profile, self)
        if dialog.exec() == QDialog.DialogCode.Accepted:
            try:
                self.rename_profile(dialog.name.text(), dialog.emoji.text())
            except OSError as e:
                QMessageBox.warning(self, "Renomear perfil", f"Não deu para renomear: {e.strerror}")

    def rename_profile(self, name: str, emoji: str) -> None:
        self.profile = self.profiles.rename(self.profile.id, name, emoji)
        self.conf_link.profile_name = self.profile.name
        self.conf_link.changed()
        self._show_profile()

    def _delete_profile(self, profile: Profile) -> None:
        box = QMessageBox(QMessageBox.Icon.Warning, "Apagar perfil", f"Apagar o perfil {profile.display_name}?",
                          parent=self, textFormat=Qt.TextFormat.PlainText)  # fmt: skip
        box.setInformativeText(
            "Apaga as farejadas, o histórico, os logins, as senhas e os cookies desse perfil neste computador. Não dá para "
            "desfazer. Os arquivos baixados, a pasta de sincronização e o .conf ligado a ele ficam."
        )
        yes = box.addButton("Apagar", QMessageBox.ButtonRole.DestructiveRole)
        box.setDefaultButton(box.addButton("Cancelar", QMessageBox.ButtonRole.RejectRole))
        box.exec()
        if box.clickedButton() is not yes:
            return
        had_passwords = services.has_passwords(self.profiles, profile)
        try:
            services.delete_profile(self.profiles, profile)
        except OSError as e:
            QMessageBox.warning(self, "Apagar perfil", f"Não deu para apagar. {e.strerror or e}")
            return
        if had_passwords:
            self.passwords.vault.ask(lambda _: Keyring(profile.id).delete_all())
        self._show_profile()
        self.notify(f"Perfil {profile.name} apagado.")

    def _choose_emoji(self, node: Node) -> None:
        text, ok = QInputDialog.getText(self, "Emoji", "Um emoji para este item (vazio tira):", text=node.emoji or "")
        if ok:
            self.trails.set_emoji(node.id, text[:8])

    def _edit_address(self, node: Node) -> None:
        text, ok = QInputDialog.getText(self, "Endereço", "Endereço da página:", text=node.url)
        if ok and text.strip():
            url = from_typed(text, self.store.get("search.template"))
            self.trails.update_page(node.id, url=url)
            if view := self.pool.get(node.id):
                view.open(url)

    # ---- settings ----

    def set_appearance(self, mode: str | None = None, accent: str | None = None) -> None:
        if mode:
            self.store.set("appearance.theme", mode)
        if accent:
            self.store.set("appearance.accent", accent)
        self._settings_changed()
        self.sync.schedule_push()

    def _settings_changed(self) -> None:
        """A setting changed here, in a .conf or on another computer."""
        mode = self.store.get("appearance.theme", "system")
        self.theme.set(mode if mode in THEMES else "system", self.store.get("appearance.accent"))
        if self.store.get_bool("adblock.enabled") != self.web.blocker.enabled:
            self.web.set_adblock(not self.web.blocker.enabled)
        for view in self.pool.views.values():
            view.refresh_reader()
        self._refresh_page_info()

    def toggle_adblock(self) -> None:
        self.store.set("adblock.enabled", not self.web.blocker.enabled)
        self._settings_changed()
        self.sync.schedule_push()
        self.reload()

    def _rules_changed(self) -> None:
        self.web.forget_prepared()
        self.web.update_scripts()
        self._refresh_page_info()

    def _choose_search(self) -> None:
        text, ok = QInputDialog.getText(
            self, "Endereço de busca", "Endereço com {0} no lugar do que você digita:",
            text=self.store.get("search.template") or DEFAULT_SEARCH_TEMPLATE)  # fmt: skip
        if not ok:
            return
        text = text.strip() or DEFAULT_SEARCH_TEMPLATE
        if is_valid_search_template(text):
            self.store.set("search.template", text)
            self.sync.schedule_push()
        else:
            QMessageBox.warning(self, "Endereço de busca", "O endereço precisa começar com https:// e ter {0}.")

    def _choose_sync_folder(self) -> None:
        folder = QFileDialog.getExistingDirectory(self, "Pasta sincronizada (Google Drive, Syncthing, Dropbox…)")
        if folder:
            self.sync.enable(str(self.profile.sync_folder(Path(folder))))
            self._sync_report()

    def _sync_now(self) -> None:
        self.sync.sync_now()
        self._sync_report()

    def _sync_report(self) -> None:
        if self.sync.error:
            self.notify(f"A sincronização falhou: {self.sync.error}")
        else:
            n = self.sync.devices
            self.notify(
                "Sincronizado. " + ("Nenhum outro computador ainda." if not n else f"Outros computadores: {n}.")
            )

    def _conf_file(self) -> Path:
        return Path.home() / (
            "dog.conf" if self.profile.is_default else f"dog-{self.profile.id.rsplit('-', 1)[0]}.conf"
        )

    def _export_conf(self) -> None:
        path, _ = QFileDialog.getSaveFileName(
            self, "Exportar configurações", str(self._conf_file()), "Configurações (*.conf)"
        )
        if path:
            try:
                Path(path).write_text(self.conf_link.text(), encoding="utf-8")
                self.notify(f"Configurações salvas em {os.path.basename(path)}.")
            except OSError as e:
                QMessageBox.warning(self, "Exportar configurações", f"Não deu para salvar: {e.strerror}")

    def _import_conf(self) -> None:
        path, _ = QFileDialog.getOpenFileName(
            self, "Importar configurações", str(Path.home()), "Configurações (*.conf);;Todos (*)"
        )
        if not path:
            return
        try:
            data = conf.parse(Path(path).read_text(encoding="utf-8"))
        except (OSError, UnicodeDecodeError) as e:
            QMessageBox.warning(self, "Importar configurações", f"Não deu para ler o arquivo: {e}")
            return
        warnings = self.conf_link.apply(data)
        self.conf_link.changed()
        self._conf_applied(warnings, "Configurações importadas.")

    def _link_conf(self) -> None:
        path, _ = QFileDialog.getSaveFileName(
            self, "Escolha um .conf ou dê nome a um novo", str(self.conf_link.path or self._conf_file()),
            "Configurações (*.conf)", options=QFileDialog.Option.DontConfirmOverwrite)  # fmt: skip
        if not path:
            return
        file = Path(path)
        if not file.suffix and not file.exists():
            file = file.with_suffix(".conf")
        try:
            warnings = self.conf_link.link(file)
        except (OSError, ValueError) as e:
            QMessageBox.warning(self, "Ligar a um .conf", f"Não deu para usar o arquivo: {e}")
            return
        self._conf_applied(warnings, f"Ligado a {file.name}. O que mudar aqui vai para o arquivo, e vice-versa.")

    def _conf_applied(self, warnings: list[str], done: str = "Configurações atualizadas pelo .conf.") -> None:
        self._rules_changed()
        self._settings_changed()
        self._apply_sidebar_width()
        self.sync.schedule_push()
        if warnings:
            text = "\n".join(warnings[:20])
            self.notify(f"{done} Linhas ignoradas: {len(warnings)}.", "Ver",
                        lambda: QMessageBox.information(self, "Arquivo de configurações", text), keep=True)  # fmt: skip
        else:
            self.notify(done)

    def _save_site_rule(self, rule: SiteRule) -> None:
        self.store.save_site_rule(rule)
        self.conf_link.changed()

    # ---- bringing pages in ----

    def _import_bookmarks(self) -> None:
        config = QStandardPaths.writableLocation(QStandardPaths.StandardLocation.GenericConfigLocation)
        sources = bookmarks.find_sources(Path(config))
        dialog = BookmarksDialog(sources, self)
        answer = dialog.exec()
        if answer == BookmarksDialog.FROM_FILE:
            path, _ = QFileDialog.getOpenFileName(
                self, "Importar favoritos", str(Path.home()), "Favoritos exportados (*.html *.htm);;Todos (*)"
            )
            if path:
                self.import_bookmarks(Path(path), "Favoritos importados")
        elif answer == QDialog.DialogCode.Accepted:
            chosen = dialog.source
            several = sum(s.browser == chosen.browser for s in sources) > 1
            name = f"{chosen.browser} ({chosen.profile})" if several else chosen.browser
            self.import_bookmarks(chosen.path, f"Favoritos do {name}")

    def import_bookmarks(self, path: Path, title: str) -> None:
        expanded = set(self.tree_model.expanded)
        try:
            found = bookmarks.parse_file(path)
        except (OSError, ValueError) as e:
            QMessageBox.warning(self, "Importar favoritos", f"Não deu para ler os favoritos: {e}")
            return
        if not (head := bookmarks.add_to_tree(self.trails, found, title)):
            QMessageBox.information(self, "Importar favoritos", "Não há nenhum link nesse arquivo.")
            return
        self.tree_model.expanded = expanded | {head.id}  # its folders start closed
        self.select(head.id)
        links = sum(b.links for b in found)
        self.notify("1 favorito importado." if links == 1 else f"{links} favoritos importados.")

    def import_markdown(self, text: str) -> None:
        if head := markdown.add_to_tree(self.trails, text, "Importada"):
            self.select(head.id)
            self.notify("Lista importada numa farejada nova.")
        else:
            self.notify("Não há uma lista em Markdown na área de transferência. Copie a lista e tente de novo.")

    def _make_default(self) -> None:
        ok = services.make_default_browser()
        self.notify(
            "Pronto: os links de outros apps abrem no Dog."
            if ok
            else "O sistema não aceitou. O Dog está instalado pelo pacote?"
        )

    def _explain_widevine(self, view: PageView) -> None:
        if self.has_widevine or self._widevine_explained or view is not self.view:
            return
        if widevine.needs_widevine(host_of(view.address)):
            self._widevine_explained = True  # once is enough
            self.notify("Para tocar neste site, falta o Widevine.", "Como instalar", self._show_widevine, keep=True)

    def _show_widevine(self) -> None:
        module = widevine.find(Path.home())
        if self.has_widevine:
            text = "O Widevine está ativo. Netflix, Spotify e outros serviços com DRM podem tocar no Dog."
            if module:
                text += f"\n\nMódulo: {module.path}\nVersão: {module.version or 'desconhecida'}"
        elif module:
            text = "O Widevine já está neste computador. Feche e abra o Dog para ele começar a valer."
        else:
            text = (
                "Netflix, Spotify e outros serviços com DRM precisam do Widevine, um módulo do Google que o Dog "
                "não pode distribuir. O Dog usa o que outro navegador instalou. Escolha um caminho:\n\n"
                "• Google Chrome: instale com  yay -S google-chrome\n"
                "• Firefox: abra a Netflix nele uma vez e aceite ativar o DRM\n\n"
                "Depois, feche e abra o Dog."
            )
        box = QMessageBox(self)
        box.setWindowTitle("Netflix, Spotify e DRM")
        box.setTextFormat(Qt.TextFormat.PlainText)
        box.setTextInteractionFlags(Qt.TextInteractionFlag.TextSelectableByMouse)
        box.setText(text)
        box.exec()

    def show_shortcuts(self) -> None:
        dialog = QDialog(self)
        dialog.setWindowTitle("Atalhos de teclado")
        grid = QGridLayout(dialog)
        grid.setContentsMargins(20, 18, 20, 18)
        grid.setHorizontalSpacing(24)
        for i, (keys, what) in enumerate(SHORTCUTS):
            grid.addWidget(QLabel(keys), i, 0)
            grid.addWidget(QLabel(what, objectName="muted"), i, 1)
        dialog.exec()

    def _about(self) -> None:
        from PySide6.QtWebEngineCore import qWebEngineChromiumVersion

        box = QMessageBox(self)
        box.setWindowTitle("Sobre o Dog Browser")
        box.setTextFormat(Qt.TextFormat.RichText)
        box.setText(
            f"<b>Dog Browser {__version__}</b><br>Chromium {qWebEngineChromiumVersion()} (Qt WebEngine)<br><br>"
            f'<a href="{REPO_URL}">Código e licença (MIT)</a><br><br>'
            "Bloqueador: adblock-rust (Brave, MPL-2.0), EasyList e EasyPrivacy (The EasyList authors),<br>"
            "filtros e scriptlets do uBlock Origin (GPLv3). Modo de leitura: Readability (Mozilla, Apache-2.0)."
        )
        box.exec()

    # ---- leaving ----

    def closeEvent(self, e) -> None:
        if self.downloads.live:
            left = sum(max(d.total - d.received, 0) for d in self.downloads.items if d.id in self.downloads.live)
            answer = QMessageBox.question(
                self, "Downloads em andamento", f"Fechar o Dog cancela o que está baixando (faltam {size_text(left)}). Fechar?")  # fmt: skip
            if answer != QMessageBox.StandardButton.Yes:
                e.ignore()
                return
        if self.view:
            self.view.save_scroll()
        self._save_window()
        self.sync.finish()
        self.conf_link.finish()
        if self._devtools:
            self._devtools.close()
        super().closeEvent(e)

    def shutdown(self) -> None:
        """Pages must go before their profile, or Chromium complains and may lose cookies."""
        for w in QApplication.topLevelWidgets():
            if isinstance(w, Popup):
                w.deleteLater()
        for id in list(self.pool.views):
            self.pool.drop(id)
        QApplication.sendPostedEvents(None, QEvent.Type.DeferredDelete)
        self.passwords.vault.close()
        self.theme.stop()
