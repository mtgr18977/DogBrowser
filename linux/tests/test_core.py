import json

import pytest

from dogbrowser.core import appearance, bookmarks, conf, markdown, stamp, urls
from dogbrowser.core.router import Action, Origin, Request, Router
from dogbrowser.core.sites import PopupPolicy, SiteRule, SiteRules
from dogbrowser.core.store import Store
from dogbrowser.core.sync import FolderSync
from dogbrowser.core.trails import Kind, MoveError, TrailStore


@pytest.fixture
def store():
    s = Store()
    yield s
    s.close()


@pytest.fixture
def trails(store):
    return TrailStore(store)


# ---- stamps ----


def test_stamps_keep_every_dotnet_tick():
    text = "2026-12-16T15:32:22.1234567+00:00"
    assert stamp.to_iso(stamp.parse(text)) == text
    assert stamp.parse("2026-12-16T12:32:22.1234567-03:00") == stamp.parse(text)
    assert stamp.parse("2026-12-16T15:32:22Z") == stamp.parse("2026-12-16T15:32:22")
    assert stamp.parse("0001-01-01T00:00:00+00:00") == 0
    assert stamp.parse("1970-01-01") == stamp.UNIX_EPOCH_TICKS


@pytest.mark.parametrize("text", [None, "", "ontem", "2026-13-01", "2026-02-30T00:00:00Z", "2026-12-16T25:00:00Z"])
def test_bad_dates(text):
    assert stamp.parse(text) is None


# ---- addresses ----


@pytest.mark.parametrize(
    "a, b, same",
    [
        ("https://www.example.com/a/", "http://example.com/a#x", True),
        ("https://example.com/?utm_source=x&id=1", "https://example.com/?id=1&fbclid=2", True),
        ("https://example.com/?id=1", "https://example.com/?id=2", False),
        ("https://example.com:443/", "https://example.com", True),
        ("https://example.com:8443/", "https://example.com", False),
        ("about:blank", "about:blank", False),
    ],
)
def test_same_page(a, b, same):
    assert urls.same_page(a, b) is same


@pytest.mark.parametrize(
    "typed, url",
    [
        ("example.com", "https://example.com"),
        ("example.com:8080/x?y", "https://example.com:8080/x?y"),
        ("localhost:3000", "http://localhost:3000"),
        ("127.0.0.1:8000/x", "http://127.0.0.1:8000/x"),
        ("192.168.0.1", "https://192.168.0.1"),
        ("pão de queijo", "https://duckduckgo.com/?q=p%C3%A3o%20de%20queijo"),
        ("a+b", "https://duckduckgo.com/?q=a%2Bb"),
        ("http://x.com/a b", "https://duckduckgo.com/?q=http%3A%2F%2Fx.com%2Fa%20b"),
        ("javascript:alert(1)", "https://duckduckgo.com/?q=javascript%3Aalert%281%29"),
        ("", "about:blank"),
    ],
)
def test_typed(typed, url):
    assert urls.from_typed(typed) == url


def test_a_search_template_must_be_a_web_address():
    assert urls.from_typed("dog", "https://busca.example/?s={0}") == "https://busca.example/?s=dog"
    assert urls.from_typed("dog", "javascript:{0}").startswith("https://duckduckgo.com/")


@pytest.mark.parametrize(
    "url", ["file:///etc/passwd", "javascript:alert(1)", "https://", "http://[::1", "http://a:b/", None]
)
def test_not_web(url):
    assert not urls.is_web(url)


def test_external_apps():
    assert urls.is_external_app("mailto:a@example.com")
    assert not urls.is_external_app("javascript:alert(1)")
    assert not urls.is_external_app("chrome://settings")


def test_launch_arguments(tmp_path):
    page = tmp_path / "minha página.html"
    page.write_text("x")
    assert urls.from_args(["--x", "https://example.com/"]) == "https://example.com/"
    assert urls.from_args([str(page)]) == page.as_uri()
    assert urls.from_args([page.as_uri()]) == page.as_uri()
    assert urls.from_args(["javascript:alert(1)", str(tmp_path / "nao-existe.html"), "/etc/passwd"]) is None


