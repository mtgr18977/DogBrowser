"""Web pages: the QtWebEngine (Chromium) profile, the ad-block hook and one live view per open page.

At most MAX_LIVE pages are alive. The others keep address, title, icon and scroll in the tree
and load again when opened.
"""

from __future__ import annotations

import base64
import hashlib
import json
import logging
import time
from collections import OrderedDict, deque
from pathlib import Path
from urllib.parse import unquote_to_bytes, urlsplit

from PySide6.QtCore import QBuffer, QFile, QIODevice, QLocale, QObject, QProcess, Qt, QTimer, QUrl, Signal, Slot
from PySide6.QtGui import QIcon
from PySide6.QtWebChannel import QWebChannel
from PySide6.QtWebEngineCore import (
    QWebEngineNewWindowRequest,
    QWebEnginePage,
    QWebEngineProfile,
    QWebEngineScript,
    QWebEngineSettings,
    QWebEngineUrlRequestInfo,
    QWebEngineUrlRequestInterceptor,
    QWebEngineUrlScheme,
    QWebEngineUrlSchemeHandler,
)  # fmt: skip
from PySide6.QtWebEngineWidgets import QWebEngineView
from PySide6.QtWidgets import QCheckBox, QInputDialog, QLineEdit, QMessageBox

from . import adblock
from .core.appearance import reader_config, reader_prefs
from .core.urls import host_of, is_external_app, is_web, is_web_or_blank
from .resources import data_text

log = logging.getLogger(__name__)

MAX_LIVE = 6
MAX_PREPARED_HOSTS = 60
REDIRECT_SCHEME = b"dogredirect"
# Our scripts run in their own JavaScript world: they share the page's DOM, but the page can
# neither see them nor send messages in their name.
OUR_WORLD = QWebEngineScript.ScriptWorldId.ApplicationWorld
MAIN_WORLD = QWebEngineScript.ScriptWorldId.MainWorld
AT_CREATION = QWebEngineScript.InjectionPoint.DocumentCreation

_R = QWebEngineUrlRequestInfo.ResourceType
_REQUEST_TYPES = {
    _R.ResourceTypeSubFrame: "subdocument",
    _R.ResourceTypeStylesheet: "stylesheet",
    _R.ResourceTypeScript: "script",
    _R.ResourceTypeImage: "image",
    _R.ResourceTypeFontResource: "font",
    _R.ResourceTypeObject: "object",
    _R.ResourceTypeMedia: "media",
    _R.ResourceTypeWorker: "script",
    _R.ResourceTypeSharedWorker: "script",
    _R.ResourceTypeServiceWorker: "script",
    _R.ResourceTypeFavicon: "image",
    _R.ResourceTypeXhr: "xmlhttprequest",
    _R.ResourceTypePing: "ping",
    _R.ResourceTypeWebSocket: "websocket",
}
_NEVER_CHECKED = {_R.ResourceTypeMainFrame, _R.ResourceTypeNavigationPreloadMainFrame}

# page-script.js and reader.js talk to window.chrome.webview, WebView2's API. This gives them the
# same thing over QWebChannel. Messages wait until the channel is up.
_TRANSPORT = """
(() => {
    let host = null;
    const waiting = [];
    const postMessage = (m) => { const s = JSON.stringify(m); if (host) host.receive(s); else waiting.push(s); };
    window.chrome = Object.assign(window.chrome || {}, { webview: { postMessage } });
    new QWebChannel(qt.webChannelTransport, (channel) => {
        host = channel.objects.dog;
        waiting.splice(0).forEach((s) => host.receive(s));
    });
})();
"""

_HIDE = (
    "(()=>{try{const s=new CSSStyleSheet();s.replaceSync(%s);"
    "document.adoptedStyleSheets=[...document.adoptedStyleSheets,s];}catch(e){}})();"
)


