"""The Farejadas tree in the sidebar: a flat list of visible rows, drawn by hand."""

from __future__ import annotations

from dataclasses import dataclass

from PySide6.QtCore import (
    QAbstractListModel,
    QByteArray,
    QEvent,
    QMimeData,
    QModelIndex,
    QPoint,
    QRect,
    QSize,
    Qt,
    Signal,
)  # fmt: skip
from PySide6.QtGui import QColor, QDrag, QFont, QFontMetrics, QPainter, QPen
from PySide6.QtWidgets import QAbstractItemView, QLineEdit, QListView, QStyle, QStyledItemDelegate

from .core.trails import Kind, MoveError, TrailStore
from .theme import Theme, pixmap

ROW_HEIGHT = 32
INDENT = 16
NODE_MIME = "application/x-dogbrowser-node"


@dataclass(frozen=True)
class Row:
    id: int
    kind: Kind
    title: str
    depth: int = 0
    has_children: bool = False
    expanded: bool = False
    closed: bool = False
    tip: str = ""


class TreeModel(QAbstractListModel):
    def __init__(self, trails: TrailStore, icon_for, parent=None):
        super().__init__(parent)
        self.trails, self.icon_for = trails, icon_for
        self.expanded: set[int] = set()
        self.current: int | None = None
        self.query = ""
        self.rows: list[Row] = []

    def rebuild(self) -> None:
        rows = self._results() if self.query.strip() else self._tree()
        if [r.id for r in rows] == [r.id for r in self.rows]:
            self.rows = rows
            if rows:
                self.dataChanged.emit(self.index(0), self.index(len(rows) - 1))
        else:
            self.beginResetModel()
            self.rows = rows
            self.endResetModel()

    def _tree(self) -> list[Row]:
        rows: list[Row] = []
        stack = [(n, 0) for n in reversed(self.trails.children(None))]
        while stack:
            n, depth = stack.pop()
            kids = self.trails.children(n.id)
            is_open = bool(kids) and n.id in self.expanded
            tip = f"{n.display_title}\n{n.url}" if n.url else n.display_title
            rows.append(Row(n.id, n.kind, n.display_title, depth, bool(kids), is_open, tip=tip))
            if is_open:
                stack += [(k, depth + 1) for k in reversed(kids)]
        return rows

    def _results(self) -> list[Row]:
        return [
            Row(h.node.id, h.node.kind, h.node.display_title, closed=not h.node.is_open,
                tip=" › ".join([*h.path, h.node.display_title]) + (f"\n{h.node.url}" if h.node.url else ""))
            for h in self.trails.search(self.query)
        ]  # fmt: skip

    def row_of(self, id: int | None) -> int:
        return next((i for i, r in enumerate(self.rows) if r.id == id), -1)

    def rowCount(self, parent=QModelIndex()) -> int:  # noqa: B008
        return 0 if parent.isValid() else len(self.rows)

    def flags(self, index) -> Qt.ItemFlag:
        f = Qt.ItemFlag
        return f.ItemIsEnabled | f.ItemIsSelectable | f.ItemIsEditable | f.ItemIsDragEnabled | f.ItemIsDropEnabled

    def data(self, index, role=Qt.ItemDataRole.DisplayRole):
        if not index.isValid() or index.row() >= len(self.rows):
            return None
        r = self.rows[index.row()]
        if role == Qt.ItemDataRole.DisplayRole:
            return r.title
        if role == Qt.ItemDataRole.EditRole:
            return self.trails.get(r.id).title
        if role == Qt.ItemDataRole.ToolTipRole:
            return r.tip
        return None

    def setData(self, index, value, role=Qt.ItemDataRole.EditRole) -> bool:
        if role != Qt.ItemDataRole.EditRole or not str(value).strip():
            return False
        self.trails.rename(self.rows[index.row()].id, str(value))
        return True


