"""Saved logins, in the system keyring (Secret Service: GNOME Keyring, KeePassXC, KWallet).

Dog writes no password to its own files. Every call may wait for the user to unlock the keyring,
so the window goes through passwords.Vault, which has a thread for it.
"""

from __future__ import annotations

import csv
import io
from dataclasses import dataclass
from urllib.parse import urlsplit

_SCHEMA = "io.github.mtgr18977.dogbrowser.Login"


class KeyringError(Exception):
    """In words for the user."""


@dataclass(frozen=True, order=True)
class Login:
    site: str
    username: str


def site_of(url: str | None) -> str | None:
    """Where a login belongs: scheme, host and port, with "www." aside. None where Dog does not handle passwords."""
    try:
        parts = urlsplit(url or "")
        host, port = (parts.hostname or "").removeprefix("www."), parts.port
    except ValueError:
        return None
    local = host in ("localhost", "127.0.0.1")
    if not host or not (parts.scheme == "https" or (parts.scheme == "http" and local)):
        return None  # over http anyone on the network could read the password, or ask for it
    if port in (None, {"https": 443, "http": 80}[parts.scheme]):
        return f"{parts.scheme}://{host}"
    return f"{parts.scheme}://{host}:{port}"


def site_name(site: str) -> str:
    return site.removeprefix("https://")


def parse_csv(text: str) -> list[tuple[Login, str]]:
    """What Chromium, Firefox, Bitwarden and 1Password export. Raises ValueError if it is something else."""
    rows = csv.reader(io.StringIO(text.removeprefix("\ufeff")))
    header = [h.strip().lower() for h in next(rows, [])]

    def column(*names: str) -> int:
        for name in names:
            if name in header:
                return header.index(name)
        raise ValueError("O arquivo não tem as colunas de endereço, usuário e senha.")

    url, user = column("url", "login_uri", "website"), column("username", "login_username")
    password = column("password", "login_password")
    found: dict[Login, str] = {}
    try:
        for row in rows:
            if len(row) <= max(url, user, password) or not row[password]:
                continue
            # Bitwarden puts every address of an item in one cell.
            for address in row[url].split(","):
                if site := site_of(address.strip()):
                    found[Login(site, row[user].strip())] = row[password]
    except csv.Error as e:
        raise ValueError(f"O arquivo está com defeito: {e}") from e
    return list(found.items())


class Keyring:
    """The logins of one profile. Not thread-safe: use it from a single thread."""

    def __init__(self, profile_id: str):
        self._profile = profile_id
        self._bus = None

    def _collection(self):
        try:
            import secretstorage
        except ImportError as e:
            raise KeyringError("Falta o pacote python-secretstorage.") from e
        try:
            if self._bus is None:
                self._bus = secretstorage.dbus_init()
            collection = secretstorage.get_default_collection(self._bus)
            if collection.is_locked() and collection.unlock():
                raise KeyringError("O chaveiro do sistema continua bloqueado.")
            return collection
        except KeyringError:
            raise
        except Exception as e:  # the library lets D-Bus and socket errors through
            self._bus = None
            raise KeyringError("Não achei um chaveiro no sistema. Instale o gnome-keyring e entre de novo.") from e

    def _attributes(self, **more: str) -> dict[str, str]:
        return {"xdg:schema": _SCHEMA, "profile": self._profile, **more}

    def _items(self, **more: str) -> list:
        return list(self._collection().search_items(self._attributes(**more)))

    def find(self, site: str | None = None) -> list[Login]:
        """The logins of a site, or all of them."""
        items = self._items(site=site) if site else self._items()
        attributes = [i.get_attributes() for i in items]
        return sorted({Login(a.get("site", ""), a.get("username", "")) for a in attributes})

    def password(self, login: Login) -> str | None:
        for item in self._items(site=login.site, username=login.username):
            return item.get_secret().decode("utf-8", "replace")
        return None

    def save(self, login: Login, password: str) -> None:
        self._collection().create_item(
            f"Dog Browser: {login.username} em {site_name(login.site)}",
            self._attributes(site=login.site, username=login.username),
            password.encode(),
            replace=True,
        )

    def delete(self, login: Login) -> None:
        for item in self._items(site=login.site, username=login.username):
            item.delete()

    def delete_all(self) -> int:
        items = self._items()
        for item in items:
            item.delete()
        return len(items)
