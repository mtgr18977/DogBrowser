"""Questions that need more than one line."""

from __future__ import annotations

from PySide6.QtCore import QIdentityProxyModel, Qt
from PySide6.QtWebEngineCore import QWebEngineDesktopMediaRequest
from PySide6.QtWidgets import (
    QComboBox,
    QDialog,
    QDialogButtonBox,
    QFormLayout,
    QLabel,
    QLineEdit,
    QListView,
    QPushButton,
    QVBoxLayout,
)

from .core.bookmarks import Source
from .core.profiles import MAX_NAME, Profile


class BookmarksDialog(QDialog):
    """Which bookmarks to import: from a browser found here, or from a file."""

    FROM_FILE = 2  # besides Accepted and Rejected

    def __init__(self, sources: list[Source], parent=None):
        super().__init__(parent)
        self.setWindowTitle("Importar favoritos")
        self._sources = sources
        col = QVBoxLayout(self)
        col.setContentsMargins(20, 18, 20, 18)
        col.setSpacing(12)
        text = (
            "Os favoritos viram uma farejada nova, com as mesmas pastas. Nada muda no outro navegador."
            if sources
            else "Não achei Chromium, Chrome, Brave, Edge ou Vivaldi neste computador. Escolha um arquivo de "
            "favoritos exportado (HTML), que qualquer navegador gera."
        )
        label = QLabel(text, wordWrap=True)
        label.setMinimumWidth(400)
        col.addWidget(label)
        self._choice = QComboBox()
        self._choice.addItems([f"{s.browser} ({s.profile})" for s in sources])
        self._choice.setVisible(bool(sources))
        col.addWidget(self._choice)
        buttons = QDialogButtonBox()
        buttons.addButton("Cancelar", QDialogButtonBox.ButtonRole.RejectRole)
        file = buttons.addButton("Escolher arquivo…", QDialogButtonBox.ButtonRole.ActionRole)
        file.clicked.connect(lambda: self.done(self.FROM_FILE))
        if sources:
            buttons.addButton("Importar", QDialogButtonBox.ButtonRole.AcceptRole).setDefault(True)
        else:
            file.setDefault(True)
        buttons.accepted.connect(self.accept)
        buttons.rejected.connect(self.reject)
        col.addWidget(buttons)

    @property
    def source(self) -> Source:
        return self._sources[self._choice.currentIndex()]


class ProfileDialog(QDialog):
    """The name and emoji of a new profile, or of one that exists."""

    def __init__(self, profile: Profile | None = None, parent=None):
        super().__init__(parent)
        self.setWindowTitle("Renomear perfil" if profile else "Novo perfil")
        col = QVBoxLayout(self)
        col.setContentsMargins(20, 18, 20, 18)
        col.setSpacing(12)
        if not profile:
            text = (
                "Um perfil tem farejadas, histórico, configurações, logins e cookies próprios. "
                "Ele abre numa janela separada."
            )
            label = QLabel(text, wordWrap=True)
            label.setMinimumWidth(400)
            col.addWidget(label)
        self.name = QLineEdit(
            profile.name if profile else "", maxLength=MAX_NAME, placeholderText="Trabalho, Faculdade, Cliente X…"
        )
        self.emoji = QLineEdit(profile.emoji if profile else "", maxLength=8, maximumWidth=80)
        form = QFormLayout()
        form.addRow("Nome", self.name)
        form.addRow("Emoji (opcional)", self.emoji)
        col.addLayout(form)
        buttons = QDialogButtonBox()
        buttons.addButton("Cancelar", QDialogButtonBox.ButtonRole.RejectRole)
        ok = buttons.addButton("Renomear" if profile else "Criar e abrir", QDialogButtonBox.ButtonRole.AcceptRole)
        ok.setDefault(True)
        ok.setEnabled(bool(profile))
        self.name.textChanged.connect(lambda text: ok.setEnabled(bool(text.strip())))
        buttons.accepted.connect(self.accept)
        buttons.rejected.connect(self.reject)
        col.addWidget(buttons)


