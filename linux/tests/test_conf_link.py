import os

import pytest

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")
pytest.importorskip("PySide6.QtWidgets")

from PySide6.QtTest import QTest  # noqa: E402
from PySide6.QtWidgets import QApplication  # noqa: E402

from dogbrowser.core.sites import SiteRule, SiteRules  # noqa: E402
from dogbrowser.core.store import Store  # noqa: E402
from dogbrowser.services import ConfLink  # noqa: E402


class Dog:
    def __init__(self, db):
        self.store = Store(db)
        self.sites = SiteRules(self.store.load_site_rules(), self.save_rule)
        self.link = ConfLink(self.store, self.sites)
        self.applied = []
        self.link.applied.connect(self.applied.append)

    def save_rule(self, rule):
        self.store.save_site_rule(rule)
        self.link.changed()

    def close(self):
        self.link.finish()
        self.store.close()


@pytest.fixture
def start(tmp_path):
    app = QApplication.instance() or QApplication([])
    open_dogs = []

    def make():
        for d in open_dogs:
            d.close()
        open_dogs[:] = [Dog(tmp_path / "dog.db")]
        return open_dogs[0]

    yield make
    open_dogs[0].close()
    app.processEvents()


def wait(condition):
    for _ in range(100):
        if condition():
            return
        QTest.qWait(50)
    raise AssertionError("waited 5 s")


def test_a_new_file_follows_every_change(start, tmp_path):
    dog, file = start(), tmp_path / "dog.conf"
    dog.store.set("appearance.theme", "dark")
    assert dog.link.link(file) == []
    assert "tema = escuro" in file.read_text("utf-8")
    dog.store.set("appearance.theme", "light")
    dog.sites.set(SiteRule("example.com", adblock_paused=True))
    wait(lambda: "tema = claro" in file.read_text("utf-8"))
    assert "example.com = bloqueador_pausado" in file.read_text("utf-8")
    QTest.qWait(700)
    assert not dog.applied, "Dog must not read back what it wrote"


def test_an_edit_applies_while_dog_is_open(start, tmp_path):
    dog, file = start(), tmp_path / "dog.conf"
    dog.link.link(file)
    for theme in ("escuro", "claro"):  # twice: an editor replaces the file, and the watch must survive it
        (tmp_path / "novo").write_text(f"[aparencia]\ntema = {theme}\nnada = 1\n", encoding="utf-8")
        os.replace(tmp_path / "novo", file)
        stored = {"escuro": "dark", "claro": "light"}[theme]
        wait(lambda stored=stored: dog.store.get("appearance.theme") == stored)
    assert len(dog.applied[-1]) == 1, "the unknown line is a warning"


def test_an_edit_made_while_closed_applies_at_start(start, tmp_path):
    dog, file = start(), tmp_path / "dog.conf"
    dog.link.link(file)
    dog.store.set("appearance.accent", "oceano")  # still waiting to be written when Dog closes
    dog = start()
    assert "destaque = oceano" in file.read_text("utf-8")
    dog.link.start()
    assert not dog.applied
    file.write_text("[aparencia]\ndestaque = cereja\n", encoding="utf-8")
    dog = start()
    dog.link.start()
    assert dog.store.get("appearance.accent") == "cereja" and dog.applied == [[]]


def test_a_dotfiles_link_stays_a_link(start, tmp_path):
    real, file = tmp_path / "dotfiles" / "dog.conf", tmp_path / "dog.conf"
    real.parent.mkdir()
    real.write_text("[bloqueador]\nligado = não\n", encoding="utf-8")
    file.symlink_to(real)
    dog = start()
    dog.link.link(file)
    assert dog.store.get("adblock.enabled") == "false"
    dog.store.set("adblock.enabled", True)
    dog.link.write()
    assert file.is_symlink() and "ligado = sim" in real.read_text("utf-8")
    assert [p.name for p in real.parent.iterdir()] == ["dog.conf"], "no temporary file left behind"


def test_refuses_a_file_that_is_not_ours(start, tmp_path):
    dog, notes = start(), tmp_path / "notas.txt"
    notes.write_text("comprar pão\n", encoding="utf-8")
    with pytest.raises(ValueError):
        dog.link.link(notes)
    assert dog.link.path is None and notes.read_text("utf-8") == "comprar pão\n"


def test_a_missing_folder_is_not_created(start, tmp_path):
    dog, folder = start(), tmp_path / "drive"
    folder.mkdir()
    dog.link.link(folder / "dog.conf")
    (folder / "dog.conf").unlink()
    folder.rmdir()  # the drive is not mounted
    dog.store.set("appearance.theme", "dark")
    dog.link.write()
    assert dog.link.error and not folder.exists()
    folder.mkdir()
    dog.link.write()
    assert not dog.link.error and "tema = escuro" in (folder / "dog.conf").read_text("utf-8")
