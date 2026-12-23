"""The readable .conf file: Portuguese, INI-like, the same file Windows and Mac read and write."""

from __future__ import annotations

from collections.abc import Callable
from dataclasses import dataclass, field

from .appearance import ACCENTS
from .sites import PopupPolicy, SiteRule
from .text import fold


@dataclass(frozen=True)
class Entry:
    section: str
    key: str
    setting: str
    kind: str  # bool, choice, int or text
    comment: str
    choices: dict[str, str] = field(default_factory=dict)  # word in the file -> stored value
    min: int = 0
    max: int = 0


ENTRIES = [
    Entry("aparencia", "tema", "appearance.theme", "choice", "sistema, claro ou escuro",
          {"sistema": "system", "claro": "light", "escuro": "dark"}),
    Entry("aparencia", "destaque", "appearance.accent", "choice",
          "caramelo, oceano, floresta, lavanda, cereja ou grafite", {a: a for a in ACCENTS}),
    Entry("aparencia", "mica", "appearance.mica", "bool", "fundo translúcido do Windows 11"),
    Entry("aparencia", "sites_seguem_tema", "appearance.pages-follow-theme", "bool",
          "pede aos sites o mesmo tema claro/escuro"),
    Entry("leitura", "tema", "reader.theme", "choice",
          "modo de leitura: automatico (segue o tema), claro, sepia ou escuro",
          {"automatico": "auto", "claro": "light", "sepia": "sepia", "escuro": "dark"}),
    Entry("leitura", "fonte", "reader.font", "choice", "serifa ou sem_serifa", {"serifa": "serif", "sem_serifa": "sans"}),
    Entry("leitura", "tamanho", "reader.size", "int", "tamanho do texto em pixels, de 14 a 32", min=14, max=32),
    Entry("leitura", "largura", "reader.width", "choice", "largura da coluna: estreita, media ou larga",
          {"estreita": "narrow", "media": "medium", "larga": "wide"}),
    Entry("barra_lateral", "largura", "layout.sidebarWidth", "int", "em pixels, de 200 a 640", min=200, max=640),
    Entry("bloqueador", "ligado", "adblock.enabled", "bool", "bloqueador de anúncios"),
    Entry("busca", "modelo", "search.template", "text", "endereço de busca; {0} é o que você digitou"),
    Entry("atualizacoes", "procurar_ao_abrir", "update.auto", "bool", "procura versão nova uma vez por dia"),
]  # fmt: skip
SETTING_KEYS = {e.setting for e in ENTRIES}

_TRUE = {"sim", "s", "true", "1", "ligado", "yes"}
_FALSE = {"nao", "n", "false", "0", "desligado", "no"}


@dataclass
class ConfData:
    settings: dict[str, str] = field(default_factory=dict)
    sites: list[SiteRule] = field(default_factory=list)
    warnings: list[str] = field(default_factory=list)


def _name(text: str) -> str:
    return fold(text).replace(" ", "_").replace("-", "_")


def _to_conf(e: Entry, raw: str) -> str | None:
    if e.kind == "bool":
        return {"true": "sim", "false": "não"}.get(raw.lower())
    if e.kind == "choice":
        return next((c for c, stored in e.choices.items() if stored == raw.lower()), None)
    if e.kind == "int":
        return raw if raw.lstrip("-").isdecimal() else None
    return raw


def _to_setting(e: Entry, value: str) -> str | None:
    v = _name(value)
    if e.kind == "bool":
        return "true" if v in _TRUE else "false" if v in _FALSE else None
    if e.kind == "choice":
        return e.choices.get(v) or (v if v in e.choices.values() else None)
    if e.kind == "int":
        try:
            return str(max(e.min, min(int(value), e.max)))
        except ValueError:
            return None
    return value or None


def _site_flags(r: SiteRule) -> str:
    flags = []
    if r.links_in_place:
        flags.append("links_no_lugar")
    if r.adblock_paused:
        flags.append("bloqueador_pausado")
    if r.popup_policy == PopupPolicy.ALWAYS_PAGE:
        flags.append("popups_como_pagina")
    if r.popup_policy == PopupPolicy.ALWAYS_POPUP:
        flags.append("popups_sempre")
    return ", ".join(flags) or "padrao"


def _parse_site(domain: str, value: str) -> SiteRule | None:
    domain = domain.strip().lower()
    if not domain or " " in domain or "/" in domain:
        return None
    links = paused = False
    popups = PopupPolicy.AUTO
    for flag in filter(None, (_name(f) for f in value.split(","))):
        match flag:
            case "links_no_lugar":
                links = True
            case "bloqueador_pausado":
                paused = True
            case "popups_como_pagina":
                popups = PopupPolicy.ALWAYS_PAGE
            case "popups_sempre":
                popups = PopupPolicy.ALWAYS_POPUP
            case "padrao":
                pass
            case _:
                return None
    return SiteRule(domain, links, paused, popups)


def export(get: Callable[[str], str | None], user_rules: list[SiteRule], profile: str = "") -> str:
    out = ["# Dog Browser: configurações"]
    if profile:
        out.append(f"# Perfil: {profile}")
    out.append("# Edite à vontade: sim/não, uma configuração por linha. Linhas com # são comentários.")
    out.append("# Não guarda senhas, cookies nem páginas.")
    for section in dict.fromkeys(e.section for e in ENTRIES):
        lines = []
        for e in ENTRIES:
            raw = get(e.setting) if e.section == section else None
            if raw is not None and (value := _to_conf(e, raw)) is not None:
                lines += [f"# {e.comment}", f"{e.key} = {value}"]
        if lines:
            out += ["", f"[{section}]", *lines]
    if user_rules:
        out += ["", "[sites]"]
        out.append("# domínio = links_no_lugar, bloqueador_pausado, popups_como_pagina ou popups_sempre (ou: padrao)")
        out += [f"{r.domain} = {_site_flags(r)}" for r in sorted(user_rules, key=lambda r: r.domain)]
    return "\n".join(out) + "\n"


def parse(text: str) -> ConfData:
    data = ConfData()
    section = ""
    by_name = {(e.section, e.key): e for e in ENTRIES}
    for number, raw in enumerate(text.removeprefix("\ufeff").splitlines(), 1):
        line = raw.strip()
        if not line or line[0] in "#;":
            continue
        if line[0] == "[" and line[-1] == "]":
            section = _name(line[1:-1])
            continue
        key, eq, value = (part.strip() for part in line.partition("="))
        if not eq or not key:
            data.warnings.append(f'Linha {number}: sem "=", ignorada.')
        elif section == "sites":
            if rule := _parse_site(key, value):
                data.sites.append(rule)
            else:
                data.warnings.append(f'Linha {number}: regra de site "{value}" não reconhecida.')
        elif (entry := by_name.get((section, _name(key)))) is None:
            data.warnings.append(f'Linha {number}: "{key}" em [{section}] não existe nesta versão, ignorada.')
        elif (setting := _to_setting(entry, value)) is None:
            data.warnings.append(f'Linha {number}: valor "{value}" não serve para {key} ({entry.comment}).')
        else:
            data.settings[entry.setting] = setting
    return data
