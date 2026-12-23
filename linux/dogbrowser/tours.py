"""Runs of the real app for CI: --smoke-test checks it end to end, --screenshots shows the themes.

Both use a small web server on this computer, so they need no network.
"""

from __future__ import annotations

import http.server
import os
import signal
import threading
import time
import traceback
from collections.abc import Generator
from pathlib import Path

from PySide6.QtCore import QCoreApplication, QObject, QPoint, QProcess, Qt, QTimer
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication, QMenu

from .adblock import Engine
from .core.sites import PopupPolicy, SiteRule
from .core.trails import Kind
from .services import delete_profile, profile_lock, relaunch
from .web import Popup

_CSS = """
:root{color-scheme:light dark;--t:#1b1b1a;--m:#62625e;--b:#fff;--c:#f1ede6}
@media(prefers-color-scheme:dark){:root{--t:#ededeb;--m:#a1a19c;--b:#151517;--c:#26262a}}
body{background:var(--b);color:var(--t);font:18px/1.65 Georgia,"Liberation Serif",serif;max-width:640px;margin:64px auto;padding:0 32px}
h1{font-size:42px;line-height:1.12;margin:.2em 0 .4em}small,.lead{color:var(--m)}.fig{background:var(--c);height:200px;border-radius:8px;margin:28px 0}
"""
_TEXT = (
    "Na véspera, misture partes iguais de farinha e água ao fermento. Ele está pronto quando dobra de volume e uma "
    "colherada flutua na água. Se ainda afundar, espere mais uma ou duas horas, porque pressa aqui vira um pão denso depois. "
)
_PAGES = {
    "/": ("Pão de fermentação natural", '''<a id="next" href="/levain">Como alimentar o levain</a> <a id="blank" target="_blank" href="/massa">Hidratação</a> <button id="login" onclick="window.open('/caixa','login','width=400,height=300')">Entrar</button> <button id="mostrar" onclick="navigator.mediaDevices.getDisplayMedia({video:true}).then(s=>{window.mostrou=s.getVideoTracks()[0].getSettings().displaySurface;s.getTracks().forEach(t=>t.stop())}).catch(e=>{window.mostrou=e.name})">Mostrar a tela</button> <button id="tela" onclick="document.documentElement.requestFullscreen()">Tela cheia</button>'''),
    "/levain": ("Como alimentar o levain", ""),
    "/massa": ("Hidratação da massa", ""),
    "/farinhas": ("Farinhas: qual escolher", ""),
    "/docs": ("Documentação do projeto", ""),
    "/insistente": ("Página insistente", "<script>window.open('/caixa', 'x', 'width=400,height=300')</script>"),
    "/entrar": ("Entrar na padaria", """<form method="post" action="/conta"><input id="u" name="u" type="email">
        <input id="p" name="p" type="password"><button id="ok">Entrar</button></form>"""),
    "/passo1": ("Qual é a sua conta?", """<form method="post" action="/passo2"><input id="u" autocomplete="username">
        <button id="ok">Avançar</button></form>"""),
    "/passo2": ("Qual é a sua senha?", """<form method="post" action="/conta"><input id="p" type="password">
        <button id="ok">Entrar</button></form>"""),
    "/conta": ("Minha conta", ""),
    "/caixa": ("Caixa de entrada", ""),
    "/segredo-anonimo": ("segredo-anonimo", "<script>document.cookie='nota=segredo-anonimo;max-age=9999';localStorage.nota='segredo-anonimo'</script>"),
}  # fmt: skip