def register_scheme() -> None:
    """Before QApplication exists: the scheme that answers "redirect" rules with a harmless stand-in."""
    scheme = QWebEngineUrlScheme(REDIRECT_SCHEME)
    scheme.setSyntax(QWebEngineUrlScheme.Syntax.Path)
    flags = QWebEngineUrlScheme.Flag
    scheme.setFlags(flags.SecureScheme | flags.CorsEnabled | flags.ContentSecurityPolicyIgnored)
    QWebEngineUrlScheme.registerScheme(scheme)


def _script(name: str, source: str, world=OUR_WORLD, frames: bool = False) -> QWebEngineScript:
    s = QWebEngineScript()
    s.setName(name)
    s.setSourceCode(source)
    s.setWorldId(world)
    s.setInjectionPoint(AT_CREATION)
    s.setRunsOnSubFrames(frames)
    return s


def _remove_scripts(collection, name: str) -> None:
    for s in collection.find(name):
        collection.remove(s)


def hide_rules(selectors: list[str]) -> str:
    # One rule per selector: an invalid selector then drops only its own rule.
    css = "\n".join(s + "{display:none!important}" for s in selectors)
    return _HIDE % json.dumps(css) if css else ""


class RedirectBodies(QWebEngineUrlSchemeHandler):
    """Serves the stand-ins (an empty script, a 1x1 image) that redirect rules ask for."""

    def __init__(self, parent=None):
        super().__init__(parent)
        self._bodies: dict[str, tuple[bytes, bytes]] = {}

    def url_for(self, data_url: str) -> QUrl | None:
        meta, comma, payload = data_url.removeprefix("data:").partition(",")
        if not comma:
            return None
        key = hashlib.sha256(data_url.encode()).hexdigest()
        if key not in self._bodies:
            is_base64 = meta.endswith(";base64")
            try:
                body = base64.b64decode(payload) if is_base64 else unquote_to_bytes(payload)
            except ValueError:
                return None
            self._bodies[key] = (meta.removesuffix(";base64").encode() or b"text/plain", body)
        return QUrl(f"{REDIRECT_SCHEME.decode()}:{key}")

    def requestStarted(self, job) -> None:
        mime, body = self._bodies.get(job.requestUrl().path(), (b"", b""))
        if not mime:
            job.fail(job.Error.UrlNotFound)
            return
        buffer = QBuffer(job)
        buffer.setData(body)
        buffer.open(QIODevice.OpenModeFlag.ReadOnly)
        job.reply(mime, buffer)


class RequestFilter(QWebEngineUrlRequestInterceptor):
    """Asks the ad blocker about every request of one page. Never about the page itself."""

    def __init__(self, web: Web, view: PageView):
        super().__init__(view)
        self._web, self._view = web, view

    def interceptRequest(self, info) -> None:
        engine = self._web.engine
        if engine is None or info.resourceType() in _NEVER_CHECKED:
            return
        url = info.requestUrl().toString(QUrl.ComponentFormattingOption.FullyEncoded)
        page = info.firstPartyUrl().toString(QUrl.ComponentFormattingOption.FullyEncoded)
        if not url.startswith(("http", "ws")) or self._web.sites.rule_for(page).adblock_paused:
            return
        code, body = engine.check(url, page, _REQUEST_TYPES.get(info.resourceType(), "other"))
        if code not in (adblock.BLOCK, adblock.REDIRECT):
            return
        stand_in = self._web.redirects.url_for(body) if code == adblock.REDIRECT else None
        if stand_in is not None:
            info.redirect(stand_in)
        else:
            info.block(True)
        self._view.count_blocked()


