import pytest

from dogbrowser.core.logins import Login, parse_csv, site_of


@pytest.mark.parametrize(
    ("url", "site"),
    [
        ("https://www.netflix.com/login?x=1", "https://netflix.com"),
        ("https://accounts.google.com:443/", "https://accounts.google.com"),
        ("https://exemplo.com:8443/", "https://exemplo.com:8443"),
        ("http://127.0.0.1:8000/entrar", "http://127.0.0.1:8000"),
        ("http://exemplo.com/", None),
        ("https://exemplo.com:porta/", None),
        ("file:///home/ana/x.html", None),
        ("android://abc@com.netflix/", None),
        ("", None),
        (None, None),
    ],
)
def test_site_of(url, site):
    assert site_of(url) == site


def test_sites_do_not_mix():
    assert len({site_of(u) for u in ("https://a.com", "https://b.a.com", "https://a.com:444", "https://a.com.br")}) == 4


def test_chromium_csv():
    text = '\ufeffname,url,username,password,note\nNetflix,https://www.netflix.com/login,ana,"a,b""c",\nVelho,http://x.com,ana,1,\n'
    assert parse_csv(text) == [(Login("https://netflix.com", "ana"), 'a,b"c')]


def test_bitwarden_firefox_and_1password_csv():
    bitwarden = (
        "folder,type,name,login_uri,login_username,login_password\n"
        ',login,G,"https://a.com,https://b.com",ana,1\n,note,N,,,\n'
    )
    assert [login.site for login, _ in parse_csv(bitwarden)] == ["https://a.com", "https://b.com"]
    assert parse_csv('"url","username","password","httpRealm"\n"https://a.com","ana","1",""\n')
    assert parse_csv("Title,Url,Username,Password\nA,https://a.com,ana,1\n")


def test_other_files_are_refused():
    for text in ("", "a,b\n1,2\n", "url,username\nhttps://a.com,ana\n"):
        with pytest.raises(ValueError):
            parse_csv(text)
