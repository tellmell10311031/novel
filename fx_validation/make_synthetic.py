#!/usr/bin/env python3
"""動作確認用の小さな合成データ（5分足・JST）を作る。実データではない。

    python3 make_synthetic.py synthetic.csv

2日分（平日）× 各 30 本 = 60 本。乱数は固定シードなので毎回同じデータになる。
朝に下落・上昇を入れて RSI が 30 未満 / 70 超になるようにしてある。
"""

import random
import sys
from datetime import datetime, timedelta


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else "synthetic.csv"
    rnd = random.Random(20261221)
    rows = []
    price = 150.000
    # 2024-12-30(月) と 2025-01-06(月)：年ごとの内訳も確認できるよう年をまたぐ
    for day, drift in ((datetime(2024, 12, 30, 7, 0), -0.03), (datetime(2025, 1, 6, 7, 0), +0.03)):
        for k in range(30):
            t = day + timedelta(minutes=5 * k)
            d = drift if 4 <= k < 18 else (-drift * 0.6 if k >= 18 else 0.0)
            o = price
            c = round(o + d + rnd.uniform(-0.01, 0.01), 3)
            h = round(max(o, c) + rnd.uniform(0.0, 0.02), 3)
            l = round(min(o, c) - rnd.uniform(0.0, 0.02), 3)
            rows.append((t.isoformat(), o, h, l, c))
            price = c
    with open(out, "w", encoding="utf-8") as f:
        f.write("time,open,high,low,close\n")
        for t, o, h, l, c in rows:
            f.write(f"{t},{o:.3f},{h:.3f},{l:.3f},{c:.3f}\n")
    print(f"{out}: {len(rows)} 本")


if __name__ == "__main__":
    main()