# ---- tree ----


def test_the_tree_survives_a_restart(tmp_path):
    path = tmp_path / "perfil" / "dog.db"
    first = Store(path)
    t = TrailStore(first)
    head = t.ensure_trailhead()
    page = t.add_child(head.id, "https://example.com/", "Exemplo")
    t.add_child(page.id, "https://example.com/2")
    first.save_window({head.id}, page.id)
    first.close()

    again = Store(path)
    t = TrailStore(again)
    assert [n.url for n in t.open_pages()] == ["https://example.com/", "https://example.com/2"]
    assert t.get(page.id).title == "Exemplo"
    assert again.load_window() == ({head.id}, page.id)
    assert t.ensure_trailhead().id == head.id


def test_close_and_reopen_a_subtree(trails):
    head = trails.ensure_trailhead()
    a = trails.add_child(head.id, "https://a.example/")
    b = trails.add_child(a.id, "https://b.example/")
    c = trails.add_child(head.id, "https://c.example/")
    assert trails.focus_after_close(c.id) is b
    trails.close(b.id)
    trails.close(a.id)
    assert trails.open_pages() == [c]
    assert trails.find_open("https://a.example/") is None
    assert trails.recently_closed()[0] is a
    trails.reopen_last()
    assert trails.open_pages() == [a, c], "b had been closed on its own"
    trails.reopen_last()
    assert trails.open_pages() == [a, b, c]


def test_moves_and_order(trails):
    head = trails.ensure_trailhead()
    a, b, c = (trails.add_child(head.id, f"https://{x}.example/") for x in "abc")
    trails.move(c.id, head.id, 0)
    assert trails.children(head.id) == [c, a, b]
    trails.move(a.id, b.id, 0)
    assert trails.children(b.id) == [a]
    with pytest.raises(MoveError):
        trails.move(b.id, a.id, 0)
    assert trails.children(head.id) == [c, b]
    for i in range(80):  # runs out of precision between two keys and must renumber
        trails.add_sibling(c.id, f"https://s{i}.example/")
    urls_ = [n.url for n in trails.children(head.id)]
    assert urls_[1] == "https://s79.example/" and urls_[80] == "https://s0.example/" and urls_[-1] == b.url


def test_next_page_wraps(trails):
    head = trails.ensure_trailhead()
    a = trails.add_child(head.id, "https://a.example/")
    assert trails.next_page(a.id) is None
    b = trails.add_child(a.id, "https://b.example/")
    assert trails.next_page(b.id) is a and trails.next_page(a.id, backwards=True) is b
    assert trails.next_page(head.id) is a


def test_purge_keeps_what_is_still_open(trails):
    head = trails.ensure_trailhead()
    a = trails.add_child(head.id, "https://a.example/")
    b = trails.add_child(a.id, "https://b.example/")
    trails.close(a.id)
    b.closed_at = None
    assert trails.purge_closed(stamp.now() + 1) == 0
    b.closed_at = a.closed_at
    assert trails.purge_closed(stamp.now() + 1) == 1
    assert trails.get(b.id) is None


def test_search_ignores_accents(trails):
    head = trails.ensure_trailhead()
    a = trails.add_child(head.id, "https://receitas.example/pao", "Pão de queijo")
    trails.add_child(head.id, "https://example.com/", "Outra")
    trails.close(a.id)
    hits = trails.search("PAO receitas")
    assert [h.node for h in hits] == [a] and hits[0].path == ["Minha farejada"]
    assert trails.search("  ") == []


# ---- routing ----


