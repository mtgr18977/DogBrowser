import unicodedata


def fold(text: str | None) -> str:
    """Lower case, no accents, single spaces ("Médico  Já" -> "medico ja"). Same as TrailSearch.Fold on Windows."""
    if not text:
        return ""
    plain = "".join(c for c in unicodedata.normalize("NFD", text) if unicodedata.category(c) != "Mn")
    return " ".join(plain.lower().split())