class Web(QObject):
    """The browser profile: cookies, cache and logins, scripts, and the ad-block engine.

    A private one keeps all of a site's data in memory. It only shares the ad-block lists.
    """

    engine_ready = Signal()

    def __init__(self, data_dir: Path, cache_dir: Path, store, sites, theme, parent=None, private: bool = False):
        super().__init__(parent)
        self.store, self.sites, self.theme, self.private = store, sites, theme, private
        self.icon_dir = cache_dir / "icons"
        if not private:
            self.icon_dir.mkdir(parents=True, exist_ok=True)
        self._icons: dict[str, QIcon | None] = {}

        if private:  # without a name, Chromium keeps it off the record
            self.profile = p = QWebEngineProfile(self)
        else:
            self.profile = p = QWebEngineProfile("dogbrowser", self)
            p.setPersistentStoragePath(str(data_dir / "web"))
            p.setCachePath(str(cache_dir / "web"))
            p.setPersistentCookiesPolicy(QWebEngineProfile.PersistentCookiesPolicy.ForcePersistentCookies)
        # The engine is Chromium; without the extra token, sites treat it as such.
        p.setHttpUserAgent(" ".join(w for w in p.httpUserAgent().split() if not w.startswith("QtWebEngine/")))
        languages = list(
            dict.fromkeys(x for lang in QLocale.system().uiLanguages() for x in (lang, lang.split("-")[0]))
        )
        languages = [x for x in languages if x != "C"] or ["pt-BR", "pt"]
        p.setHttpAcceptLanguage(",".join([*languages, *(["en"] if "en" not in languages else [])]))
        self.redirects = RedirectBodies(self)
        p.installUrlSchemeHandler(REDIRECT_SCHEME, self.redirects)
        p.setNotificationPresenter(self._notify)

        a = QWebEngineSettings.WebAttribute
        for attribute in (
            a.FullScreenSupportEnabled,
            a.JavascriptCanAccessClipboard,
            a.PdfViewerEnabled,
            a.PluginsEnabled,
        ):
            p.settings().setAttribute(attribute, True)

        library = QFile(":/qtwebchannel/qwebchannel.js")
        if not library.open(QIODevice.OpenModeFlag.ReadOnly):
            raise RuntimeError("qwebchannel.js is missing from Qt")
        self._channel_library = library.readAll().data().decode()
        self._prepared: OrderedDict[str, dict] = OrderedDict()  # host -> its cosmetic resources
        self.blocker = adblock.Adblocker(
            cache_dir / "adblock", store.get_bool("adblock.enabled"), self.engine_ready.emit
        )
        self.engine_ready.connect(self.forget_prepared, Qt.ConnectionType.QueuedConnection)
        self.update_scripts()

    @property
    def engine(self) -> adblock.Engine | None:
        return self.blocker.engine if self.blocker.enabled else None

    def set_adblock(self, enabled: bool) -> None:
        self.blocker.enabled = enabled
        self.blocker.start()
        self.forget_prepared()
        self.update_scripts()

    def update_scripts(self) -> None:
        """The script every page gets. After a rule changes it applies from the next load."""
        on = self.blocker.enabled
        config = json.dumps({"linksInPlace": self.sites.links_in_place_domains, "adblock": on, "generic": on})
        source = self._channel_library + _TRANSPORT + data_text("page-script.js").replace("__DOG_CONFIG__", config)
        source += "\n" + data_text("logins.js")
        _remove_scripts(self.profile.scripts(), "dog")
        self.profile.scripts().insert(_script("dog", source))

    def prepare(self, url: str) -> None:
        """Before a page loads: its hide rules and scriptlets, so they run ahead of the page's own code.

        They go on the profile, not on the page: a navigation to another site moves to a new
        process, which only gets the profile's scripts in time.
        """
        host = urlsplit(url).hostname if is_web(url) else None
        if not host or self.engine is None or host in self._prepared or self.sites.rule_for(url).adblock_paused:
            return
        resources = self.engine.cosmetic(url)
        self._prepared[host] = resources
        guard = "if(location.hostname===" + json.dumps(host) + "){%s\n}"
        scripts = self.profile.scripts()
        if hide := hide_rules(resources.get("hide_selectors", [])):
            scripts.insert(_script("ads:" + host, guard % hide))
        if code := resources.get("injected_script"):
            scripts.insert(_script("ads:" + host, guard % ("try{" + code + "\n}catch(e){}"), MAIN_WORLD, frames=True))
        while len(self._prepared) > MAX_PREPARED_HOSTS:
            old, _ = self._prepared.popitem(last=False)
            _remove_scripts(scripts, "ads:" + old)

    def forget_prepared(self) -> None:
        """The lists or the rules of a site changed."""
        for host in self._prepared:
            _remove_scripts(self.profile.scripts(), "ads:" + host)
        self._prepared.clear()

    def generic_hide_rules(self, url: str, classes: list, ids: list) -> str:
        resources = self._prepared.get(urlsplit(url).hostname or "")
        if self.engine is None or not resources or resources.get("generichide"):
            return ""
        # Page input: cap how much one message can make the ad blocker work.
        classes, ids = (
            [x for x in names[:5000] if isinstance(x, str) and 0 < len(x) <= 256] for names in (classes, ids)
        )
        return hide_rules(self.engine.generic_selectors(classes, ids, resources.get("exceptions", [])))

    # ---- icons ----

    def _icon_path(self, favicon_url: str) -> Path:
        return self.icon_dir / (hashlib.sha256(favicon_url.encode()).hexdigest()[:32] + ".png")

    def save_icon(self, favicon_url: str, icon: QIcon) -> None:
        if favicon_url and not icon.isNull():
            self._icons[favicon_url] = icon
            if self.private:
                return
            icon.pixmap(32, 32).save(str(self._icon_path(favicon_url)))

    def icon(self, favicon_url: str | None) -> QIcon | None:
        """The icon as last seen on this computer. Never downloads: a synced tree must not contact every site."""
        if not favicon_url:
            return None
        if favicon_url not in self._icons:
            if self.private:
                return None
            path = self._icon_path(favicon_url)
            self._icons[favicon_url] = QIcon(str(path)) if path.exists() else None
        return self._icons[favicon_url]

    @staticmethod
    def _notify(notification) -> None:
        site = host_of(notification.origin().toString()) or "Dog Browser"
        QProcess.startDetached("notify-send", ["--app-name=Dog Browser", "--icon=dogbrowser", "--",
                                               f"{notification.title()} · {site}", notification.message()])  # fmt: skip
        notification.show()


