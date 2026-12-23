"""Dog Browser para Linux: Qt 6 (PySide6) e QtWebEngine (Chromium)."""

__version__ = "0.0.0"  # o empacotamento grava a versão real em _version.py

try:
    from ._version import __version__  # noqa: F401
except ImportError:
    pass
