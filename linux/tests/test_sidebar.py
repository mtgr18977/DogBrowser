import os

import pytest

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")
QtWidgets = pytest.importorskip("PySide6.QtWidgets")

from dogbrowser.core.appearance import palette  # noqa: E402
from dogbrowser.core.store import Store  # noqa: E402
from dogbrowser.core.trails import MoveError, TrailStore  # noqa: E402
from dogbrowser.sidebar import TreeModel, TreeView  # noqa: E402


class PlainTheme:
    palette = palette(False, "caramelo")


@pytest.fixture
def tree():
    app = QtWidgets.QApplication.instance() or QtWidgets.QApplication([])
    trails = TrailStore(Store())
    model = TreeModel(trails, lambda id: None)
    view = TreeView(model, PlainTheme())
    head = trails.ensure_trailhead()
    for name in "abc":
        trails.add_child(head.id, f"https://{name}.example/", name)
    model.expanded.add(head.id)
    model.rebuild()
    yield view
    view.deleteLater()
    app.processEvents()


def shape(view) -> list[tuple[int, str]]:
    view.model().rebuild()
    return [(r.depth, r.title) for r in view.model().rows]


@pytest.mark.parametrize(
    "dragged, target, where, result",
    [
        ("c", "a", "before", [(0, "H"), (1, "c"), (1, "a"), (1, "b")]),
        ("a", "b", "after", [(0, "H"), (1, "b"), (1, "a"), (1, "c")]),
        ("c", "a", "into", [(0, "H"), (1, "a"), (2, "c"), (1, "b")]),
        ("c", "H", "after", [(0, "H"), (1, "c"), (1, "a"), (1, "b")]),
        ("b", "", "end", [(0, "H"), (1, "a"), (1, "c"), (0, "b")]),
        ("a", "a", "into", [(0, "H"), (1, "a"), (1, "b"), (1, "c")]),
    ],
)
def test_drops(tree, dragged, target, where, result):
    rows = tree.model().rows
    tree.model().trails.rename(rows[0].id, "H")
    shape(tree)
    rows = {r.title: (i, r.id) for i, r in enumerate(tree.model().rows)}
    tree.move_node(rows[dragged][1], rows[target][0] if target else 0, where)
    assert shape(tree) == result


def test_a_farejada_cannot_go_inside_its_own_page(tree):
    rows = tree.model().rows
    with pytest.raises(MoveError):
        tree.move_node(rows[0].id, 1, "into")


def test_search_rows_and_empty_names(tree):
    model = tree.model()
    model.query = "b.example"
    assert shape(tree) == [(0, "b")]
    assert not model.setData(model.index(0), "   ")
    assert model.setData(model.index(0), "Bê")
    assert shape(tree) == [(0, "Bê")]