class _SourceNames(QIdentityProxyModel):
    """The engine names screens in English, and gives windows as they are titled."""

    def data(self, index, role=Qt.ItemDataRole.DisplayRole):
        value = super().data(index, role)
        if role != Qt.ItemDataRole.DisplayRole:
            return value
        text = str(value or "")
        if text == "Entire screen":
            return "Tela inteira"
        return "Tela " + text.removeprefix("Screen ") if text.startswith("Screen ") else text or "Janela sem título"


class ShareScreenDialog(QDialog):
    """What a page may see: one screen or one window.

    On X11 the engine lists them. On Wayland no app sees the others, so here the user only says
    "a screen" or "a window", and the desktop's own picker (the portal) asks which one.
    """

    def __init__(self, site: str, request: QWebEngineDesktopMediaRequest, wayland: bool, parent=None):
        super().__init__(parent)
        self.setWindowTitle("Compartilhar a tela")
        self.setAttribute(Qt.WidgetAttribute.WA_DeleteOnClose)
        self._request = request  # it must live until the answer: the engine shares the main screen if it is dropped
        self._answered = False
        col = QVBoxLayout(self)
        col.setContentsMargins(20, 18, 20, 18)
        col.setSpacing(10)
        text = f"{site} quer ver a sua tela. " + (
            "Depois da sua escolha, o sistema pergunta qual." if wayland else "Escolha o que ele pode ver."
        )
        label = QLabel(text, wordWrap=True, textFormat=Qt.TextFormat.PlainText)
        label.setMinimumWidth(420)
        col.addWidget(label)
        buttons = QDialogButtonBox()
        no = buttons.addButton("Não compartilhar", QDialogButtonBox.ButtonRole.RejectRole)
        no.setDefault(True)
        buttons.rejected.connect(self.reject)
        screens, windows = request.screensModel(), request.windowsModel()
        if wayland:
            self.a_window = self._add_button(buttons, "Uma janela", windows, request.selectWindow)
            self.a_screen = self._add_button(buttons, "Uma tela", screens, request.selectScreen)
        else:
            self.screens = self._add_list(col, "Telas", screens, request.selectScreen, 64)
            self.windows = self._add_list(col, "Janelas", windows, request.selectWindow, 180)
            self._ok = buttons.addButton("Compartilhar", QDialogButtonBox.ButtonRole.ActionRole)
            self._ok.setEnabled(False)
            self._ok.setAutoDefault(False)
            self._ok.clicked.connect(self._share_selected)
            self.screens.setFocus()
        col.addWidget(buttons)

    def _add_button(self, buttons: QDialogButtonBox, name: str, model, choose) -> QPushButton:
        button = buttons.addButton(name, QDialogButtonBox.ButtonRole.ActionRole)
        button.setEnabled(model.rowCount() > 0)
        button.clicked.connect(lambda: self._share(choose, model.index(0, 0)))
        return button

    def _add_list(self, col: QVBoxLayout, title: str, model, choose, height: int) -> QListView:
        col.addWidget(QLabel(title, objectName="muted"))
        view = QListView(editTriggers=QListView.EditTrigger.NoEditTriggers, maximumHeight=height)
        names = _SourceNames(view)
        names.setSourceModel(model)
        view.setModel(names)
        view.choose = choose
        view.selectionModel().selectionChanged.connect(lambda *_: self._selected(view))
        view.doubleClicked.connect(lambda _: self._share_selected())
        col.addWidget(view)
        return view

    def _selected(self, view: QListView) -> None:
        """One choice between the two lists."""
        if view.selectedIndexes():
            (self.windows if view is self.screens else self.screens).clearSelection()
        chosen = bool(self.screens.selectedIndexes() or self.windows.selectedIndexes())
        self._ok.setEnabled(chosen)
        self._ok.setDefault(chosen)

    def _share_selected(self) -> None:
        for view in (self.screens, self.windows):
            if chosen := view.selectedIndexes():
                self._share(view.choose, view.model().mapToSource(chosen[0]))
                return

    def _share(self, choose, index) -> None:
        if index.isValid() and not self._answered:
            self._answered = True
            self.accept()  # first: the engine asks for the permission as soon as it knows the source
            choose(index)

    def done(self, result: int) -> None:
        if not self._answered:
            self._answered = True
            self._request.cancel()
        super().done(result)
