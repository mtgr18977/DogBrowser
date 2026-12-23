"""Offers to save a login after it worked and to fill it later. The passwords live in the system keyring."""

from __future__ import annotations

import json
import logging
import queue
import threading
import time
from collections.abc import Callable
from dataclasses import dataclass, field

from PySide6.QtCore import QObject, Qt, Signal

from .core.logins import Keyring, KeyringError, Login, site_name, site_of

log = logging.getLogger(__name__)

PENDING_SECONDS = 120
MAX_TEXT = 1000


class Vault(QObject):
    """Runs the keyring's calls on a thread, in order, and brings each answer back to the window's."""

    failed = Signal(str)
    _answered = Signal(object, object)

    def __init__(self, keyring: Keyring, parent=None):
        super().__init__(parent)
        self._keyring = keyring
        self._work: queue.SimpleQueue = queue.SimpleQueue()
        self._closed = False
        self._answered.connect(lambda then, value: then(value), Qt.ConnectionType.QueuedConnection)
        self._thread: threading.Thread | None = None

    def ask(self, question: Callable[[Keyring], object], then: Callable[[object], None] = lambda _: None) -> None:
        if self._thread is None:
            # A daemon: a keyring that waits for its password must not keep Dog from closing.
            self._thread = threading.Thread(target=self._run, daemon=True, name="keyring")
            self._thread.start()
        self._work.put((question, then))

    def close(self) -> None:
        self._closed = True
        self._work.put(None)

    def _run(self) -> None:
        while (job := self._work.get()) is not None and not self._closed:
            question, then = job
            signal, values = self._answered, (then,)
            try:
                values = (then, question(self._keyring))
            except KeyringError as e:
                signal, values = self.failed, (str(e),)
            except Exception as e:
                log.warning("keyring: %s", type(e).__name__)  # never the message: it could quote a value
                signal, values = self.failed, ("O chaveiro do sistema não respondeu como esperado.",)
            if self._closed:
                return
            signal.emit(*values)


@dataclass
class _Page:
    """What is known about the login on one page."""

    form: str = ""  # "password", "username" (first step of two) or ""
    origin: str = ""
    logins: list[Login] = field(default_factory=list)
    username: str = ""  # from the first step
    username_site: str = ""
    pending: tuple[Login, str, float] | None = None  # sent, and not yet known to have worked
    question: object = field(default_factory=object)  # owner of the "fill?" question, which goes when the page goes


class Passwords(QObject):
    """Between the pages, the keyring and the questions above the page."""

    form_changed = Signal(object)  # view

    def __init__(self, vault: Vault, store, ask_bar, parent=None, private: bool = False):
        super().__init__(parent)
        self.vault, self._store, self._ask_bar = vault, store, ask_bar
        self._private = private  # fills what the profile has, and saves nothing
        self._pages: dict[object, _Page] = {}

    # ---- settings, never synced: they are about this computer's keyring ----

    @property
    def enabled(self) -> bool:
        return self._store.get_bool("passwords.enabled")

    @enabled.setter
    def enabled(self, on: bool) -> None:
        self._store.set("passwords.enabled", on)

    @property
    def never(self) -> list[str]:
        try:
            sites = json.loads(self._store.get("passwords.never") or "[]")
        except ValueError:
            return []
        return [s for s in sites if isinstance(s, str)] if isinstance(sites, list) else []

    @never.setter
    def never(self, sites: list[str]) -> None:
        self._store.set("passwords.never", json.dumps(sorted(set(sites))))

    # ---- what pages say ----

    def page(self, view) -> _Page:
        return self._pages.setdefault(view, _Page())

    def forget(self, view) -> None:
        if page := self._pages.pop(view, None):
            self._ask_bar.drop(page.question)

    def load_started(self, view) -> None:
        page = self.page(view)
        self._ask_bar.drop(page.question)
        page.form, page.logins = "", []

    def message(self, view, m: dict) -> None:
        origin = m.get("origin")
        site = site_of(origin) if isinstance(origin, str) else None
        # The origin comes from our script, but a hijacked page process could lie: it must match the address.
        if not self.enabled or not site or site != site_of(view.address):
            return
        page = self.page(view)
        if m.get("type") == "login-sent":
            username, password = m.get("username"), m.get("password")
            if all(isinstance(x, str) and len(x) <= MAX_TEXT for x in (username, password)):
                self._sent(page, site, username, password)
        elif m.get("form") in ("password", "username", ""):
            page.form, page.origin = m["form"], origin
            self._form(view, page, site)

    def _sent(self, page: _Page, site: str, username: str, password: str) -> None:
        if not password:
            page.username, page.username_site = username, site
            return
        if not username and page.username_site == site:
            username = page.username
        if not self._private and site not in self.never:
            page.pending = Login(site, username), password, time.monotonic()

    def _form(self, view, page: _Page, site: str) -> None:
        self._ask_bar.drop(page.question)
        page.logins = []
        self.form_changed.emit(view)
        if page.form == "password":
            page.pending = None  # it asks for the password again: the last one was wrong
        if page.form and self._store.get_bool(
            "passwords.used", False
        ):  # else the keyring may ask to be unlocked for nothing
            self.vault.ask(lambda k: k.find(site), lambda logins: self._found(view, page, site, logins))
        if not page.form:
            self.settled(view)

    def settled(self, view) -> None:
        """The form is gone, so the login worked."""
        page = self.page(view)
        if not page.pending:
            return
        (login, password, at), page.pending = page.pending, None
        if time.monotonic() - at > PENDING_SECONDS:
            return
        if not self._store.get_bool("passwords.used", False):
            self._offer_to_save(view, login, password, None)
            return
        self.vault.ask(lambda k: k.password(login), lambda old: self._offer_to_save(view, login, password, old))

    # ---- questions ----

    def _offer_to_save(self, view, login: Login, password: str, old: str | None) -> None:
        if old == password or view not in self._pages:
            return
        who, where = login.username or "esta conta", site_name(login.site)
        text = f"Trocar a senha guardada de {who} em {where}?" if old else f"Guardar a senha de {who} em {where}?"
        self._ask_bar.ask(view, text, "Trocar" if old else "Guardar",
                          lambda ok: ok and self.save(login, password),
                          never=("Nunca neste site", lambda: self._never(login.site)))  # fmt: skip

    def _never(self, site: str) -> None:
        self.never = [*self.never, site]

    def save(self, login: Login, password: str) -> None:
        self.vault.ask(lambda k: k.save(login, password), lambda _: self.mark_used())

    def mark_used(self) -> None:
        self._store.set("passwords.used", True)

    def _found(self, view, page: _Page, site: str, logins: list[Login]) -> None:
        if self._pages.get(view) is not page or not page.form or site_of(page.origin) != site:
            return  # the page moved on while the keyring answered
        page.logins = logins
        self.form_changed.emit(view)
        if len(logins) == 1:
            who = logins[0].username or "a conta guardada"
            self._ask_bar.ask(page.question, f"Entrar em {site_name(site)} como {who}?", "Preencher",
                              lambda ok: ok and self.fill(view, logins[0]))  # fmt: skip

    def fill(self, view, login: Login) -> None:
        page = self.page(view)
        if login not in page.logins or site_of(page.origin) != login.site:
            return
        self._ask_bar.drop(page.question)
        origin = page.origin
        self.vault.ask(lambda k: k.password(login), lambda password: self._fill(view, origin, login, password))

    def _fill(self, view, origin: str, login: Login, password: str | None) -> None:
        if password is not None and view in self._pages:
            # The script compares the origin again, at the moment it fills.
            view.run_login_script(origin, login.username, password)
