import json

import pytest

from dogbrowser.core.widevine import Module, find, needs_widevine, with_flag

CHROMIUM = "_platform_specific/linux_x64/libwidevinecdm.so"


@pytest.fixture
def computer(tmp_path):
    home, root = tmp_path / "home", tmp_path / "root"
    home.mkdir()
    root.mkdir()
    return home, root


def install(folder, library, version=None):
    path = folder / library
    path.parent.mkdir(parents=True)
    path.write_bytes(b"")
    if version is not None:
        (folder / "manifest.json").write_text(json.dumps({"version": version}))
    return path


def test_nothing_installed(computer):
    assert find(*computer) is None


@pytest.mark.parametrize(
    ("place", "library"),
    [
        ("home/.config/chromium/WidevineCdm/4.10.3050.0", CHROMIUM),
        ("home/.config/BraveSoftware/Brave-Browser/WidevineCdm/4.10.3050.0", CHROMIUM),
        ("home/.mozilla/firefox/abc.default/gmp-widevinecdm/4.10.3050.0", "libwidevinecdm.so"),
        ("home/.config/mozilla/firefox/abc.default/gmp-widevinecdm/4.10.3050.0", "libwidevinecdm.so"),
        ("root/opt/google/chrome/WidevineCdm", CHROMIUM),
        ("root/usr/lib/chromium/WidevineCdm", CHROMIUM),
    ],
)
def test_finds_what_each_browser_installs(computer, place, library):
    path = install(computer[0].parent / place, library, "4.10.3050.0")
    assert find(*computer) == Module(path, "4.10.3050.0")


def test_the_newest_wins_by_number(computer):
    home, root = computer
    install(home / ".config/chromium/WidevineCdm/4.10.999.0", CHROMIUM, "4.10.999.0")
    newest = install(root / "opt/google/chrome/WidevineCdm", CHROMIUM, "4.10.3050.0")
    (root / "usr/lib/chromium").mkdir(parents=True)
    (root / "usr/lib/chromium/libwidevinecdm.so").write_bytes(b"")  # no version at all
    assert find(home, root).path == newest


@pytest.mark.parametrize("manifest", ["{", "[]", '{"version": 4}', '{"version": "nova"}'])
def test_a_bad_manifest_is_only_an_unknown_version(computer, manifest):
    folder = computer[1] / "opt/google/chrome/WidevineCdm"
    path = install(folder, CHROMIUM)
    (folder / "manifest.json").write_text(manifest)
    assert find(*computer) == Module(path, "")


def test_flags(tmp_path):
    module = Module(tmp_path / "lib.so", "")
    assert with_flag("", None) == ""
    assert with_flag("--disable-gpu", module) == f"--disable-gpu --widevine-path={module.path}"
    assert with_flag("--widevine-path=/meu.so", module) == "--widevine-path=/meu.so"
    assert with_flag("", Module(tmp_path / "a b.so", "")) == f'"--widevine-path={tmp_path}/a b.so"'


def test_sites_that_need_it():
    assert needs_widevine("www.netflix.com") and needs_widevine("open.spotify.com")
    assert not needs_widevine("notnetflix.com") and not needs_widevine("spotify.com") and not needs_widevine(None)