class _Handler(http.server.BaseHTTPRequestHandler):
    hits: list[str] = []

    def do_POST(self) -> None:
        body = self.rfile.read(int(self.headers["Content-Length"])).decode()
        if "senha-errada" in body:
            self.path = "/entrar"
        self.do_GET()

    def do_GET(self) -> None:
        path = self.path.split("?")[0]
        self.hits.append(path)
        kind, status = "text/html; charset=utf-8", 200
        if path == "/arquivo.bin":
            self.send_response(200)
            self.send_header("Content-Type", "application/octet-stream")
            self.send_header("Content-Disposition", 'attachment; filename="arquivo.bin"')
            self.send_header("Content-Length", "5")
            self.end_headers()
            self.wfile.write(b"dogue")
            return
        if path.endswith(".js"):
            kind, body = "text/javascript", f"window.loaded=(window.loaded||'')+{path!r}"
        elif path in _PAGES:
            title, extra = _PAGES[path]
            body = (
                f"<!doctype html><html lang=pt-BR><title>{title}</title><style>{_CSS}</style>"
                "<script>window.seenAtStart=String(window.dogScriptlet)</script>"
                '<script src="/ads/track.js"></script><script crossorigin="anonymous" src="/swap/lib.js"></script><script src="/ok.js"></script>'
                f'<small>Padaria do bairro</small><h1>{title}</h1><p class="lead">Um guia sem pressa: do levain ao forno.</p>'
                f'<div class="banner-ad">ANÚNCIO</div><div class="sponsored-box">PATROCINADO</div><div class="fig"></div>'
                f"<article><p>{_TEXT * 3}</p><p>{_TEXT * 3}</p><p>{_TEXT * 4}</p></article><p>{extra}</p>"
            )
        else:
            kind, body, status = "text/plain", "não existe", 404
        self.send_response(status)
        self.send_header("Content-Type", kind)
        self.end_headers()
        self.wfile.write(body.encode())

    def log_message(self, *args) -> None:
        pass


def _serve() -> str:
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), _Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return f"http://127.0.0.1:{server.server_port}"


class _Runner(QObject):
    """Drives a generator: it yields a condition to wait for, or a number of seconds."""

    def __init__(self, steps: Generator, done, parent):
        super().__init__(parent)
        self._steps, self._done = steps, done
        self._wait = lambda: True
        self._deadline = time.monotonic() + 20
        self._timer = QTimer(self, interval=50, timeout=self._tick)
        self._timer.start()

    def _tick(self) -> None:
        try:
            if not self._wait():
                if time.monotonic() < self._deadline:
                    return
                self._steps.throw(TimeoutError("esperou 20 s"))
            step = next(self._steps)
        except StopIteration:
            self._finish("")
            return
        except BaseException:
            self._finish(traceback.format_exc())
            return
        self._deadline = time.monotonic() + 20
        if callable(step):
            self._wait = step
        else:
            until = time.monotonic() + step
            self._wait = lambda: time.monotonic() >= until

    def _finish(self, error: str) -> None:
        self._timer.stop()
        self._done(error)
        QCoreApplication.exit(1 if error else 0)


class _Js:
    """The result of a script, for "wait until it is there"."""

    def __init__(self, view, source: str, world: int = 0):
        self.value, self.done = None, False
        view.web_page.runJavaScript(source, world, self._set)

    def _set(self, value) -> None:
        self.value, self.done = value, True

    def __call__(self) -> bool:
        return self.done


def _loaded(window, title: str):
    return lambda: window.view and not window.view.loading and window.current.title == title


def _engine() -> Engine:
    return Engine.from_rules("/ads/*$script\n127.0.0.1##.banner-ad\n##.sponsored-box\n",
                             "/swap/*$script,redirect=noop.js\n127.0.0.1##+js(dog-test)\n")  # fmt: skip


def _use_test_engine(window) -> None:
    engine = _engine()
    engine.use_resources(
        '[{"name":"noop.js","aliases":[],"kind":{"mime":"application/javascript"},"content":"d2luZG93LmRvZ1N0YW5kSW49MQ=="},'
        '{"name":"dog-test.js","aliases":["dog-test"],"kind":{"mime":"application/javascript"},'
        '"content":"ZnVuY3Rpb24gZG9nVGVzdCgpeyB3aW5kb3cuZG9nU2NyaXB0bGV0PTE7IH0="}]'
    )
    window.web.blocker.engine = engine


def _click(view, id: str) -> Generator:
    """A real mouse click, so Chromium counts it as the user's."""
    js = _Js(
        view,
        f"""(() => {{ const e = document.getElementById({id!r}); e.scrollIntoView({{block: 'center'}});
        const r = e.getBoundingClientRect(); return (r.x + r.width / 2) + ' ' + (r.y + r.height / 2); }})()""",
    )
    yield js
    yield 0.3
    x, y = (int(float(n)) for n in js.value.split())
    QTest.mouseClick(view.focusProxy(), Qt.MouseButton.LeftButton, Qt.KeyboardModifier.NoModifier, QPoint(x, y))


