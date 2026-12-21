#!/usr/bin/env python3
"""朝RSI逆張り手法のバックテスト（照合用の独立実装）。

使い方:
    python3 backtest_morning_rsi.py data.csv
    python3 backtest_morning_rsi.py data.csv --trades-csv trades.csv   # 取引明細も出力

入力 CSV の列: time,open,high,low,close
  time は ISO 形式。タイムゾーンなしなら JST とみなし、オフセット付きなら JST に変換する。
  5分足のドル円を想定。各行の time はそのバーのラベル（通常は始値時刻）。

仕様で曖昧な点はコマンドライン引数で切り替えられる。既定値と選択肢は README.md を参照。
標準ライブラリのみで動く（Python 3.9 以降）。
"""

import argparse
import csv
import json
import sys
from datetime import datetime, timedelta, timezone

JST = timezone(timedelta(hours=9))

RSI_PERIOD = 14
TP_SL = 0.10          # 利確・損切り幅（円）= 10銭
UNITS = 7000          # 通貨数
SPREAD_COST = 14.0    # 1回あたりのスプレッドコスト（円）
SESSION_START = 8 * 60   # 8:00（分）
SESSION_END = 12 * 60    # 12:00（分）
EPS = 1e-9               # 浮動小数点誤差の許容（「水準ちょうど」に触れた場合を触れたとみなす）


# ---------------------------------------------------------------- 入力

def parse_time(s):
    t = datetime.fromisoformat(s.strip())
    if t.tzinfo is not None:
        t = t.astimezone(JST).replace(tzinfo=None)
    return t


def load_bars(path):
    bars = []
    with open(path, newline="", encoding="utf-8-sig") as f:
        reader = csv.DictReader(f)
        need = {"time", "open", "high", "low", "close"}
        cols = {c.strip().lower() for c in (reader.fieldnames or [])}
        if not need <= cols:
            raise SystemExit(f"CSV の列が足りません: 必要={sorted(need)} 実際={reader.fieldnames}")
        for n, row in enumerate(reader, start=2):
            row = {k.strip().lower(): v for k, v in row.items()}
            try:
                bars.append({
                    "time": parse_time(row["time"]),
                    "open": float(row["open"]),
                    "high": float(row["high"]),
                    "low": float(row["low"]),
                    "close": float(row["close"]),
                })
            except (ValueError, TypeError) as e:
                raise SystemExit(f"{path}:{n} 行目を読めません: {e}")
    for i in range(1, len(bars)):
        if bars[i]["time"] <= bars[i - 1]["time"]:
            raise SystemExit(f"time が昇順でないか重複しています: {bars[i - 1]['time']} → {bars[i]['time']}")
    return bars


# ---------------------------------------------------------------- RSI

def wilder_rsi(closes, period=RSI_PERIOD, flat_value=50.0):
    """Wilder の RSI。最初の period 個の値幅（= period+1 本の終値）の単純平均で初期化する。

    戻り値は closes と同じ長さのリスト。計算できないバーは None。
    最初に値が入るのは index = period（15本目）。
    """
    n = len(closes)
    rsi = [None] * n
    if n <= period:
        return rsi
    gains = losses = 0.0
    for i in range(1, period + 1):
        d = closes[i] - closes[i - 1]
        gains += max(d, 0.0)
        losses += max(-d, 0.0)
    avg_g, avg_l = gains / period, losses / period
    rsi[period] = _rsi_value(avg_g, avg_l, flat_value)
    for i in range(period + 1, n):
        d = closes[i] - closes[i - 1]
        avg_g = (avg_g * (period - 1) + max(d, 0.0)) / period
        avg_l = (avg_l * (period - 1) + max(-d, 0.0)) / period
        rsi[i] = _rsi_value(avg_g, avg_l, flat_value)
    return rsi


def _rsi_value(avg_g, avg_l, flat_value):
    if avg_l == 0.0:
        return flat_value if avg_g == 0.0 else 100.0
    return 100.0 - 100.0 / (1.0 + avg_g / avg_l)


# ---------------------------------------------------------------- 売買

def in_session(t, end_inclusive):
    if t.weekday() >= 5:          # 土日（JST）は除外
        return False
    m = t.hour * 60 + t.minute
    if m < SESSION_START:
        return False
    return m <= SESSION_END if end_inclusive else m < SESSION_END