def test_routing(trails):
    router = Router(trails, SiteRules([SiteRule("loja.example", popup_policy=PopupPolicy.ALWAYS_POPUP)]))
    head = trails.ensure_trailhead()
    page = trails.add_child(head.id, "https://a.example/")

    def action(url, origin=Origin.LINK, **kw):
        return router.decide(Request(url, origin, source_id=page.id, **kw)).action

    assert action("https://b.example/") == Action.CHILD
    assert action("https://b.example/", shift=True) == Action.SIBLING
    assert action("https://a.example/#x") == Action.STAY
    assert action("https://a.example/", alt=True) == Action.CHILD
    assert action("https://b.example/", Origin.TYPED, trailhead_id=head.id) == Action.IN_TRAILHEAD
    assert action("https://b.example/", Origin.NEW_WINDOW) == Action.CHILD
    assert action("https://b.example/", Origin.NEW_WINDOW, sized=True) == Action.POPUP
    assert action("about:blank", Origin.NEW_WINDOW) == Action.POPUP
    other = trails.add_child(head.id, "https://b.example/")
    assert router.decide(Request("http://www.b.example", Origin.LINK, source_id=page.id)).node_id == other.id
    shop = trails.add_child(head.id, "https://loja.example/")
    assert router.decide(Request("https://z.example/", Origin.NEW_WINDOW, source_id=shop.id)).action == Action.POPUP


def test_the_most_specific_site_rule_wins():
    sites = SiteRules([SiteRule("google.com", adblock_paused=True)])
    assert sites.rule_for("https://mail.google.com/x").links_in_place
    assert sites.rule_for("https://www.google.com/").adblock_paused
    assert sites.rule_for("https://notgoogle.com/") == SiteRule("notgoogle.com")


# ---- history and settings ----


def test_history(store):
    at = stamp.now()
    store.add_visit("https://a.example/", "Pão", at)
    store.add_visit("https://a.example/", "", at + 60 * stamp.TICKS_PER_SECOND)
    store.add_visit("https://b.example/", "B", at + stamp.DAY)
    store.add_visit("file:///etc/passwd", "x", at)
    assert [(v.url, v.title, v.count) for v in store.history()] == [
        ("https://b.example/", "B", 1),
        ("https://a.example/", "Pão", 2),
    ]
    assert [v.url for v in store.history("pao")] == ["https://a.example/"]
    store.clear_history(since=at + stamp.DAY)
    assert len(store.history()) == 1


def test_conf_round_trip(store):
    store.set("appearance.theme", "dark")
    store.set("adblock.enabled", False)
    store.set("reader.width", "wide")
    rules = [SiteRule("example.com", links_in_place=True, popup_policy=PopupPolicy.ALWAYS_PAGE)]
    text = conf.export(store.get, rules, "Casa")
    assert "tema = escuro" in text and "ligado = não" in text and "largura = larga" in text
    data = conf.parse("\ufeff" + text)
    assert data.settings == {"appearance.theme": "dark", "adblock.enabled": "false", "reader.width": "wide"}
    assert data.sites == rules and not data.warnings


def test_conf_mistakes_become_warnings():
    data = conf.parse("[Barra lateral]\nlargura = 9999\nsem igual\n[aparência]\ntema = roxo\n[sites]\nx.com = voar\n")
    assert data.settings == {"layout.sidebarWidth": "640"}
    assert len(data.warnings) == 3


# ---- sync ----

WINDOWS_FILE = r"""
{"format":"dogbrowser-sync/1","deviceId":"pc1","deviceName":"DESKTOP","writtenAt":"2026-12-16T15:00:00.1234567+00:00",
 "nodes":[
  {"uid":"aaaa","sortKey":1,"kind":"trailhead","title":"Trabalho","createdAt":"2026-12-16T14:00:00+00:00","updatedAt":"2026-12-16T14:00:00+00:00"},
  {"uid":"bbbb","parentUid":"aaaa","sortKey":1.5,"kind":"page","title":"Exemplo","url":"https://example.com/","createdAt":"2026-12-16T14:01:00+00:00","updatedAt":"2026-12-16T14:01:00.0000001+00:00"},
  {"uid":"cccc","parentUid":"bbbb","sortKey":1,"kind":"page","title":"Fechada","url":"file:///etc/passwd","createdAt":"2026-12-16T14:02:00+00:00","closedAt":"2026-12-16T14:03:00+00:00","updatedAt":"2026-12-16T14:03:00+00:00"}],
 "tombstones":[{"uid":"dead","deletedAt":"2026-12-16T13:00:00+00:00"}],
 "siteRules":[{"domain":"example.com","linksInPlace":true,"adblockPaused":false,"popupPolicy":"alwaysPage","updatedAt":"2026-12-16T14:00:00+00:00"}],
 "settings":[{"key":"appearance.accent","value":"oceano","updatedAt":"2026-12-16T14:00:00+00:00"},
             {"key":"sync.folder","value":"G:\\Meu Drive","updatedAt":"2026-12-16T14:00:00+00:00"}]}
"""