class Page(QWebEnginePage):
    """Navigation policy and JavaScript dialogs, for tree pages and popups alike."""

    external_requested = Signal(str)

    def __init__(self, web: Web, parent):
        super().__init__(web.profile, parent)
        self.web = web
        self._dialogs = 0
        self._dialogs_blocked = False

    def acceptNavigationRequest(self, url, kind, is_main_frame: bool) -> bool:
        address = url.toString(QUrl.ComponentFormattingOption.FullyEncoded)
        if is_external_app(address) and not address.startswith(REDIRECT_SCHEME.decode() + ":"):
            if is_main_frame:  # an ad in a frame opens nothing
                self.external_requested.emit(address)
            return False
        if is_main_frame:
            self._dialogs, self._dialogs_blocked = 0, False
        self.web.prepare(address)
        return True

    def refresh_color_scheme(self) -> None:
        """An open page only looks at light/dark again when one of its settings changes, so change one and back."""
        attribute, settings = QWebEngineSettings.WebAttribute.LinksIncludedInFocusChain, self.settings()
        value = settings.testAttribute(attribute)
        settings.setAttribute(attribute, not value)
        settings.setAttribute(attribute, value)

    def _dialog(self, buttons) -> QMessageBox | None:
        """alert() and friends stop the whole window, so only the page on screen may use them,
        and from the second one on there is a box to silence the page."""
        view = QWebEngineView.forPage(self)
        if self._dialogs_blocked or view is None or not view.isVisible():
            return None
        self._dialogs += 1
        box = QMessageBox(view.window())
        box.setWindowTitle(host_of(self.url().toString()) or "Dog Browser")
        box.setTextFormat(Qt.TextFormat.PlainText)
        box.setStandardButtons(buttons)
        if self._dialogs > 1:
            box.setCheckBox(QCheckBox("Não deixar esta página abrir mais avisos"))
        return box

    def _run(self, box: QMessageBox | None, message: str) -> bool:
        if box is None:
            return False
        box.setText(message[:2000])
        ok = box.exec() == QMessageBox.StandardButton.Ok
        self._dialogs_blocked = bool(box.checkBox() and box.checkBox().isChecked())
        return ok

    def javaScriptAlert(self, origin, message: str) -> None:
        self._run(self._dialog(QMessageBox.StandardButton.Ok), message)

    def javaScriptConfirm(self, origin, message: str) -> bool:
        return self._run(self._dialog(QMessageBox.StandardButton.Ok | QMessageBox.StandardButton.Cancel), message)

    def javaScriptPrompt(self, origin, message: str, default: str):
        view = QWebEngineView.forPage(self)
        if self._dialogs_blocked or view is None or not view.isVisible():
            return False, ""
        self._dialogs += 1
        title = host_of(self.url().toString()) or "Dog Browser"
        text, ok = QInputDialog.getText(view.window(), title, message[:2000], QLineEdit.EchoMode.Normal, default)
        return ok, text

    def javaScriptConsoleMessage(self, level, message: str, line: int, source: str) -> None:
        log.debug("console %s:%s %s", source, line, message)