def _profile_steps(window) -> Generator:
    """Opens a second profile for real: another process, with its own data."""
    profiles = window.profiles
    work = profiles.create("Trabalho", "💼")
    window._show_profile()
    assert window.profile_label.toolTip() == "· Pessoal" and window.windowTitle().endswith("Dog Browser · Pessoal")
    window.open_profile(work)
    folder = profiles.data_dir(work)
    lock = profile_lock(folder)
    yield lambda: lock.getLockInfo()[0] and (folder / "dog.sock").exists()
    pid = lock.getLockInfo()[0]
    assert pid != os.getpid(), "o perfil deveria abrir em outro processo"
    try:
        delete_profile(profiles, work)
    except OSError:
        pass
    else:
        raise AssertionError("apagou um perfil aberto")
    window.open_profile(work)  # already open: the second process hands over and leaves
    yield 2
    assert lock.getLockInfo()[0] == pid, "abriu o mesmo perfil duas vezes"
    os.kill(pid, signal.SIGTERM)
    yield lambda: not (folder / "dog.lock").exists()
    assert (folder / "web").is_dir() and (folder / "dog.db").exists(), "o perfil não usou a pasta dele"
    delete_profile(profiles, work)
    assert not folder.exists() and not profiles.cache_dir(work).exists() and len(profiles.all) == 1
    window._show_profile()


# A real license from Google's test server, and a real encrypted video, as Shaka Player's demo uses them.
_DRM = """
(async () => {
    const types = { v: 'video/mp4; codecs="avc1.42c01e"', a: 'audio/mp4; codecs="mp4a.40.2"' };
    const access = await navigator.requestMediaKeySystemAccess('com.widevine.alpha', [{
        initDataTypes: ['cenc'],
        videoCapabilities: [{ contentType: types.v, robustness: 'SW_SECURE_CRYPTO' }],
        audioCapabilities: [{ contentType: types.a, robustness: 'SW_SECURE_CRYPTO' }] }]);
    const keys = await access.createMediaKeys();
    window.drm = 'carregou';
    if (!%s) return;
    const video = document.body.appendChild(document.createElement('video'));
    video.muted = true;
    await video.setMediaKeys(keys);
    video.addEventListener('encrypted', async (e) => {
        const session = keys.createSession();
        session.addEventListener('message', async (m) => {
            const answer = await fetch('https://cwip-shaka-proxy.appspot.com/no_auth', { method: 'POST', body: m.message });
            await session.update(await answer.arrayBuffer());
        });
        await session.generateRequest(e.initDataType, e.initData);
    });
    video.addEventListener('timeupdate', () => { if (video.currentTime > 1) window.drm = 'tocou ' + video.videoHeight; });
    const source = new MediaSource();
    video.src = URL.createObjectURL(source);
    await new Promise((done) => source.addEventListener('sourceopen', done, { once: true }));
    const buffer = source.addSourceBuffer(types.v);
    const file = 'https://storage.googleapis.com/shaka-demo-assets/angel-one-widevine/v-0144p-0100k-libx264.mp4';
    const answer = await fetch(file);
    if (!answer.ok) throw new Error('vídeo de teste: ' + answer.status);
    buffer.appendBuffer(await answer.arrayBuffer());
    await video.play();
})().catch((e) => { window.drm = 'erro ' + e; });
"""


def _drm_steps(window, play: bool) -> Generator:
    """With DOG_TEST_DRM=load|play and Widevine on the computer."""
    assert window.has_widevine, "o Dog não achou o Widevine"
    yield _Js(window.view, "window.drm = ''; void " + _DRM.strip() % str(play).lower())
    wanted, value = "tocou" if play else "carregou", ""
    for _ in range(300):
        yield 0.1
        js = _Js(window.view, "window.drm")
        yield js
        value = str(js.value)
        if value.startswith((wanted, "erro")):
            break
    assert value.startswith(wanted), f"DRM: {value!r}"