class Device:
    def __init__(self, folder, name):
        self.store = Store()
        self.trails = TrailStore(self.store)
        self.sites = SiteRules(on_change=self.store.save_site_rule)
        self.sync = FolderSync(folder, name, name, self.trails, self.sites, self.store)


def test_reads_the_windows_file(tmp_path):
    (tmp_path / "dog-pc1.json").write_text(WINDOWS_FILE, encoding="utf-8")
    d = Device(tmp_path, "linux1")
    r = d.sync.pull()
    assert (r.devices, r.nodes, r.rules, r.settings) == (1, 3, 1, 1)
    head = d.trails.children(None)[0]
    page = d.trails.children(head.id)[0]
    assert (head.kind, head.title, page.url) == (Kind.TRAILHEAD, "Trabalho", "https://example.com/")
    assert stamp.to_iso(page.updated_at) == "2026-12-16T14:01:00.0000001+00:00"
    closed = d.trails.children(page.id, include_closed=True)[0]
    assert not closed.is_open and closed.url is None, "only web addresses come in from outside"
    assert d.sites.rule_for("https://example.com/x").popup_policy == PopupPolicy.ALWAYS_PAGE
    assert d.store.get("appearance.accent") == "oceano" and d.store.get("sync.folder") is None
    assert not d.sync.pull().changed, "a second pull finds nothing new"


def test_writes_what_windows_expects(tmp_path):
    d = Device(tmp_path, "linux1")
    head = d.trails.ensure_trailhead()
    d.trails.add_child(head.id, "https://example.com/", "Pão")
    d.store.set("appearance.theme", "dark")
    d.store.set("sync.folder", "/x")
    d.sync.push()
    doc = json.loads((tmp_path / "dog-linux1.json").read_text("utf-8"))
    assert doc["format"] == "dogbrowser-sync/1"
    page = next(n for n in doc["nodes"] if n["kind"] == "page")
    assert page["title"] == "Pão" and page["parentUid"] == head.uid and "closedAt" not in page
    assert [s["key"] for s in doc["settings"]] == ["appearance.theme"]
    assert [p.name for p in tmp_path.iterdir()] == ["dog-linux1.json"], "no temporary file left behind"


def test_two_devices_converge(tmp_path):
    a, b = Device(tmp_path, "a"), Device(tmp_path, "b")
    head = a.trails.ensure_trailhead()
    p1 = a.trails.add_child(head.id, "https://1.example/")
    p2 = a.trails.add_child(head.id, "https://2.example/")
    a.sync.push()
    b.sync.pull()
    on_b = {n.uid: n for n in b.trails.open_pages()}
    b.trails.rename(on_b[p1.uid].id, "Um")
    b.trails.move(on_b[p1.uid].id, on_b[p2.uid].id, 0)
    a.trails.move(p2.id, p1.id, 0)  # crossed moves: together they would make a cycle
    b.sync.push()
    a.sync.push()
    a.sync.pull()
    b.sync.pull()
    for d in (a, b):
        assert len(d.trails.open_pages()) == 2, "no page is lost in a cycle"
    a.trails.delete(p2.id)
    a.sync.push()
    b.sync.pull()
    assert p2.uid not in {n.uid for n in b.trails.open_pages()}


@pytest.mark.parametrize("text", ["", "[]", "{", '{"format":"dogbrowser-sync/9","deviceId":"x"}',
                                  '{"format":"dogbrowser-sync/1","deviceId":"x","nodes":[{"title":1}]}'])  # fmt: skip