class Bridge(QObject):
    """What our scripts in the page can call."""

    message = Signal(dict)

    @Slot(str)
    def receive(self, text: str) -> None:
        try:
            m = json.loads(text)
        except ValueError:
            return
        if isinstance(m, dict):
            self.message.emit(m)


class PageView(QWebEngineView):
    """A live page of the tree."""

    link_requested = Signal(object, str, dict)  # view, url, {ctrl, shift, alt}
    window_requested = Signal(object, object)  # view, QWebEngineNewWindowRequest
    external_requested = Signal(object, str)
    state_changed = Signal(object)
    close_requested = Signal(object)
    reader_prefs_changed = Signal(dict)
    login_message = Signal(object, dict)

    def __init__(self, node_id: int, web: Web, trails, parent=None):
        super().__init__(parent)
        self.node_id, self.web, self.trails = node_id, web, trails
        self.blocked = 0
        self.dropped = False  # on its way out: scripts still running answer while the engine page is destroyed
        self.reader_open = False
        self.looks_readable = False
        self.loading = False
        self.share_accepted = float("-inf")  # when the user last chose a screen to share with this page
        self._scroll_to = 0.0
        self._links: deque[float] = deque(maxlen=8)
        self._crashes: deque[float] = deque(maxlen=3)
        self._blocked_timer = QTimer(self, singleShot=True, interval=300)
        self._blocked_timer.timeout.connect(lambda: self.state_changed.emit(self))

        self.web_page = page = Page(web, self)
        self.setPage(page)
        self._filter = RequestFilter(web, self)
        page.setUrlRequestInterceptor(self._filter)
        self._bridge = Bridge(self)
        self._bridge.message.connect(self._on_message)
        channel = QWebChannel(self)
        channel.registerObject("dog", self._bridge)
        page.setWebChannel(channel, OUR_WORLD)

        page.loadStarted.connect(self._on_load_started)
        page.loadFinished.connect(self._on_load_finished)
        page.urlChanged.connect(self._on_url_changed)
        page.titleChanged.connect(self._on_title_changed)
        page.iconChanged.connect(self._on_icon_changed)
        page.newWindowRequested.connect(lambda r: self.window_requested.emit(self, r))
        page.external_requested.connect(lambda url: self.external_requested.emit(self, url))
        page.windowCloseRequested.connect(lambda: self.close_requested.emit(self))
        page.renderProcessTerminated.connect(self._on_crash)

    def open(self, url: str, scroll_y: float = 0.0) -> None:
        self._scroll_to = scroll_y
        self.load(QUrl(url or "about:blank"))

    @property
    def address(self) -> str:
        return self.web_page.url().toString(QUrl.ComponentFormattingOption.FullyEncoded)

    def count_blocked(self) -> None:
        self.blocked += 1
        if not self._blocked_timer.isActive():
            self._blocked_timer.start()

    def save_scroll(self) -> None:
        if not self.loading:
            self.trails.set_scroll(self.node_id, self.web_page.scrollPosition().y() / self.zoomFactor())

    # ---- page events ----

    def _on_load_started(self) -> None:
        self.blocked, self.reader_open, self.looks_readable, self.loading = 0, False, False, True
        self.state_changed.emit(self)

    def _on_load_finished(self, ok: bool) -> None:
        self.loading = False
        if ok and is_web(self.address):
            self.web.store.add_visit(self.address, self.title())
            self.web_page.runJavaScript(
                "(() => { try { const module = undefined;\n" + data_text("Readability-readerable.js")
                + "\nreturn isProbablyReaderable(document); } catch (e) { return false; } })()",
                OUR_WORLD.value, self._set_readable)  # fmt: skip
            if self._scroll_to:
                self.web_page.runJavaScript(f"window.scrollTo(0, {float(self._scroll_to)})", OUR_WORLD.value)
        self._scroll_to = 0.0
        self.state_changed.emit(self)

    def _set_readable(self, result) -> None:
        if self.dropped:
            return
        self.looks_readable = result is True
        self.state_changed.emit(self)

    def _on_url_changed(self, url: QUrl) -> None:
        address = url.toString(QUrl.ComponentFormattingOption.FullyEncoded)
        if address.startswith(("http", "file:")):
            self.trails.update_page(self.node_id, url=address)
            if not self.loading:  # YouTube and Gmail change page without loading a document: still a visit
                self.web.store.add_visit(address)
        self.state_changed.emit(self)

    def _on_title_changed(self, title: str) -> None:
        if title and self.address.startswith(("http", "file:")):
            self.trails.update_page(self.node_id, title=title)
            self.web.store.set_visit_title(self.address, title)

    def _on_icon_changed(self, icon: QIcon) -> None:
        url = self.web_page.iconUrl().toString(QUrl.ComponentFormattingOption.FullyEncoded)
        if is_web(url) and not icon.isNull():
            self.web.save_icon(url, icon)
            self.trails.update_page(self.node_id, favicon=url)
            self.state_changed.emit(self)

    def _on_crash(self, status, code: int) -> None:
        if status == QWebEnginePage.RenderProcessTerminationStatus.NormalTerminationStatus:
            return
        log.warning("renderer ended: %s (%s)", status, code)
        now = time.monotonic()
        if len(self._crashes) == 3 and now - self._crashes[0] < 60:
            return  # it crashes on every load: leave it, the user can reload
        self._crashes.append(now)
        QTimer.singleShot(0, self.reload)

    def _on_message(self, m: dict) -> None:
        match m.get("type"):
            case "link":
                # A page can click its own links from code: web addresses only, and not a flood of them.
                url, now = m.get("url"), time.monotonic()
                if not is_web(url) or (len(self._links) == 8 and now - self._links[0] < 3):
                    return
                self._links.append(now)
                self.link_requested.emit(self, url, {k: m.get(k) is True for k in ("ctrl", "shift", "alt")})
            case "classes":
                self._hide_generic(m.get("classes"), m.get("ids"))
            case "reader":
                self.reader_open = m.get("open") is True
                self.state_changed.emit(self)
            case "reader-prefs" if self.reader_open:
                self.reader_prefs_changed.emit(reader_prefs(m))
            case "login-form" | "login-sent":
                self.login_message.emit(self, m)
            # "command" is left out on purpose: the window's own shortcuts get those keys before the page does.

    def _hide_generic(self, classes, ids) -> None:
        if not isinstance(classes, list) or not isinstance(ids, list):
            return
        if self.web.sites.rule_for(self.address).adblock_paused:
            return
        if code := self.web.generic_hide_rules(self.address, classes, ids):
            self.web_page.runJavaScript(code, OUR_WORLD.value)

    def run_login_script(self, origin: str, username: str, password: str) -> None:
        arguments = ", ".join(json.dumps(x) for x in (origin, username, password))
        self.web_page.runJavaScript(f"window.__dogFill && window.__dogFill({arguments})", OUR_WORLD.value)
        self.setFocus()

    # ---- reading mode ----

    def _reader_config(self) -> str:
        store, theme = self.web.store, self.web.theme
        prefs = reader_prefs({k: store.get("reader." + k) for k in ("theme", "font", "size", "width")})
        return json.dumps(reader_config(prefs, theme.dark, theme.accent))

    def toggle_reader(self) -> None:
        if not is_web(self.address):
            return
        # Readability and reader.js are wrapped in functions, so they add a single global: __dogReader.
        source = (
            "(() => { if (!window.__dogReader) {\n"
            "const Readability = (function () { const module = undefined;\n" + data_text("Readability.js")
            + "\nreturn Readability; })();\nwindow.__dogReader = (function (Readability) {\n" + data_text("reader.js")
            + "\n})(Readability);\n}\nreturn window.__dogReader.toggle(" + self._reader_config() + "); })()"
        )  # fmt: skip
        self.web_page.runJavaScript(source, OUR_WORLD.value, self._reader_toggled)

    def _reader_toggled(self, result) -> None:
        if self.dropped:
            return
        self.reader_open = result == "opened"
        self.state_changed.emit(self)

    def refresh_reader(self) -> None:
        if self.reader_open:
            self.web_page.runJavaScript(
                f"window.__dogReader && window.__dogReader.update({self._reader_config()})", OUR_WORLD.value
            )