def check_tp_sl(bar, side, tp, sl, fill):
    """そのバーで利確・損切りに触れたか。両方なら損切り優先。

    戻り値: (理由, 決済価格) または None
    fill="level": 指値・逆指値の価格ちょうどで約定
    fill="open" : 始値が既に水準を越えていれば始値で約定（窓開け考慮）
    """
    o, h, l = bar["open"], bar["high"], bar["low"]
    if side == "buy":
        hit_sl, hit_tp = l <= sl + EPS, h >= tp - EPS
        if hit_sl:
            return "sl", (min(o, sl) if fill == "open" else sl)
        if hit_tp:
            return "tp", (max(o, tp) if fill == "open" else tp)
    else:
        hit_sl, hit_tp = h >= sl - EPS, l <= tp + EPS
        if hit_sl:
            return "sl", (max(o, sl) if fill == "open" else sl)
        if hit_tp:
            return "tp", (min(o, tp) if fill == "open" else tp)
    return None


def run_backtest(bars, opt):
    rsi = wilder_rsi([b["close"] for b in bars], flat_value=opt.rsi_flat_value)
    hold = timedelta(minutes=opt.max_hold_minutes)
    hold_bars = opt.max_hold_minutes // 5
    trades = []
    pos = None
    open_at_end = None

    for i, bar in enumerate(bars):
        exited_this_bar = False
        if pos is not None and i > pos["i"]:
            if opt.hold_count == "time":
                time_up = bar["time"] >= pos["time"] + hold
            else:
                time_up = i - pos["i"] >= hold_bars
            res = None
            if not (time_up and opt.time_exit_check_hl == "no"):
                res = check_tp_sl(bar, pos["side"], pos["tp"], pos["sl"], opt.fill)
            if res is None and time_up:
                res = ("time", bar["close"])
            if res is not None:
                trades.append(_close(pos, bar, i, res, opt))
                pos = None
                exited_this_bar = True

        if pos is None and not (exited_this_bar and not opt.reentry_on_exit_bar):
            r = rsi[i]
            if r is not None and in_session(bar["time"], opt.session_end_inclusive):
                side = "buy" if r < 30 else "sell" if r > 70 else None
                if side:
                    e = bar["close"]
                    d = TP_SL if side == "buy" else -TP_SL
                    pos = {"i": i, "time": bar["time"], "side": side, "entry": e,
                           "tp": e + d, "sl": e - d, "rsi": r}

    if pos is not None:
        if opt.open_at_end == "close":
            last = bars[-1]
            trades.append(_close(pos, last, len(bars) - 1, ("end", last["close"]), opt))
        else:
            open_at_end = {"entry_time": pos["time"].isoformat(), "side": pos["side"],
                           "entry": pos["entry"]}
    return trades, open_at_end


def _close(pos, bar, i, res, opt):
    reason, price = res
    sign = 1 if pos["side"] == "buy" else -1
    gross = (price - pos["entry"]) * sign * UNITS
    cost = SPREAD_COST * (2 if opt.spread_per == "side" else 1)
    return {
        "entry_time": pos["time"], "exit_time": bar["time"], "side": pos["side"],
        "entry_rsi": pos["rsi"], "entry": pos["entry"], "exit": price, "reason": reason,
        "bars_held": i - pos["i"], "gross": gross, "pnl": gross - cost,
    }


# ---------------------------------------------------------------- 集計

def summarize(trades, opt):
    def stats(ts):
        n = len(ts)
        key = "pnl" if opt.win_basis == "net" else "gross"
        wins = sum(1 for t in ts if t[key] > 0)
        total = sum(t["pnl"] for t in ts)
        return {
            "trades": n,
            "win_rate": wins / n if n else None,
            "avg_pnl_yen": total / n if n else None,
            "total_pnl_yen": total,
        }

    by_year = {}
    for t in trades:
        y = (t["entry_time"] if opt.year_basis == "entry" else t["exit_time"]).year
        by_year.setdefault(y, []).append(t)
    out = stats(trades)
    out["by_year"] = {}
    for y in sorted(by_year):
        s = stats(by_year[y])
        out["by_year"][str(y)] = {k: s[k] for k in ("trades", "win_rate", "avg_pnl_yen", "total_pnl_yen")}
    out["exit_reasons"] = {r: sum(1 for t in trades if t["reason"] == r)
                           for r in ("tp", "sl", "time", "end")}
    out["by_side"] = {s: stats([t for t in trades if t["side"] == s]) for s in ("buy", "sell")}
    return out


