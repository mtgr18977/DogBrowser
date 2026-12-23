import time

import pytest

from dogbrowser import adblock
from dogbrowser.adblock import BLOCK, REDIRECT, Adblocker, Engine

RULES = """||ads.example.com^
@@||ads.example.com/ok.js
example.org##.banner-ad
##.sponsored-box
"""


def test_blocks_hides_and_survives_the_cache():
    e = Engine.deserialize(Engine.from_rules(RULES).serialize())
    page = "https://news.example.org/"
    assert e.check("https://ads.example.com/track.js", page, "script")[0] == BLOCK
    assert e.check("https://ads.example.com/ok.js", page, "script")[0] == 0
    assert e.check("não é um endereço\0", page, "script")[0] <= 0
    assert ".banner-ad" in e.cosmetic("https://example.org/a")["hide_selectors"]
    assert e.generic_selectors(["sponsored-box", "x"], [], []) == [".sponsored-box"]
    with pytest.raises(ValueError):
        Engine.deserialize(b"lixo")


def test_bundled_scriptlets_and_redirects(tmp_path, monkeypatch):
    noop = '[{"name":"noop.js","aliases":[],"kind":{"mime":"application/javascript"},"content":"%s"}]'
    shipped, real = tmp_path / "shipped.json", adblock.data_file
    shipped.write_text(noop % "KGZ1bmN0aW9uKCl7fSkoKQ==")
    monkeypatch.setattr(adblock, "data_file", lambda name: shipped if name == "resources.json" else real(name))
    # Older versions downloaded this file: only the one that ships with the app counts.
    cache = tmp_path / "cache"
    cache.mkdir()
    (cache / "resources.json").write_text(noop % "YmFpeGFkbw==")
    blocker = Adblocker(cache, True)
    e = Engine.from_rules("||t.example^$script,redirect=noop.js\n", "example.org##+js(set-constant, dogTest, true)\n")
    blocker._load_resources(e)
    code, body = e.check("https://t.example/x.js", "https://example.org/", "script")
    assert code == REDIRECT and body == "data:application/javascript;base64,KGZ1bmN0aW9uKCl7fSkoKQ=="
    assert "dogTest" in e.cosmetic("https://example.org/")["injected_script"]


def test_refresh_falls_back_and_then_uses_the_cache(tmp_path, monkeypatch):
    asked = []

    def download(url):
        asked.append(url)
        if "easylist.to" in url or "github.io" in url:
            raise OSError("fora do ar")
        return RULES if url.endswith("easylist.txt") else "! vazia"

    monkeypatch.setattr(adblock, "_download", download)
    (tmp_path / "resources.json").write_text("[]")
    changes = []
    b = Adblocker(tmp_path, True, lambda: changes.append(1))
    b.refresh()
    assert changes and b.engine.check("https://ads.example.com/x", "https://a.example/", "image")[0] == BLOCK
    assert not any(url.endswith(".json") for url in asked) and not (tmp_path / "resources.json").exists()

    asked.clear()
    again = Adblocker(tmp_path, True)
    again.start()
    assert again.engine and not asked, "a fresh cache needs no download"
    off = Adblocker(tmp_path, False)
    off.start()
    time.sleep(0.05)
    assert off.engine is None and not asked