def test_broken_sync_files_are_skipped(tmp_path, text):
    (tmp_path / "dog-x.json").write_text(text)
    r = Device(tmp_path, "a").sync.pull()
    assert r.unreadable == 1 and not r.changed


# ---- colors ----


@pytest.mark.parametrize("dark", [False, True])
@pytest.mark.parametrize("accent", appearance.ACCENTS)
def test_colors_are_readable(dark, accent):
    p = appearance.palette(dark, accent)
    assert appearance.contrast(p.accent, p.window) >= 4.5
    assert appearance.contrast(p.text, p.selected) >= 7
    for c in appearance.reader_config(appearance.reader_prefs({}), dark, accent)["colors"].values():
        assert appearance.contrast(c["link"], c["bg"]) >= 4.5


def test_reader_prefs_accept_only_known_values():
    assert appearance.reader_prefs({"theme": "x", "size": 99, "font": "SANS"}) == {
        "theme": "auto", "font": "sans", "width": "medium", "size": 32}  # fmt: skip


# ---- bookmarks ----

CHROMIUM_FILE = """
{"roots":{
  "bookmark_bar":{"type":"folder","name":"Bookmarks bar","children":[
    {"type":"url","name":"Gmail","url":"https://mail.google.com/"},
    {"type":"folder","name":"Trabalho","children":[
      {"type":"url","name":"Claude","url":"https://claude.ai/"},
      {"type":"url","name":"Config","url":"chrome://settings/"}]},
    {"type":"folder","name":"Vazia","children":[]}]},
  "other":{"type":"folder","name":"Other","children":[{"type":"url","name":"YouTube","url":"https://www.youtube.com/"}]},
  "synced":{"type":"folder","name":"Mobile","children":[]}}}
"""
EXPORTED_HTML = """<!DOCTYPE NETSCAPE-Bookmark-file-1>
<TITLE>Bookmarks</TITLE><H1>Bookmarks</H1>
<DL><p>
  <DT><H3 ADD_DATE="1">Barra</H3>
  <DL><p>
    <DT><A HREF="https://fastmail.com/" ICON="data:image/png;base64,AAA">Fastmail &amp; cia</A>
    <DT><H3>Notícias</H3>
    <DL><p>
      <DT><A HREF="https://example.com/?a=1&amp;b=2">Exemplo</A>
      <DT><A HREF="javascript:alert(1)">Bookmarklet</A>
    </DL><p>
  </DL><p>
  <DT><A HREF="https://www.youtube.com/">YouTube</A>
</DL><p>
"""


def outline(items):
    return [(b.title, b.url or outline(b.children)) for b in items]


def test_chromium_bookmarks_become_a_farejada(trails):
    found = bookmarks.parse_chromium(CHROMIUM_FILE)
    assert outline(found) == [
        ("Barra de favoritos", [("Gmail", "https://mail.google.com/"), ("Trabalho", [("Claude", "https://claude.ai/")])]),
        ("Outros favoritos", [("YouTube", "https://www.youtube.com/")]),
    ]  # fmt: skip
    head = bookmarks.add_to_tree(trails, found, "Favoritos do Chromium")
    bar, other = trails.children(head.id)
    assert (head.kind, bar.kind, other.title) == (Kind.TRAILHEAD, Kind.FOLDER, "Outros favoritos")
    assert [n.title for n in trails.children(bar.id)] == ["Gmail", "Trabalho"]
    only_bar = bookmarks.add_to_tree(trails, found[:1], "Barra")
    assert [n.title for n in trails.children(only_bar.id)] == ["Gmail", "Trabalho"], "one folder needs no extra level"


def test_exported_html_bookmarks():
    news = ("Notícias", [("Exemplo", "https://example.com/?a=1&b=2")])
    whole = [("Barra", [("Fastmail & cia", "https://fastmail.com/"), news]), ("YouTube", "https://www.youtube.com/")]
    assert outline(bookmarks.parse_html(EXPORTED_HTML)) == whole
    cut_short = EXPORTED_HTML[: EXPORTED_HTML.index("</DL>")]
    assert outline(bookmarks.parse_html(cut_short)) == whole[:1]