def write_trades_csv(path, trades):
    cols = ["entry_time", "exit_time", "side", "entry_rsi", "entry", "exit",
            "reason", "bars_held", "gross", "pnl"]
    with open(path, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(cols)
        for t in trades:
            w.writerow([t["entry_time"].isoformat(), t["exit_time"].isoformat(), t["side"],
                        f"{t['entry_rsi']:.6f}", f"{t['entry']:.5f}", f"{t['exit']:.5f}",
                        t["reason"], t["bars_held"], f"{t['gross']:.4f}", f"{t['pnl']:.4f}"])


def main(argv=None):
    p = argparse.ArgumentParser(description="朝RSI逆張り手法のバックテスト（照合用）")
    p.add_argument("csv", help="入力 CSV（time,open,high,low,close。JST の5分足）")
    p.add_argument("--trades-csv", help="取引明細を CSV で書き出すパス（照合用）")
    g = p.add_argument_group("仕様で曖昧な点の切り替え（既定値は README.md の A 案）")
    g.add_argument("--session-end-inclusive", action="store_true",
                   help="12:00 ちょうどのバーもエントリー対象にする（既定: 8:00 <= time < 12:00）")
    g.add_argument("--max-hold-minutes", type=int, default=120,
                   help="最大保有時間（分）。既定 120")
    g.add_argument("--hold-count", choices=["time", "bars"], default="time",
                   help="time: time >= エントリー足+保有時間 の最初のバーで時間決済 / "
                        "bars: エントリー足から N 本後（N=保有時間/5）で時間決済。既定 time")
    g.add_argument("--time-exit-check-hl", choices=["yes", "no"], default="yes",
                   help="時間決済のバーでも先に利確・損切りを判定するか。既定 yes")
    g.add_argument("--fill", choices=["level", "open"], default="level",
                   help="利確・損切りの約定価格。level: 水準ちょうど / open: 窓開けなら始値。既定 level")
    g.add_argument("--spread-per", choices=["roundtrip", "side"], default="roundtrip",
                   help="14円を 1往復ごと(roundtrip) か 片道ごと(side=往復28円) に引く。既定 roundtrip")
    g.add_argument("--win-basis", choices=["net", "gross"], default="net",
                   help="勝ちの判定をコスト控除後(net)か控除前(gross)の損益 > 0 で行う。既定 net")
    g.add_argument("--year-basis", choices=["entry", "exit"], default="entry",
                   help="年ごとの内訳をエントリー日時・決済日時のどちらの年で分けるか。既定 entry")
    g.add_argument("--reentry-on-exit-bar", action="store_true",
                   help="決済したバーの終値で新規エントリーを許す（既定: 次のバーから）")
    g.add_argument("--open-at-end", choices=["drop", "close"], default="drop",
                   help="データ末尾で未決済の建玉。drop: 集計から除外 / close: 最終終値で決済。既定 drop")
    g.add_argument("--rsi-flat-value", type=float, default=50.0,
                   help="平均上昇幅・平均下落幅がともに 0 のときの RSI。既定 50")
    opt = p.parse_args(argv)

    bars = load_bars(opt.csv)
    trades, open_at_end = run_backtest(bars, opt)
    result = summarize(trades, opt)
    result["open_position_at_end"] = open_at_end
    result["data"] = {
        "bars": len(bars),
        "first": bars[0]["time"].isoformat() if bars else None,
        "last": bars[-1]["time"].isoformat() if bars else None,
    }
    result["options"] = {k: v for k, v in vars(opt).items() if k not in ("csv", "trades_csv")}
    if opt.trades_csv:
        write_trades_csv(opt.trades_csv, trades)
    json.dump(result, sys.stdout, ensure_ascii=False, indent=2)
    sys.stdout.write("\n")


if __name__ == "__main__":
    main()
