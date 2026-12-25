"""似たカット(連写など)を知覚ハッシュ(dHash)でグループ化し、結果をキャッシュする。"""
from __future__ import annotations

import hashlib
import json
import os
import tempfile
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from typing import Callable, Dict, List, Optional, Tuple

from PIL import Image

IMAGE_EXTS = {".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif"}
CACHE_VERSION = 1
# 64bit を 8bit x 8 個に分けるので、距離 7 以下なら必ずどれか 1 個は完全一致する
CHUNKS = 8
MAX_THRESHOLD = 7

Progress = Optional[Callable[[str], None]]


def scan_photos(root: Path) -> List[Path]:
    """root 以下(撮影月フォルダ含む)の画像ファイルを集める。"""
    found: List[Path] = []
    for dirpath, _dirs, names in os.walk(root):
        for name in names:
            if Path(name).suffix.lower() in IMAGE_EXTS:
                found.append(Path(dirpath) / name)
    found.sort()
    return found


def dhash(path: Path) -> int:
    """9x8 のグレースケールに縮小して隣り合う画素の明暗を比べる 64bit ハッシュ。"""
    with Image.open(path) as im:
        im.draft("L", (64, 64))  # JPEG は縮小しながら読み込んで高速化
        small = im.convert("L").resize((9, 8), Image.LANCZOS)
        px = list(small.getdata())
    value = 0
    for y in range(8):
        for x in range(8):
            value = (value << 1) | (1 if px[y * 9 + x] > px[y * 9 + x + 1] else 0)
    return value


def _hamming(a: int, b: int) -> int:
    return bin(a ^ b).count("1")


def group_hashes(items: List[Tuple[str, Optional[int]]], threshold: int) -> List[List[str]]:
    """(キー, ハッシュ) を距離 threshold 以下でまとめる。ハッシュ無しは単独グループ。"""
    threshold = max(0, min(threshold, MAX_THRESHOLD))
    n = len(items)
    parent = list(range(n))

    def find(i: int) -> int:
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    for c in range(CHUNKS):
        shift = c * 8
        buckets: Dict[int, List[int]] = {}
        for i, (_k, h) in enumerate(items):
            if h is not None:
                buckets.setdefault((h >> shift) & 0xFF, []).append(i)
        for members in buckets.values():
            for a in range(len(members)):
                ia = members[a]
                ha = items[ia][1]
                for b in range(a + 1, len(members)):
                    ib = members[b]
                    ra, rb = find(ia), find(ib)
                    if ra != rb and _hamming(ha, items[ib][1]) <= threshold:
                        parent[rb] = ra

    groups: Dict[int, List[str]] = {}
    for i, (k, _h) in enumerate(items):
        groups.setdefault(find(i), []).append(k)
    return sorted((sorted(g) for g in groups.values()), key=lambda g: g[0])


def _empty_cache() -> dict:
    return dict(version=CACHE_VERSION, hashes={}, groups=None)


def _load_cache(path: Path) -> dict:
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
        if data.get("version") == CACHE_VERSION:
            return data
    except (OSError, ValueError):
        pass
    return _empty_cache()


def _save_cache(path: Path, data: dict) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    fd, tmp = tempfile.mkstemp(dir=str(path.parent), suffix=".tmp")
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as f:
            json.dump(data, f)
        os.replace(tmp, path)  # 途中で止まってもキャッシュを壊さない
    except BaseException:
        if os.path.exists(tmp):
            os.unlink(tmp)
        raise


def load_groups(
    root: Path,
    cache_path: Path,
    threshold: int = 5,
    rebuild: bool = False,
    progress: Progress = None,
    workers: int = 4,
) -> List[List[Path]]:
    """写真フォルダをグループ化して返す。計算済みのハッシュ・グループはキャッシュを再利用する。"""
    say = progress or (lambda _m: None)
    threshold = max(0, min(threshold, MAX_THRESHOLD))
    say("写真を探しています…")
    files = scan_photos(root)
    rel = {p: p.relative_to(root).as_posix() for p in files}
    cache = _empty_cache() if rebuild else _load_cache(cache_path)
    hashes: Dict[str, list] = cache["hashes"]

    todo = []
    stats = {}
    for p in files:
        st = p.stat()
        stats[p] = (st.st_mtime_ns, st.st_size)
        old = hashes.get(rel[p])
        if not old or old[0] != stats[p][0] or old[1] != stats[p][1]:
            todo.append(p)

    if todo:
        say(f"新しい写真 {len(todo)} 枚の特徴を調べます(初回は時間がかかります。途中で止めても続きから再開できます)")

        def work(p: Path):
            try:
                return p, dhash(p)
            except Exception:
                return p, None

        done = 0
        with ThreadPoolExecutor(max_workers=workers) as pool:
            for p, h in pool.map(work, todo):
                hashes[rel[p]] = [stats[p][0], stats[p][1], None if h is None else f"{h:016x}"]
                done += 1
                if done % 500 == 0:
                    say(f"  {done} / {len(todo)}")
                if done % 3000 == 0:
                    _save_cache(cache_path, cache)

    live = set(rel.values())
    for k in [k for k in hashes if k not in live]:
        del hashes[k]  # 消えた写真の分を掃除

    items: List[Tuple[str, Optional[int]]] = []
    for p in files:
        h = hashes[rel[p]][2]
        items.append((rel[p], int(h, 16) if h else None))
    body = "\n".join(f"{k}:{'-' if h is None else format(h, 'x')}" for k, h in items)
    sig = hashlib.sha1(f"{threshold}\n{body}".encode()).hexdigest()

    cached = cache.get("groups")
    if cached and cached.get("sig") == sig:
        say("グループ化のキャッシュを使います")
        group_keys = cached["list"]
    else:
        say("似た写真をグループ化しています…")
        group_keys = group_hashes(items, threshold)
        cache["groups"] = dict(sig=sig, list=group_keys)
    _save_cache(cache_path, cache)

    by_rel = {v: k for k, v in rel.items()}
    result = [[by_rel[k] for k in g if k in by_rel] for g in group_keys]
    result = [g for g in result if g]
    say(f"写真 {len(files)} 枚 → {len(result)} グループ")
    return result