def _password_steps(window, base: str) -> Generator:
    """Needs a Secret Service, unlocked: set DOG_TEST_KEYRING to run it."""
    bar, view = window.ask_bar, window.view

    def log_in(password: str) -> Generator:
        window.view.open(base + "/entrar")
        yield _loaded(window, "Entrar na padaria")
        yield lambda: window.passwords.page(view).form == "password"
        yield _Js(view, f"u.value = 'ana@padaria.com'; p.value = {password!r}")
        yield from _click(view, "ok")

    yield from log_in("senha-errada")
    yield 1.5
    assert not bar.isVisible(), "ofereceu guardar uma senha que não entrou"
    yield from log_in("pão & 'queijo' \\ 1")
    yield lambda: bar.isVisible()
    assert bar._label.text().startswith("Guardar a senha de ana@padaria.com em http://127.0.0.1"), bar._label.text()
    bar._yes.click()
    yield lambda: window.store.get_bool("passwords.used", False)

    view.open(base + "/entrar")
    yield lambda: bar.isVisible()
    assert bar._label.text().startswith("Entrar em") and window.key_button.isVisible()
    js = _Js(view, "p.value + typeof window.__dogFill")
    yield js
    assert js.value == "undefined", "preencheu sem perguntar, ou a página enxerga o script"
    bar._yes.click()
    yield 1
    js = _Js(view, "u.value + ' ' + p.value")
    yield js
    assert js.value == "ana@padaria.com pão & 'queijo' \\ 1", js.value
    yield from _click(view, "ok")
    yield _loaded(window, "Minha conta")
    yield 1.5
    assert not bar.isVisible(), "ofereceu guardar uma senha já guardada"

    yield from log_in("nova")
    yield lambda: bar.isVisible()
    assert bar._label.text().startswith("Trocar"), bar._label.text()
    bar._never.click()
    assert window.passwords.never
    window.passwords.never = []
    found = []
    window.passwords.vault.ask(lambda k: (k.find(), k.delete_all(), k.find()), found.append)
    yield lambda: found
    before, deleted, after = found[0]
    assert [x.username for x in before] == ["ana@padaria.com"] and deleted == 1 and after == []

    view.open(base + "/passo1")
    yield _loaded(window, "Qual é a sua conta?")
    yield lambda: window.passwords.page(view).form == "username"
    yield _Js(view, "u.value = 'bia'")
    yield from _click(view, "ok")
    yield _loaded(window, "Qual é a sua senha?")
    yield lambda: window.passwords.page(view).form == "password"
    yield _Js(view, "p.value = 'segredo'")
    yield from _click(view, "ok")
    yield lambda: bar.isVisible()
    assert bar._label.text().startswith("Guardar a senha de bia em"), bar._label.text()
    bar._no.click()


_SECRET = "segredo-anonimo"  # in the address, title, cookie and storage of a page that must leave no trace


def _private_steps(window) -> Generator:
    """Opens a private window for real, with this one open, and looks for anything it left on disk."""
    folder = window.profiles.data_root
    window.store.set("search.template", "https://busca.example/?q={0}")
    result = folder / "anonima.txt"
    process = QProcess(window)
    process.setProcessChannelMode(QProcess.ProcessChannelMode.ForwardedChannels)
    program, args = relaunch(window.profiles, window.profile, private=True)
    process.start(program, [*args, "--smoke-test", str(result)])
    yield lambda: process.state() == QProcess.ProcessState.NotRunning
    text = result.read_text("utf-8")
    assert text.startswith("ok\n"), text
    traces = [
        str(f)
        for root in {folder, window.profiles.cache_root}
        for f in root.rglob("*")
        if f.is_file() and (_SECRET in f.name or _SECRET.encode() in f.read_bytes())
    ]
    assert not traces, f"a janela anônima deixou rastros: {traces}"


def _private_smoke(window, notes: list[str]) -> Generator:
    assert window.web.profile.isOffTheRecord() and window.windowTitle().endswith("Dog Browser · Anônima")
    assert window.store.get("search.template") == "https://busca.example/?q={0}", (
        "não trouxe as configurações do perfil"
    )
    assert not window.store.get("sync.folder") and not window.store.history() and not window.trails.open_pages()
    window.open_url(f"{_serve()}/{_SECRET}")
    yield _loaded(window, _SECRET)
    js = _Js(window.view, "document.cookie + ' ' + localStorage.nota")
    yield js
    assert js.value == f"nota={_SECRET} {_SECRET}", js.value
    yield 1
    assert len(window.store.history()) == 1
    notes.append("janela anônima: configurações do perfil, dados só na memória")


def _popups() -> list[Popup]:
    return [w for w in QApplication.topLevelWidgets() if isinstance(w, Popup)]