class RowDelegate(QStyledItemDelegate):
    def __init__(self, view: TreeView, theme: Theme):
        super().__init__(view)
        self.view, self.theme = view, theme

    def sizeHint(self, option, index) -> QSize:
        return QSize(100, ROW_HEIGHT)

    @staticmethod
    def chevron_rect(rect: QRect, row: Row) -> QRect:
        return QRect(rect.left() + 6 + row.depth * INDENT, rect.top(), 20, rect.height())

    @staticmethod
    def close_rect(rect: QRect) -> QRect:
        return QRect(rect.right() - 27, rect.top() + (rect.height() - 22) // 2, 22, 22)

    @classmethod
    def text_rect(cls, rect: QRect, row: Row) -> QRect:
        left = cls.chevron_rect(rect, row).right() + 27
        return QRect(left, rect.top(), max(0, rect.right() - 8 - left), rect.height())

    def updateEditorGeometry(self, editor, option, index) -> None:
        editor.setGeometry(self.text_rect(option.rect, self.view.model().rows[index.row()]).adjusted(-6, 3, 4, -3))

    def createEditor(self, parent, option, index):
        return QLineEdit(parent)

    def paint(self, painter: QPainter, option, index) -> None:
        model: TreeModel = self.view.model()
        row, p = model.rows[index.row()], self.theme.palette
        rect = option.rect
        scale = self.view.devicePixelRatioF()
        hover = bool(option.state & QStyle.StateFlag.State_MouseOver)
        current = row.id == model.current
        painter.save()
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        if current or hover:
            painter.setPen(Qt.PenStyle.NoPen)
            painter.setBrush(QColor(p.selected if current else p.hover))
            painter.drawRoundedRect(rect.adjusted(4, 1, -4, -1), 6, 6)
        if self.view.hasFocus() and index == self.view.currentIndex():
            painter.setPen(QPen(QColor(p.accent), 1))
            painter.setBrush(Qt.BrushStyle.NoBrush)
            painter.drawRoundedRect(rect.adjusted(5, 2, -5, -2), 6, 6)

        middle = rect.top() + (rect.height() - 16) // 2
        chevron = self.chevron_rect(rect, row)
        if row.has_children:
            painter.drawPixmap(
                chevron.left() + 2, middle, pixmap("down" if row.expanded else "right", p.muted, 16, scale)
            )
        if row.kind == Kind.TRAILHEAD:
            painter.drawPixmap(chevron.right() + 3, middle, pixmap("paw", p.accent, 16, scale))
        elif row.kind == Kind.FOLDER:
            painter.drawPixmap(chevron.right() + 3, middle, pixmap("folder", p.muted, 16, scale))
        elif (site := model.icon_for(row.id)) is not None:
            site.paint(painter, QRect(chevron.right() + 3, middle, 16, 16))
        else:
            painter.drawPixmap(chevron.right() + 3, middle, pixmap("globe", p.muted, 16, scale))

        text = self.text_rect(rect, row)
        if hover and not row.closed:
            close = self.close_rect(rect)
            text.setRight(close.left() - 4)
            over = close.contains(self.view.viewport().mapFromGlobal(self.view.cursor().pos()))
            painter.drawPixmap(
                close.left() + 4, close.top() + 4, pixmap("stop", p.text if over else p.muted, 14, scale)
            )
        font = QFont(option.font)
        if row.kind != Kind.PAGE:
            font.setWeight(QFont.Weight.DemiBold)
        painter.setFont(font)
        painter.setPen(QColor(p.muted if row.closed else p.text))
        title = row.title.replace("\n", " ") + (" (fechada)" if row.closed else "")
        painter.drawText(text, Qt.AlignmentFlag.AlignVCenter,
                         QFontMetrics(font).elidedText(title, Qt.TextElideMode.ElideRight, text.width()))  # fmt: skip
        painter.restore()


class TreeView(QListView):
    opened = Signal(int)
    toggled = Signal(int)
    close_requested = Signal(int)
    menu_requested = Signal(int, QPoint)

    def __init__(self, model: TreeModel, theme: Theme, parent=None):
        super().__init__(parent)
        self.setModel(model)
        self.setItemDelegate(RowDelegate(self, theme))
        self.setMouseTracking(True)
        self.setUniformItemSizes(True)
        self.setVerticalScrollMode(QAbstractItemView.ScrollMode.ScrollPerPixel)
        self.setHorizontalScrollBarPolicy(Qt.ScrollBarPolicy.ScrollBarAlwaysOff)
        self.setSelectionMode(QAbstractItemView.SelectionMode.SingleSelection)
        self.setEditTriggers(QAbstractItemView.EditTrigger.NoEditTriggers)
        self.setDragDropMode(QAbstractItemView.DragDropMode.DragDrop)
        self.setAccessibleName("Farejadas")
        self._theme = theme
        self._pressed: int | None = None
        self._drop: tuple[int, str] | None = None  # row, and "before", "into" or "after"

    def model(self) -> TreeModel:
        return super().model()

    def _row_at(self, pos: QPoint) -> Row | None:
        index = self.indexAt(pos)
        return self.model().rows[index.row()] if index.isValid() else None

    def edit_node(self, id: int) -> None:
        i = self.model().row_of(id)
        if i >= 0:
            index = self.model().index(i)
            self.setCurrentIndex(index)
            self.scrollTo(index)
            self.edit(index)

    def show_node(self, id: int) -> None:
        i = self.model().row_of(id)
        if i >= 0:
            self.setCurrentIndex(self.model().index(i))
            self.scrollTo(self.model().index(i))
        self.viewport().update()

    # ---- mouse and keyboard ----

    def mousePressEvent(self, e) -> None:
        row = self._row_at(e.position().toPoint())
        self._pressed = row.id if row else None
        super().mousePressEvent(e)

    def mouseMoveEvent(self, e) -> None:
        super().mouseMoveEvent(e)
        index = self.indexAt(e.position().toPoint())
        if index.isValid():
            self.update(index)  # the × lights up under the pointer

    def mouseReleaseEvent(self, e) -> None:
        super().mouseReleaseEvent(e)
        pos = e.position().toPoint()
        row = self._row_at(pos)
        pressed, self._pressed = self._pressed, None
        if row is None or row.id != pressed:
            return
        rect = self.visualRect(self.indexAt(pos))
        if e.button() == Qt.MouseButton.MiddleButton:
            self.close_requested.emit(row.id)
        elif e.button() == Qt.MouseButton.LeftButton:
            if row.has_children and RowDelegate.chevron_rect(rect, row).contains(pos):
                self.toggled.emit(row.id)
            elif not row.closed and RowDelegate.close_rect(rect).contains(pos):
                self.close_requested.emit(row.id)
            else:
                self.opened.emit(row.id)

    def contextMenuEvent(self, e) -> None:
        row = self._row_at(e.pos())
        self.menu_requested.emit(row.id if row else 0, e.globalPos())

    def keyPressEvent(self, e) -> None:
        index = self.currentIndex()
        if not index.isValid():
            super().keyPressEvent(e)
            return
        row, key = self.model().rows[index.row()], e.key()
        if key in (Qt.Key.Key_Return, Qt.Key.Key_Enter, Qt.Key.Key_Space):
            self.opened.emit(row.id)
        elif key == Qt.Key.Key_Delete:
            self.close_requested.emit(row.id)
        elif key == Qt.Key.Key_F2:
            self.edit_node(row.id)
        elif (
            key == Qt.Key.Key_Right and row.has_children and not row.expanded or key == Qt.Key.Key_Left and row.expanded
        ):
            self.toggled.emit(row.id)
        elif key == Qt.Key.Key_Left:
            parent = self.model().row_of(self.model().trails.get(row.id).parent_id)
            if parent >= 0:
                self.setCurrentIndex(self.model().index(parent))
        else:
            super().keyPressEvent(e)

    # ---- drag and drop ----

    def startDrag(self, actions) -> None:
        index = self.currentIndex()
        if not index.isValid() or self.model().query.strip():
            return
        row = self.model().rows[index.row()]
        mime = QMimeData()
        mime.setData(NODE_MIME, QByteArray(str(row.id).encode()))
        node = self.model().trails.get(row.id)
        if node.url:
            mime.setText(node.url)
        drag = QDrag(self)
        drag.setMimeData(mime)
        drag.setPixmap(self.viewport().grab(self.visualRect(index)))
        self._pressed = None
        drag.exec(Qt.DropAction.MoveAction | Qt.DropAction.CopyAction, Qt.DropAction.MoveAction)

    def dragEnterEvent(self, e) -> None:
        if e.source() is self and e.mimeData().hasFormat(NODE_MIME):
            e.acceptProposedAction()

    def dragMoveEvent(self, e) -> None:
        pos = e.position().toPoint()
        index = self.indexAt(pos)
        if index.isValid():
            part = (pos.y() - self.visualRect(index).top()) / ROW_HEIGHT
            self._drop = (index.row(), "before" if part < 0.25 else "after" if part > 0.75 else "into")
        else:
            self._drop = None
        self.viewport().update()
        e.acceptProposedAction()

    def dragLeaveEvent(self, e) -> None:
        self._drop = None
        self.viewport().update()

    def dropEvent(self, e) -> None:
        drop, self._drop = self._drop, None
        self.viewport().update()
        id = int(bytes(e.mimeData().data(NODE_MIME)).decode())
        try:
            self.move_node(id, *(drop or (len(self.model().rows), "end")))
        except MoveError:
            return
        e.acceptProposedAction()

    def move_node(self, id: int, row_index: int, where: str) -> None:
        """Drops a node before, into or after a visible row, or at the end of the tree."""
        model, trails = self.model(), self.model().trails
        if where == "end":
            trails.move(id, None, len(trails.children(None)))
            return
        row = model.rows[row_index]
        if row.id == id:
            return
        if where == "after" and row.expanded:  # the gap below an open row is its first child's place
            trails.move(id, row.id, 0)
        elif where == "into":
            trails.move(id, row.id, len(trails.children(row.id)))
            model.expanded.add(row.id)
            model.rebuild()
        else:
            parent = trails.get(row.id).parent_id
            siblings = [n.id for n in trails.children(parent) if n.id != id]
            trails.move(id, parent, siblings.index(row.id) + (where == "after"))

    def paintEvent(self, e) -> None:
        super().paintEvent(e)
        if self._drop is None or self._drop[0] >= len(self.model().rows):
            return
        i, where = self._drop
        rect = self.visualRect(self.model().index(i)).adjusted(4, 1, -4, -1)
        painter = QPainter(self.viewport())
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        painter.setPen(QPen(QColor(self._theme.palette.accent), 2))
        if where == "into":
            painter.drawRoundedRect(rect, 6, 6)
        else:
            y = rect.top() if where == "before" else rect.bottom()
            left = RowDelegate.chevron_rect(rect, self.model().rows[i]).left()
            painter.drawLine(left, y, rect.right(), y)
        painter.end()

    def viewportEvent(self, e) -> bool:
        if e.type() == QEvent.Type.Leave:
            self.viewport().update()
        return super().viewportEvent(e)
