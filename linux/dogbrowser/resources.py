"""Files that ship with the app. A checkout uses the originals, so the page scripts have a single source."""

from functools import cache
from pathlib import Path

_PACKAGED = Path(__file__).parent / "data"
_REPO = Path(__file__).parents[2]
_IN_REPO = {
    "page-script.js": "src/DogBrowser.App/Browser/page-script.js",
    "Readability.js": "src/DogBrowser.App/Browser/Reader/Readability.js",
    "Readability-readerable.js": "src/DogBrowser.App/Browser/Reader/Readability-readerable.js",
    "reader.js": "src/DogBrowser.App/Browser/Reader/reader.js",
    "logins.js": "linux/dogbrowser/logins.js",
    "scriptlets.json": "build/scriptlets.json",
    "libdogblock.so": "native/dogblock/target/release/libdogblock.so",
    "dogbrowser.png": "linux/packaging/dogbrowser-256.png",
}


def data_file(name: str) -> Path:
    packaged = _PACKAGED / name
    return packaged if packaged.exists() else _REPO / _IN_REPO[name]


@cache
def data_text(name: str) -> str:
    return data_file(name).read_text("utf-8")