def _smoke(window, notes: list[str]) -> Generator:
    base = _serve()
    _use_test_engine(window)
    window.downloads.folder = str(window.web.icon_dir.parent / "downloads-teste")
    window.open_url(base + "/")
    yield _loaded(window, "Pão de fermentação natural")
    first = window.view
    yield lambda: first.blocked >= 1 and first.looks_readable
    yield 0.6  # the generic hide rules come after a round trip
    js = _Js(
        first,
        """JSON.stringify([window.seenAtStart, window.loaded, window.dogStandIn, typeof window.__dogInstalled,
        typeof qt, getComputedStyle(document.querySelector('.banner-ad')).display,
        getComputedStyle(document.querySelector('.sponsored-box')).display])""",
    )
    yield js
    assert js.value == '["1","/ok.js",1,"undefined","undefined","none","none"]', js.value
    assert "/ads/track.js" not in _Handler.hits and "/swap/lib.js" not in _Handler.hits
    notes.append("bloqueador: requisição, troca, scriptlet antes da página e elementos escondidos")

    if drm := os.environ.get("DOG_TEST_DRM"):
        yield from _drm_steps(window, drm == "play")
        notes.append("DRM: " + ("vídeo protegido tocando" if drm == "play" else "Widevine carregado"))
        return

    if "DOG_TEST_KEYRING" in os.environ:
        yield from _password_steps(window, base)
        notes.append(
            "senhas: guardar, não guardar a errada, preencher só com o ok, trocar, apagar e login em duas páginas"
        )
        return

    root = window.current_id
    yield _Js(first, "document.getElementById('next').click()")
    yield _loaded(window, "Como alimentar o levain")
    child = window.current_id
    assert window.trails.get(child).parent_id == root, "o link não virou página filha"
    window.select(root)
    first.setFocus()
    yield 0.3
    yield from _click(first, "blank")
    yield _loaded(window, "Hidratação da massa")
    assert window.current.parent_id == root, "target=_blank não virou página filha"
    window.close_node(window.current_id)
    yield 0.2
    window.reopen()
    yield _loaded(window, "Hidratação da massa")
    window.open_url(base + "/levain")
    assert window.current_id == child, "um endereço já aberto deveria só ganhar foco"
    notes.append("farejadas: filha, target=_blank, fechar, reabrir e focar a que já existe")

    pasted = f"- [Massa]({base}/massa)\n  - Notas\n"
    if QApplication.platformName() == "xcb":  # Wayland gives the clipboard only to a window the user has touched
        QApplication.clipboard().setText(pasted)
        pasted = QApplication.clipboard().text()
    window.import_markdown(pasted)
    imported = window.current
    assert [n.title for n in window.trails.descendants(imported.id)] == ["Massa", "Notas"], "importar Markdown"
    window.select(root)
    window.trails.delete(imported.id)
    menu = QMenu(window)
    window._site_actions(menu, "127.0.0.1")
    always_page = next(a.menu() for a in menu.actions() if a.menu()).actions()[1]
    always_page.trigger()
    assert window.sites.rule_for(base).popup_policy == PopupPolicy.ALWAYS_PAGE, "janelas novas por site"
    window.sites.set(SiteRule("127.0.0.1"))
    notes.append("importar Markdown e janelas novas por site")

    yield from _profile_steps(window)
    notes.append("perfil novo na sua janela, com dados próprios, e apagado depois de fechar")

    yield from _private_steps(window)
    notes.append("janela anônima no seu processo, sem deixar rastros no disco")

    window.open_url(base + "/insistente")
    yield _loaded(window, "Página insistente")
    yield 0.5
    assert not _popups() and len(window.trails.open_pages()) == 4, "uma janela sem clique deveria ser bloqueada"
    window.close_node(window.current_id)
    window.select(root)
    yield from _click(first, "login")
    yield lambda: _popups() and _popups()[0].title() == "Caixa de entrada"
    js = _Js(_popups()[0], "String(!!window.opener)")
    yield js
    assert js.value == "true", "o popup perdeu window.opener"
    _Js(_popups()[0], "window.close()")
    yield lambda: not _popups()
    assert len(window.trails.open_pages()) == 3, "o popup entrou na árvore"
    notes.append("popup de login fora da árvore, com window.opener, e janelas sem clique bloqueadas")

    window.toggle_reader()
    yield lambda: window.view.reader_open
    window.toggle_reader()
    yield lambda: not window.view.reader_open
    for mode, dark in (("dark", True), ("light", False)):
        window.set_appearance(mode=mode)
        yield 0.5
        js = _Js(window.view, "matchMedia('(prefers-color-scheme: dark)').matches")
        yield js
        assert js.value is dark, f"a página não seguiu o tema {mode}"
    notes.append("modo de leitura e tema claro/escuro nas páginas")

    window.select(root)
    yield from _click(first, "tela")
    yield lambda: window.isFullScreen() and not window.sidebar.isVisible()
    QTest.keyClick(first.focusProxy(), Qt.Key.Key_Escape)
    if not window.sidebar.isVisible():  # an unfocused test window gets no shortcuts
        window._escape.activated.emit()
    yield lambda: not window.isFullScreen() and window.sidebar.isVisible()
    notes.append("tela cheia pela página e volta com Esc")

    # On Wayland it takes a portal: scripts/portal-smoke-test.sh has one.
    portal, x11 = "DOG_TEST_PORTAL" in os.environ, QApplication.platformName() == "xcb"
    for share in (False, True):
        yield _Js(first, "window.mostrou = ''")
        yield from _click(first, "mostrar")
        yield lambda: window._share_dialog
        dialog = window._share_dialog
        if share and portal:
            dialog.a_screen.click()
        elif share and x11:
            dialog.screens.setCurrentIndex(dialog.screens.model().index(0, 0))
            dialog._ok.click()
        else:
            dialog.reject()
        for _ in range(100):
            yield 0.1
            js = _Js(first, "window.mostrou")
            yield js
            if js.value:
                break
        assert js.value in ("monitor", "AbortError", "NotAllowedError"), js.value
        assert (js.value == "monitor") == (share and (portal or x11)), js.value
    notes.append("compartilhar a tela: recusar" + (" e mostrar" if portal or x11 else ""))

    _Js(window.view, f"location.href='{base}/arquivo.bin'")
    yield lambda: window.downloads.items and window.downloads.items[0].state == 2
    assert Path(window.downloads.items[0].path).read_bytes() == b"dogue"
    window.toggle_panel(window.history_panel)
    assert len(window.store.history()) == 4, window.store.history()
    notes.append("download e histórico")

    for i in range(8):
        window.open_url(f"{base}/docs?n={i}")
        yield _loaded(window, "Documentação do projeto")
    assert len(window.pool.views) == 6, len(window.pool.views)
    notes.append("no máximo 6 páginas vivas")


