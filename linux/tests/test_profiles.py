import json
from pathlib import Path

import pytest

from dogbrowser.core.profiles import DEFAULT_ID, Profile, Profiles


@pytest.fixture
def profiles(tmp_path):
    (tmp_path / "data").mkdir()
    (tmp_path / "cache").mkdir()
    return Profiles(tmp_path / "data", tmp_path / "cache")


def test_the_default_keeps_the_old_folder(profiles):
    (default,) = profiles.all
    assert default.is_default and default.name == "Pessoal"
    assert profiles.data_dir(default) == profiles.data_root and profiles.cache_dir(default) == profiles.cache_root


def test_create_rename_and_delete_persist(profiles):
    work = profiles.create("Trabalho Ágil / Cliente", "💼")
    assert work.id.startswith("trabalho-agil-cliente-")
    folder = profiles.data_dir(work)
    assert folder == profiles.data_root / "profiles" / work.id
    profiles.rename(work.id, "  Trabalho  ", "💼")
    again = Profiles(profiles.data_root, profiles.cache_root)
    assert again.all[1].display_name == "💼 Trabalho"

    for f in (folder, profiles.cache_dir(work)):
        f.mkdir(parents=True)
        (f / "x").write_text("x")
    (profiles.data_root / "dog.db").write_text("do perfil padrão")
    again.delete(work)
    assert not folder.exists() and not profiles.cache_dir(work).exists()
    assert (profiles.data_root / "dog.db").exists()
    assert [p.id for p in profiles.all] == [DEFAULT_ID]
    with pytest.raises(ValueError):
        profiles.delete(profiles.all[0])


def test_two_windows_do_not_undo_each_other(profiles):
    other = Profiles(profiles.data_root, profiles.cache_root)
    a, b = profiles.create("A"), other.create("B")
    profiles.rename(a.id, "A2")
    assert [p.name for p in other.all] == ["Pessoal", "A2", "B"] and other.find(b.id) == b


def test_find_by_id_or_by_a_name_only_one_has(profiles):
    school = profiles.create("Faculdade")
    assert profiles.find(school.id) == school and profiles.find("faculdade") == school
    assert profiles.find("Pessoal").is_default
    profiles.create("faculdade")
    assert profiles.find("Faculdade") is None and profiles.find("nada") is None


def test_a_broken_or_hostile_list_is_safe(profiles):
    file = profiles.data_root / "profiles.json"
    ids = ["../..", ".", " ", "", "ok-1\n", 3, "ok-1"]
    file.write_text(json.dumps([*({"id": i, "name": "x"} for i in ids), "texto"]))
    assert [p.id for p in profiles.all] == [DEFAULT_ID, "ok-1"]
    for text in ("{ quebrado", "{}", "null"):
        file.write_text(text)
        assert [p.id for p in profiles.all] == [DEFAULT_ID]


def test_each_profile_syncs_in_its_own_folder():
    drive = Path("/drive")
    default, work = Profile(DEFAULT_ID, "Pessoal"), Profile("t-1", "Cliente: A/B.")
    assert default.sync_folder(drive) == default.sync_folder(drive / "DogBrowser") == drive / "DogBrowser"
    mine = drive / "DogBrowser" / "Perfis" / "Cliente_ A_B"
    assert work.sync_folder(drive) == work.sync_folder(drive / "DogBrowser") == work.sync_folder(mine) == mine