class Popup(QWebEngineView):
    """A temporary window outside the tree for sign-in and payment. It keeps window.opener."""

    def __init__(self, web: Web, request: QWebEngineNewWindowRequest, parent):
        super().__init__(parent)
        self.setWindowFlag(Qt.WindowType.Window)
        self.setAttribute(Qt.WidgetAttribute.WA_DeleteOnClose)
        self.web_page = page = Page(web, self)
        self.setPage(page)
        size = request.requestedGeometry()
        self.resize(max(320, min(size.width() or 520, 1600)), max(320, min(size.height() or 680, 1200)))
        page.titleChanged.connect(self._show_title)
        page.urlChanged.connect(self._show_title)
        page.windowCloseRequested.connect(self.close)
        page.newWindowRequested.connect(self._open_inside)
        self._show_title()
        request.openIn(page)

    def _open_inside(self, request) -> None:
        if request.isUserInitiated() and is_web_or_blank(request.requestedUrl().toString()):
            Popup(self.web_page.web, request, self.parent()).show()

    def _show_title(self) -> None:
        """No address bar here, so the title starts with the real site: a page can fake a title, not its host."""
        url = self.web_page.url()
        host, title = host_of(url.toString()), self.web_page.title()
        site = f"🔒 {host}" if url.scheme() == "https" else f"⚠ Não seguro · {host}"
        self.setWindowTitle(" — ".join(filter(None, [site if host else "Dog Browser", title if host else ""])))


class Pool:
    """The live views, least recently shown first."""

    def __init__(self, make_view, drop_view):
        self._make, self._drop = make_view, drop_view
        self.views: OrderedDict[int, PageView] = OrderedDict()

    def get(self, id: int | None) -> PageView | None:
        return self.views.get(id)

    def ensure(self, node, load: bool = True) -> PageView:
        view = self.views.get(node.id)
        if view is None:
            view = self.views[node.id] = self._make(node)
            if load:
                view.open(node.url or "", node.scroll_y)
        self.views.move_to_end(node.id)
        self._evict(keep=node.id)
        return view

    def _evict(self, keep: int) -> None:
        for id, view in list(self.views.items()):
            if len(self.views) <= MAX_LIVE:
                return
            if id != keep and not view.isVisible() and not view.web_page.recentlyAudible():
                view.save_scroll()
                self.drop(id)

    def drop(self, id: int) -> None:
        if view := self.views.pop(id, None):
            self._drop(view)
