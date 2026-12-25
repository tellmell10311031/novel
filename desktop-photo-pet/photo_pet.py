"""デスクトップを漂う写真アプリ(Windows 用)。

保存済みの写真からランダムに選び、小さな窓でデスクトップ上をゆっくり漂わせる。
似たカット(連写)は 1 グループ 1 枚扱いにして、同じような写真ばかり出ないようにする。
"""
from __future__ import annotations

import argparse
import math
import os
import random
import sys
import time
from concurrent.futures import Future, ThreadPoolExecutor
from pathlib import Path
from typing import List, Optional

from PIL import Image, ImageOps

import grouping

DEFAULT_FOLDER = Path.home() / "Documents" / "mitene-backup" / "mitene_photos"


def default_cache_path() -> Path:
    base = os.environ.get("LOCALAPPDATA") or str(Path.home() / ".cache")
    return Path(base) / "desktop-photo-pet" / "groups-cache.json"


def load_thumb(path: Path, size: int) -> Image.Image:
    with Image.open(path) as im:
        im.draft("RGB", (size * 2, size * 2))
        im = ImageOps.exif_transpose(im).convert("RGB")
        im.thumbnail((size, size), Image.LANCZOS)
        return im.copy()


class Picker:
    """グループから 1 枚ずつ選ぶ。グループ単位で一様に選ぶので、連写が多い場面ほど出やすい、ということがない。"""

    def __init__(self, groups: List[List[Path]]):
        self.groups = groups
        self.bad: set = set()

    def pick(self, exclude: set):
        n = len(self.groups)
        for _ in range(200):
            gid = random.randrange(n)
            if gid in exclude:
                continue
            members = [p for p in self.groups[gid] if p not in self.bad]
            if members:
                return gid, random.choice(members)
        gid = random.randrange(n)
        return gid, random.choice(self.groups[gid])


def run_app(groups: List[List[Path]], count: int, interval: float, size: int, speed: float) -> None:
    import tkinter as tk
    from PIL import ImageTk

    try:  # 高解像度ディスプレイでぼやけないように
        import ctypes

        ctypes.windll.shcore.SetProcessDpiAwareness(1)
    except Exception:
        pass

    root = tk.Tk()
    root.withdraw()
    sw, sh = root.winfo_screenwidth(), root.winfo_screenheight()
    picker = Picker(groups)
    pool = ThreadPoolExecutor(max_workers=2)
    slots: List["Slot"] = []

    class Slot:
        def __init__(self, index: int):
            self.index = index
            self.top = tk.Toplevel(root)
            self.top.withdraw()
            self.top.overrideredirect(True)
            self.top.attributes("-topmost", True)
            self.label = tk.Label(self.top, bd=0, highlightthickness=3, highlightbackground="white", bg="black", cursor="hand2")
            self.label.pack()
            self.label.bind("<Button-1>", lambda _e: self.swap())
            self.label.bind("<Button-3>", self.menu)
            self.photo = None
            self.gid: Optional[int] = None
            self.future: Optional[Future] = None
            self.pending_gid: Optional[int] = None
            self.w = self.h = size
            self.x = random.uniform(0, max(1, sw - size))
            self.y = random.uniform(0, max(1, sh - size))
            ang = random.uniform(0, 2 * math.pi)
            v = speed * random.uniform(0.6, 1.4)
            self.vx, self.vy = math.cos(ang) * v, math.sin(ang) * v
            # 30 秒ごとの入れ替えが一斉に起きないよう、開始をずらす
            self.next_swap = time.time() + interval * (index + 1) / count
            self.shown = False
            self.swap()

        def menu(self, event):
            m = tk.Menu(self.top, tearoff=0)
            m.add_command(label="この写真を入れ替える", command=self.swap)
            m.add_command(label="すべて入れ替える", command=lambda: [s.swap() for s in slots])
            m.add_separator()
            m.add_command(label="終了", command=root.destroy)
            m.tk_popup(event.x_root, event.y_root)

        def swap(self):
            if self.future is not None:
                return  # 読み込み中
            exclude = {s.gid for s in slots if s is not self and s.gid is not None}
            exclude |= {s.pending_gid for s in slots if s.pending_gid is not None}
            gid, path = picker.pick(exclude)
            self.pending_gid = gid
            self.pending_path = path
            self.future = pool.submit(load_thumb, path, size)
            self.next_swap = time.time() + interval

        def poll(self):
            if self.future is None or not self.future.done():
                return
            fut, self.future = self.future, None
            try:
                img = fut.result()
            except Exception:
                picker.bad.add(self.pending_path)  # 壊れた写真は以後選ばない
                self.pending_gid = None
                self.swap()
                return
            self.photo = ImageTk.PhotoImage(img)
            self.label.configure(image=self.photo)
            self.gid, self.pending_gid = self.pending_gid, None
            self.top.update_idletasks()
            self.w, self.h = self.top.winfo_reqwidth(), self.top.winfo_reqheight()
            if not self.shown:
                self.shown = True
                self.top.deiconify()
            self.place()

        def place(self):
            self.top.geometry(f"{self.w}x{self.h}+{int(self.x)}+{int(self.y)}")

        def move(self, dt: float):
            self.x += self.vx * dt
            self.y += self.vy * dt
            if self.x < 0 or self.x > sw - self.w:
                self.vx = -self.vx
                self.x = min(max(self.x, 0), max(0, sw - self.w))
            if self.y < 0 or self.y > sh - self.h:
                self.vy = -self.vy
                self.y = min(max(self.y, 0), max(0, sh - self.h))
            if self.shown:
                self.place()

    for i in range(count):
        slots.append(Slot(i))

    last = time.time()

    def tick():
        nonlocal last
        now = time.time()
        dt = min(now - last, 0.2)
        last = now
        for s in slots:
            s.poll()
            s.move(dt)
            if now >= s.next_swap:
                s.swap()
        root.after(33, tick)

    root.after(33, tick)
    root.mainloop()
    pool.shutdown(wait=False, cancel_futures=True)


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description="デスクトップを漂う写真アプリ")
    ap.add_argument("--folder", type=Path, default=DEFAULT_FOLDER, help="写真フォルダ(撮影月フォルダを含む親)")
    ap.add_argument("--count", type=int, default=5, help="同時に表示する枚数(既定 5)")
    ap.add_argument("--interval", type=float, default=30, help="入れ替え間隔の秒数(既定 30)")
    ap.add_argument("--size", type=int, default=240, help="写真の長辺ピクセル(既定 240)")
    ap.add_argument("--speed", type=float, default=25, help="漂う速さ ピクセル/秒(既定 25)")
    ap.add_argument("--threshold", type=int, default=5, help="似ている判定の厳しさ 0〜7。大きいほど広くまとめる(既定 5)")
    ap.add_argument("--rebuild-cache", action="store_true", help="キャッシュを捨ててグループ化をやり直す")
    ap.add_argument("--cache", type=Path, default=None, help="キャッシュファイルの場所")
    args = ap.parse_args(argv)

    if not args.folder.is_dir():
        print(f"写真フォルダが見つかりません: {args.folder}\n--folder で場所を指定してください。")
        return 1
    groups = grouping.load_groups(
        args.folder,
        args.cache or default_cache_path(),
        threshold=args.threshold,
        rebuild=args.rebuild_cache,
        progress=print,
    )
    if not groups:
        print("写真が 1 枚も見つかりませんでした。")
        return 1
    run_app(groups, max(1, args.count), max(1.0, args.interval), max(60, args.size), args.speed)
    return 0


if __name__ == "__main__":
    sys.exit(main())