def test_nothing_to_import(trails, tmp_path):
    assert bookmarks.add_to_tree(trails, bookmarks.parse_html("<p>oi"), "x") is None and not trails.children(None)
    for text in ("{", '{"roots": 3}', '{"roots": {"other": {"children": [7]}}}'):
        (tmp_path / "Bookmarks").write_text(text)
        with pytest.raises(ValueError):
            bookmarks.parse_file(tmp_path / "Bookmarks")


def test_finds_browser_profiles_by_name(tmp_path):
    chrome = tmp_path / "google-chrome"
    for profile in ("Default", "Profile 2", "System Profile"):
        (chrome / profile).mkdir(parents=True)
        (chrome / profile / "Bookmarks").write_text(CHROMIUM_FILE)
    (chrome / "Local State").write_text('{"profile":{"info_cache":{"Default":{"name":"Pessoal"}}}}')
    (tmp_path / "chromium" / "Default").mkdir(parents=True)  # no bookmarks: not listed
    found = bookmarks.find_sources(tmp_path)
    assert [(s.browser, s.profile) for s in found] == [("Google Chrome", "Pessoal"), ("Google Chrome", "Profile 2")]


# ---- Markdown ----


def test_markdown_matches_windows_and_comes_back(trails):
    head = trails.create_trailhead("Pesquisa")
    a = trails.add_child(head.id, "https://a.com", "Página [A]")
    trails.add_child(a.id, "https://a.com/x_(1)", "A1")
    trails.add_child(head.id, "https://b.com", "B")
    text = markdown.export(trails, head)
    assert text == (
        "- Pesquisa\n  - [Página \\[A\\]](https://a.com)\n    - [A1](https://a.com/x_(1%29)\n  - [B](https://b.com)\n"
    )
    copy = markdown.add_to_tree(trails, text, "Importada")
    (folder,) = trails.children(copy.id)
    first, second = trails.children(folder.id)
    assert (folder.kind, folder.title, first.title, second.url) == (
        Kind.FOLDER,
        "Pesquisa",
        "Página [A]",
        "https://b.com",
    )
    assert trails.children(first.id)[0].url == "https://a.com/x_(1%29"


def test_markdown_from_other_apps(trails):
    text = """# Links

* [ ] [Tarefa](https://todo.example)
\t* https://bare.example
1. Pasta
   - [Dentro](<https://in.example>)
   - [Arquivo](file:///etc/passwd)
"""
    head = markdown.add_to_tree(trails, text.replace("\n", "\r\n"), "X")
    task, folder = trails.children(head.id)
    assert (task.title, trails.children(task.id)[0].url) == ("Tarefa", "https://bare.example")
    inside, file = trails.children(folder.id)
    assert (inside.url, file.kind, file.title, file.url) == ("https://in.example", Kind.FOLDER, "Arquivo", None)
    before = len(trails.children(None))
    assert markdown.add_to_tree(trails, "só um texto\n", "X") is None and len(trails.children(None)) == before


def test_a_private_store_takes_the_settings_and_writes_nothing(tmp_path):
    path = tmp_path / "dog.db"
    assert Store.private(path).settings() == {} and not path.exists()

    normal = Store(path)
    normal.set("appearance.theme", "dark")
    for key in ("sync.folder", "sync.deviceId", "conf.path", "update.auto"):
        normal.set(key, "x")
    normal.save_site_rule(SiteRule("example.com", adblock_paused=True))
    normal.add_visit("https://example.com/")

    private = Store.private(path)
    assert {k: v for k, (v, _) in private.settings().items()} == {"appearance.theme": "dark"}
    assert [(r.domain, r.adblock_paused) for r in private.load_site_rules()] == [("example.com", True)]
    assert private.history() == [] and private.load_nodes() == []
    private.set("appearance.theme", "light")
    private.add_visit("https://segredo.example/")
    assert normal.get("appearance.theme") == "dark" and len(normal.history()) == 1

    path.write_bytes(b"quebrado" * 500)
    (tmp_path / "dog.db-wal").unlink(missing_ok=True)
    assert Store.private(path).settings() == {}
