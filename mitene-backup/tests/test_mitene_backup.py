import json
import os
import sys
import tempfile
import unittest
import urllib.error

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
import mitene_backup as mb  # noqa: E402

BASE = "https://example.invalid/f/TOKEN"  # 架空のURL
LOGIN_HTML = ('<form action="/f/TOKEN/login" method="post">'
              '<input type="hidden" name="authenticity_token" value="tok">'
              '<input type="password" name="password"></form>')


def page(items):
    return "<script>window.gon = %s;</script>" % json.dumps({"mediaFiles": items})


ITEMS = [
    {"uuid": "a1", "expiringUrl": "https://cdn.invalid/a1.jpg", "tookAt": "2026-10-03T10:00:00.000Z",
     "comments": [{"body": "はじめて立った"}]},
    {"uuid": "b2", "expiringUrl": "https://cdn.invalid/b2.jpg", "expiringVideoUrl": "https://cdn.invalid/b2.mp4",
     "tookAt": "2026-11-01T09:00:00.000Z", "comments": []},
    {"uuid": "c3", "expiringUrl": "https://cdn.invalid/c3.jpg", "tookAt": "2026-11-02T09:00:00.000Z"},
    {"uuid": "d4", "expiringUrl": "https://cdn.invalid/d4.jpg", "tookAt": "2026-11-03T09:00:00.000Z",
     "downloadable": False},
]


class FakeClient(mb.Client):
    def __init__(self, rate_limit_on=None, flaky=0):
        super().__init__(interval=0, sleep=lambda s: self.sleeps.append(s), log=lambda *_: None)
        self.sleeps, self.calls = [], []
        self.rate_limit_on, self.flaky = rate_limit_on, flaky
        self.logged_in = False

    def _open(self, url, data=None, headers=None):
        self.calls.append(url)
        if url == BASE:
            return 200, (page(ITEMS[:2]) if self.logged_in else LOGIN_HTML).encode()
        if url.endswith("/login"):
            assert b"password=pw" in data and b"authenticity_token=tok" in data
            self.logged_in = True
            return 200, page(ITEMS[:2]).encode()
        if url == BASE + "?page=2":
            return 200, page(ITEMS[2:]).encode()
        if url.startswith(BASE + "?page="):
            return 200, page([]).encode()
        if self.rate_limit_on and self.rate_limit_on in url:
            raise urllib.error.HTTPError(url, 429, "Too Many", {}, None)
        if self.flaky and "a1" in url:
            self.flaky -= 1
            raise urllib.error.HTTPError(url, 503, "busy", {}, None)
        return 200, b"DATA"


def quiet(*_):
    pass


class Tests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.out = self.tmp.name

    def tearDown(self):
        self.tmp.cleanup()

    def files(self):
        return sorted(os.path.relpath(os.path.join(d, f), self.out).replace(os.sep, "/")
                      for d, _, fs in os.walk(self.out) for f in fs)

    def cdn_calls(self, c):
        return [u for u in c.calls if "cdn.invalid" in u]

    def test_save_by_month_with_comment_and_skip_not_downloadable(self):
        self.assertEqual(mb.run(FakeClient(), BASE, "pw", self.out, log=quiet), 0)
        fs = self.files()
        self.assertEqual(len(fs), 4)  # a1.jpg + a1.txt + b2.mp4 + c3.jpg (d4は対象外)
        self.assertTrue(any(f.startswith("2026-10/") and f.endswith("a1.jpg") for f in fs))
        self.assertTrue(any(f.startswith("2026-11/") and f.endswith("b2.mp4") for f in fs))
        self.assertFalse(any("d4" in f for f in fs))
        txt = [f for f in fs if f.endswith(".txt")][0]
        with open(os.path.join(self.out, txt), encoding="utf-8") as fh:
            self.assertIn("はじめて立った", fh.read())

    def test_rerun_skips_saved(self):
        mb.run(FakeClient(), BASE, "pw", self.out, log=quiet)
        c = FakeClient()
        self.assertEqual(mb.run(c, BASE, "pw", self.out, log=quiet), 0)
        self.assertEqual(self.cdn_calls(c), [])  # 再ダウンロードなし

    def test_rate_limit_stops_then_resume(self):
        c = FakeClient(rate_limit_on="b2.mp4")
        self.assertEqual(mb.run(c, BASE, "pw", self.out, log=quiet), 2)
        self.assertEqual(len([f for f in self.files() if f.endswith(".jpg")]), 1)
        self.assertFalse([f for f in self.files() if f.endswith(".part")])
        self.assertEqual(len([u for u in c.calls if "b2.mp4" in u]), 1)  # リトライせず停止
        c2 = FakeClient()
        self.assertEqual(mb.run(c2, BASE, "pw", self.out, log=quiet), 0)
        self.assertEqual(len(self.cdn_calls(c2)), 2)  # 残りだけ取得
        self.assertEqual(len(self.files()), 4)

    def test_backoff_retry(self):
        c = FakeClient(flaky=2)
        self.assertEqual(mb.run(c, BASE, "pw", self.out, log=quiet), 0)
        self.assertEqual([s for s in c.sleeps if s >= 5], [5.0, 10.0])  # 指数バックオフ

    def test_wrong_password(self):
        class Bad(FakeClient):
            def _open(self, url, data=None, headers=None):
                if url.endswith("/login") or url == BASE:
                    return 200, LOGIN_HTML.encode()
                return super()._open(url, data, headers)
        self.assertEqual(mb.run(Bad(), BASE, "x", self.out, log=quiet), 1)
        self.assertEqual(self.files(), [])


if __name__ == "__main__":
    unittest.main()