def _tour(window, folder: Path) -> Generator:
    base = _serve()
    _use_test_engine(window)
    folder.mkdir(parents=True, exist_ok=True)
    window.resize(1280, 800)
    t = window.trails
    head = t.ensure_trailhead()
    t.rename(head.id, "Receitas de pão")
    bread = t.add_child(head.id, base + "/", "Pão de fermentação natural")
    t.add_child(bread.id, base + "/levain", "Como alimentar o levain")
    t.add_child(bread.id, base + "/massa", "Hidratação da massa")
    t.add_child(head.id, base + "/farinhas", "Farinhas: qual escolher")
    work = t.create_trailhead("Dog Browser")
    t.add_child(work.id, base + "/docs", "Documentação do projeto")
    mail = t.create_folder("Para ler depois")
    t.add_child(mail.id, base + "/caixa", "Caixa de entrada")
    window.tree_model.expanded -= {mail.id}
    assert t.get(mail.id).kind == Kind.FOLDER
    window.select(bread.id)
    yield lambda: window.view.looks_readable

    def shot(name: str) -> None:
        window.grab().save(str(folder / f"{name}.png"))

    for name, mode, accent in (
        ("1-claro-caramelo", "light", "caramelo"),
        ("2-escuro-caramelo", "dark", "caramelo"),
        ("3-escuro-floresta", "dark", "floresta"),
        ("4-claro-oceano", "light", "oceano"),
    ):
        window.set_appearance(mode=mode, accent=accent)
        yield 1.0
        shot(name)
    window.set_appearance(mode="dark", accent="caramelo")
    window.toggle_reader()
    yield lambda: window.view.reader_open
    window.open_url(base + "/levain")
    yield _loaded(window, "Como alimentar o levain")
    window.show_panel(window.history_panel)
    yield 0.8
    shot("5-escuro-historico")
    window.select(bread.id)
    window.panels.hide()
    yield 0.8
    shot("6-escuro-leitura")


def start(window, smoke_file: str | None, screenshot_dir: str | None) -> None:
    notes: list[str] = []

    def finished(error: str) -> None:
        text = "\n".join([*(f"- {n}" for n in notes), error]).strip()
        if smoke_file:
            Path(smoke_file).write_text(("falhou\n" if error else "ok\n") + text + "\n", encoding="utf-8")
        elif error:
            print(error)

    smoke = _private_smoke if window.private else _smoke
    steps = smoke(window, notes) if smoke_file else _tour(window, Path(screenshot_dir))
    _Runner(steps, finished, window)
