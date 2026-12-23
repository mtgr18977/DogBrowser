"""Decides where each navigation goes in the tree: the same rules as NavigationRouter.cs.

1. A sized or blank new window is a popup outside the tree (sign-in, payment).
2. An address already open focuses that page, unless Alt asks for a duplicate.
3. A typed address becomes a page at the end of the current farejada.
4. Any other link or new window becomes a child of the source page (Shift: a sibling).
"""

from __future__ import annotations

from dataclasses import dataclass
from enum import Enum, auto

from .sites import PopupPolicy, SiteRules
from .trails import Kind, Node, TrailStore
from .urls import same_page


class Origin(Enum):
    LINK = auto()
    NEW_WINDOW = auto()
    TYPED = auto()


class Action(Enum):
    STAY = auto()
    FOCUS = auto()
    CHILD = auto()
    SIBLING = auto()
    IN_TRAILHEAD = auto()
    POPUP = auto()


@dataclass(frozen=True)
class Request:
    url: str
    origin: Origin
    source_id: int | None = None
    shift: bool = False
    alt: bool = False
    sized: bool = False  # window.open asked for a size or position
    trailhead_id: int | None = None


@dataclass(frozen=True)
class Decision:
    action: Action
    url: str
    node_id: int | None = None


class Router:
    def __init__(self, trails: TrailStore, sites: SiteRules):
        self.trails, self.sites = trails, sites

    def decide(self, r: Request) -> Decision:
        source = self.trails.get(r.source_id)
        source_id = source.id if source else None
        url = r.url.strip()
        blank = not url or url.lower().startswith("about:blank")

        if r.origin == Origin.NEW_WINDOW:
            policy = self.sites.rule_for(source.url if source else None).popup_policy
            if blank or policy == PopupPolicy.ALWAYS_POPUP or (policy == PopupPolicy.AUTO and r.sized):
                return Decision(Action.POPUP, url, source_id)
        if not r.alt:
            if source and r.origin == Origin.LINK and same_page(source.url, url):
                return Decision(Action.STAY, url, source_id)
            if existing := self.trails.find_open(url, excluding=source_id):
                return Decision(Action.FOCUS, url, existing.id)
        if source is None or r.origin == Origin.TYPED:
            head = r.trailhead_id
            if head is None and source and (t := self.trails.trailhead_of(source_id)):
                head = t.id
            return Decision(Action.IN_TRAILHEAD, url, head)
        if r.shift and source.kind == Kind.PAGE:
            return Decision(Action.SIBLING, url, source_id)
        return Decision(Action.CHILD, url, source_id)

    def apply(self, d: Decision) -> Node | None:
        """The page to show, or None when the page stays or a popup opens."""
        match d.action:
            case Action.FOCUS:
                return self.trails.get(d.node_id)
            case Action.CHILD:
                return self.trails.add_child(d.node_id, d.url)
            case Action.SIBLING:
                return self.trails.add_sibling(d.node_id, d.url)
            case Action.IN_TRAILHEAD:
                head = self.trails.get(d.node_id)
                if head is None or not head.is_open:
                    head = self.trails.ensure_trailhead()
                return self.trails.add_child(head.id, d.url)
        return None
