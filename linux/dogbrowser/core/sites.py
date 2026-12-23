"""Per-site rules. A rule covers the domain and its subdomains; the most specific one wins."""

from __future__ import annotations

from dataclasses import dataclass, replace
from enum import IntEnum

from . import stamp
from .urls import host_of


class PopupPolicy(IntEnum):
    AUTO = 0
    ALWAYS_PAGE = 1
    ALWAYS_POPUP = 2


POPUP_JSON = {PopupPolicy.AUTO: "auto", PopupPolicy.ALWAYS_PAGE: "alwaysPage", PopupPolicy.ALWAYS_POPUP: "alwaysPopup"}


@dataclass(frozen=True)
class SiteRule:
    domain: str
    links_in_place: bool = False
    adblock_paused: bool = False
    popup_policy: PopupPolicy = PopupPolicy.AUTO
    updated_at: int = 0  # 0 for the built-in rules


# Web apps where opening every link as a new page would be wrong.
DEFAULT_DOMAINS = (
    "mail.google.com", "calendar.google.com", "docs.google.com", "drive.google.com", "accounts.google.com",
    "youtube.com", "fastmail.com", "claude.ai", "outlook.live.com", "outlook.office.com", "web.whatsapp.com",
)  # fmt: skip


class SiteRules:
    def __init__(self, user_rules: list[SiteRule] = (), on_change=None):
        self._rules = {d: SiteRule(d, links_in_place=True) for d in DEFAULT_DOMAINS}
        self._rules.update({r.domain.lower(): r for r in user_rules})
        self.on_change = on_change or (lambda rule: None)

    def rule_for(self, url_or_host: str | None) -> SiteRule:
        text = url_or_host or ""
        host = (host_of(text) if "://" in text else text.lower()) or ""
        h = host
        while h:
            if h in self._rules:
                return self._rules[h]
            h = h.partition(".")[2]
        return SiteRule(host)

    def set(self, rule: SiteRule) -> SiteRule:
        rule = replace(rule, domain=rule.domain.lower(), updated_at=stamp.now())
        self._rules[rule.domain] = rule
        self.on_change(rule)
        return rule

    @property
    def user_rules(self) -> list[SiteRule]:
        return [r for r in self._rules.values() if r.updated_at]

    @property
    def links_in_place_domains(self) -> list[str]:
        return sorted(r.domain for r in self._rules.values() if r.links_in_place)

    def merge(self, remote: list[SiteRule]) -> int:
        """Takes rules from another computer; the most recent change per domain wins."""
        changed = 0
        for r in remote:
            key = r.domain.lower()
            if not key or not r.updated_at or (key in self._rules and self._rules[key].updated_at >= r.updated_at):
                continue
            self._rules[key] = replace(r, domain=key)
            self.on_change(self._rules[key])
            changed += 1
        return changed
