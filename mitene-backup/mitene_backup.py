#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""みてね バックアップツール

自分の家族アルバムの写真・動画を、撮影月ごとのフォルダ(YYYY-MM)に保存します。
標準ライブラリだけで動きます(追加インストール不要)。

* 招待URLとパスワードは実行時に入力します。ファイルには保存しません。
* リクエストは1本ずつ、間隔を空けて送ります。
* 429(アクセス過多)を受けたら、すぐに止めて報告します。
* 保存済みファイルはスキップするので、途中で止めても再実行で続きから保存できます。

注意: みてねの画面構成が変わると動かなくなる可能性があります。README を参照してください。
"""
import argparse
import getpass
import hashlib
import html
import http.cookiejar
import json
import os
import random
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from html.parser import HTMLParser

USER_AGENT = "mitene-backup/1.0 (personal backup tool)"
MAX_RETRIES = 4          # 一時的な失敗のリトライ回数
BACKOFF_BASE = 5.0       # 指数バックオフの基準秒 (5,10,20,40秒)
DEFAULT_INTERVAL = 2.0   # リクエスト間隔(秒)
MAX_PAGES = 2000         # 無限ループ防止


class RateLimited(Exception):
    """サーバーからアクセス過多(429)と言われた。"""


class FatalError(Exception):
    """続行できないエラー(認証失敗など)。"""


# ---------------------------------------------------------------- HTTP
class Client:
    """同時接続1本・間隔つきの HTTP クライアント。"""

    def __init__(self, interval=DEFAULT_INTERVAL, sleep=time.sleep, log=print):
        self.interval = interval
        self._sleep = sleep
        self._log = log
        self._last = 0.0
        jar = http.cookiejar.CookieJar()
        self._opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(jar))

    # テストで差し替える: 実際の通信はここだけ
    def _open(self, url, data=None, headers=None):
        req = urllib.request.Request(url, data=data, headers=headers or {})
        with self._opener.open(req, timeout=60) as resp:
            return resp.status, resp.read()

    def _wait(self):
        gap = self.interval * random.uniform(1.0, 1.5)
        remain = self._last + gap - time.monotonic()
        if remain > 0:
            self._sleep(remain)

    def request(self, url, data=None, headers=None):
        """本文(bytes)を返す。429 は RateLimited、リトライ超過は FatalError。"""
        h = {"User-Agent": USER_AGENT}
        h.update(headers or {})
        if isinstance(data, dict):
            data = urllib.parse.urlencode(data).encode("utf-8")
            h["Content-Type"] = "application/x-www-form-urlencoded"
        last_err = None
        for attempt in range(MAX_RETRIES + 1):
            self._wait()
            try:
                _status, body = self._open(url, data, h)
                self._last = time.monotonic()
                return body
            except urllib.error.HTTPError as e:
                self._last = time.monotonic()
                if e.code == 429:
                    raise RateLimited("サーバーから「アクセスが多すぎる(429)」と言われました。")
                if e.code in (401, 403, 404, 410):
                    raise FatalError("HTTP %d: %s" % (e.code, url_for_log(url)))
                last_err = "HTTP %d" % e.code
            except (urllib.error.URLError, OSError) as e:
                self._last = time.monotonic()
                last_err = str(e)
            if attempt < MAX_RETRIES:
                wait = BACKOFF_BASE * (2 ** attempt)
                self._log("  通信に失敗(%s)。%d秒待って再試行します(%d/%d)" %
                          (last_err, wait, attempt + 1, MAX_RETRIES))
                self._sleep(wait)
        raise FatalError("通信に失敗しました(%s): %s" % (last_err, url_for_log(url)))


def url_for_log(url):
    """ログに出すとき、トークンやクエリを伏せる。"""
    p = urllib.parse.urlsplit(url)
    return "%s://%s/..." % (p.scheme, p.netloc)


# ---------------------------------------------------------------- 解析
class _FormParser(HTMLParser):
    def __init__(self):
        super().__init__()
        self.forms = []
        self._cur = None

    def handle_starttag(self, tag, attrs):
        a = dict(attrs)
        if tag == "form":
            self._cur = {"action": a.get("action") or "", "inputs": []}
            self.forms.append(self._cur)
        elif tag == "input" and self._cur is not None:
            self._cur["inputs"].append(a)

    def handle_endtag(self, tag):
        if tag == "form":
            self._cur = None


def find_password_form(page_html, base_url):
    """パスワード入力フォームを探し、(送信先URL, 送信項目 dict, パスワード項目名) を返す。"""
    p = _FormParser()
    p.feed(page_html)
    for f in p.forms:
        pw = [i for i in f["inputs"] if (i.get("type") or "").lower() == "password"]
        if not pw:
            continue
        fields = {}
        for i in f["inputs"]:
            name = i.get("name")
            if name and (i.get("type") or "").lower() == "hidden":
                fields[name] = html.unescape(i.get("value") or "")
        action = urllib.parse.urljoin(base_url, f["action"] or base_url)
        return action, fields, pw[0].get("name") or "password"
    return None


def extract_json_blobs(page_html):
    """ページ内の JSON(window.gon = {...} や <script type=application/json>)を集める。"""
    blobs = []
    dec = json.JSONDecoder()
    for m in re.finditer(r"window\.gon\s*=\s*", page_html):
        try:
            obj, _ = dec.raw_decode(page_html[m.end():])
            blobs.append(obj)
        except ValueError:
            pass
    for m in re.finditer(r"<script[^>]*type=[\"']application/(?:ld\+)?json[\"'][^>]*>(.*?)</script>",
                         page_html, re.S):
        try:
            blobs.append(json.loads(m.group(1)))
        except ValueError:
            pass
    return blobs


_TIME_KEYS = ("tookAt", "took_at", "takenAt", "createdAt", "created_at")


def _walk(obj):
    if isinstance(obj, dict):
        yield obj
        for v in obj.values():
            yield from _walk(v)
    elif isinstance(obj, list):
        for v in obj:
            yield from _walk(v)


def parse_comments(d):
    out = []
    for c in d.get("comments") or []:
        if isinstance(c, dict):
            body = c.get("body") or c.get("content") or c.get("text") or ""
            if body:
                out.append(str(body))
        elif isinstance(c, str) and c:
            out.append(c)
    return out


def parse_items(blobs):
    """JSON から写真・動画の情報を取り出す。ダウンロード不可と明示されたものは除く。"""
    items = {}
    for blob in blobs:
        for d in _walk(blob):
            video = d.get("expiringVideoUrl") or d.get("expiring_video_url")
            photo = d.get("expiringUrl") or d.get("expiring_url")
            url = video or photo
            if not isinstance(url, str) or not url.startswith("http"):
                continue
            if d.get("downloadable") is False or d.get("canDownload") is False:
                continue  # 許可されていないものは対象外
            took = next((d[k] for k in _TIME_KEYS if isinstance(d.get(k), str)), "")
            ident = str(d.get("uuid") or d.get("id") or
                        hashlib.sha1(urllib.parse.urlsplit(url).path.encode()).hexdigest()[:12])
            items[ident] = {
                "id": ident,
                "url": url,
                "kind": "video" if video else "photo",
                "took_at": took,
                "comments": parse_comments(d),
            }
    return list(items.values())


def month_of(took_at):
    m = re.match(r"(\d{4})-(\d{2})", took_at or "")
    return "%s-%s" % m.groups() if m else "unknown"


def stamp_of(took_at):
    m = re.match(r"(\d{4})-(\d{2})-(\d{2})[T ](\d{2}):(\d{2}):(\d{2})", took_at or "")
    return "%s%s%s_%s%s%s" % m.groups() if m else "00000000_000000"


def ext_of(item):
    ext = os.path.splitext(urllib.parse.urlsplit(item["url"]).path)[1].lower()
    if re.fullmatch(r"\.[a-z0-9]{2,5}", ext):
        return ext
    return ".mp4" if item["kind"] == "video" else ".jpg"


def target_path(out_dir, item):
    safe_id = re.sub(r"[^A-Za-z0-9_-]", "", item["id"])[:40]
    name = "%s_%s%s" % (stamp_of(item["took_at"]), safe_id, ext_of(item))
    return os.path.join(out_dir, month_of(item["took_at"]), name)


# ---------------------------------------------------------------- 本体
def login_and_list(client, album_url, password, log=print):
    """ログインして全ページから写真・動画の一覧を集める。"""
    body = client.request(album_url).decode("utf-8", "replace")
    form = find_password_form(body, album_url)
    if form:
        action, fields, pwname = form
        fields[pwname] = password
        body = client.request(action, data=fields, headers={"Referer": album_url}).decode("utf-8", "replace")
        if find_password_form(body, action):
            raise FatalError("パスワードが違うようです(ログインできませんでした)。")
    found = {}
    page = 1
    while page <= MAX_PAGES:
        new = 0
        for it in parse_items(extract_json_blobs(body)):
            if it["id"] not in found:
                found[it["id"]] = it
                new += 1
        log("  一覧取得 ページ%d: 累計 %d 件" % (page, len(found)))
        if new == 0:
            break
        page += 1
        sep = "&" if "?" in album_url else "?"
        body = client.request("%s%spage=%d" % (album_url, sep, page)).decode("utf-8", "replace")
    return list(found.values())


def save_item(client, out_dir, item):
    """1件保存。保存済みなら False、新規保存なら True。"""
    path = target_path(out_dir, item)
    if os.path.exists(path):
        return False
    os.makedirs(os.path.dirname(path), exist_ok=True)
    data = client.request(item["url"])
    tmp = path + ".part"
    with open(tmp, "wb") as f:
        f.write(data)
    os.replace(tmp, path)  # 完成してから名前を付ける(途中停止でも壊れたファイルを残さない)
    if item["comments"]:
        with open(os.path.splitext(path)[0] + ".txt", "w", encoding="utf-8") as f:
            f.write("\n".join(item["comments"]) + "\n")
    return True


def run(client, album_url, password, out_dir, log=print):
    """戻り値: 0=完了, 2=レート制限で停止, 1=エラー"""
    try:
        items = login_and_list(client, album_url, password, log)
    except RateLimited as e:
        log("停止: %s 時間をおいてから再実行してください。" % e)
        return 2
    except FatalError as e:
        log("エラー: %s" % e)
        return 1
    total = len(items)
    if total == 0:
        log("保存できる写真・動画が見つかりませんでした(画面仕様が変わった可能性があります)。")
        return 1
    items.sort(key=lambda i: (i["took_at"], i["id"]))
    done = sum(1 for i in items if os.path.exists(target_path(out_dir, i)))
    log("全 %d 件中、保存済み %d 件。続きから保存します。" % (total, done))
    failed = 0
    for it in items:
        try:
            if save_item(client, out_dir, it):
                done += 1
                log("[%d/%d] 保存: %s" % (done, total, os.path.relpath(target_path(out_dir, it), out_dir)))
        except RateLimited as e:
            log("停止: %s 保存済み %d/%d 件。時間をおいて再実行すると続きから保存します。" % (e, done, total))
            return 2
        except FatalError as e:
            failed += 1
            log("  スキップ(保存できませんでした): %s" % e)
    log("終了: 保存済み %d/%d 件%s" % (done, total, "(失敗 %d 件)" % failed if failed else ""))
    return 1 if failed else 0


def main(argv=None):
    ap = argparse.ArgumentParser(description="みてねの写真・動画を撮影月フォルダに保存します")
    ap.add_argument("-o", "--out", default="mitene_photos", help="保存先フォルダ(既定: mitene_photos)")
    ap.add_argument("--interval", type=float, default=DEFAULT_INTERVAL,
                    help="リクエスト間隔の秒数(既定 %.0f、1未満は不可)" % DEFAULT_INTERVAL)
    args = ap.parse_args(argv)
    url = input("みてねの招待URLを貼り付けてください: ").strip()
    if not url.startswith("https://"):
        print("https:// で始まるURLを入力してください。")
        return 1
    password = getpass.getpass("パスワード(入力しても表示されません): ")
    client = Client(interval=max(1.0, args.interval))
    return run(client, url, password, args.out)


if __name__ == "__main__":
    sys.exit(main())
