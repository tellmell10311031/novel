"""backtest_morning_rsi.py の単体テスト（標準ライブラリの unittest のみ）。

    cd fx_validation && python3 -m unittest -v test_backtest
"""

import argparse
import unittest
from datetime import datetime, timedelta

import backtest_morning_rsi as bt


def opts(**kw):
    ns = argparse.Namespace(
        session_end_inclusive=False, max_hold_minutes=120, hold_count="time",
        time_exit_check_hl="yes", fill="level", spread_per="roundtrip",
        win_basis="net", year_basis="entry", reentry_on_exit_bar=False,
        open_at_end="drop", rsi_flat_value=50.0)
    for k, v in kw.items():
        setattr(ns, k, v)
    return ns


def bar(t, o, h, l, c):
    return {"time": t, "open": o, "high": h, "low": l, "close": c}


def falling_bars(start, n=15, p0=150.0, step=0.02):
    """n 本連続で下落 → 15 本目で RSI=0（買いシグナル）。"""
    out, p = [], p0
    for k in range(n):
        c = round(p - step, 3)
        out.append(bar(start + timedelta(minutes=5 * k), p, p, c, c))
        p = c
    return out


class RsiTest(unittest.TestCase):
    def test_reference_values(self):
        # 手計算しやすい値で確認する
        closes = [1, 2, 1, 2, 1, 2, 1, 2, 1, 2, 1, 2, 1, 2, 1, 3]
        r = bt.wilder_rsi(closes)
        self.assertIsNone(r[13])
        # 最初の 14 個の値幅: +1 が 7 回, -1 が 7 回 → 平均 0.5 / 0.5 → RSI 50
        self.assertAlmostEqual(r[14], 50.0)
        # 次の値幅 +2: avg_g = (0.5*13+2)/14, avg_l = 0.5*13/14
        ag, al = (0.5 * 13 + 2) / 14, 0.5 * 13 / 14
        self.assertAlmostEqual(r[15], 100 - 100 / (1 + ag / al))

    def test_all_up_and_flat(self):
        self.assertEqual(bt.wilder_rsi(list(range(20)))[14], 100.0)
        self.assertEqual(bt.wilder_rsi([1.0] * 20)[14], 50.0)


class TradeTest(unittest.TestCase):
    MON = datetime(2025, 1, 6, 8, 0)  # 月曜 8:00 JST

    def test_take_profit_and_pnl(self):
        bars = falling_bars(self.MON - timedelta(minutes=5 * 14))  # 最後の足が 8:00
        e = bars[-1]["close"]
        bars.append(bar(self.MON + timedelta(minutes=5), e, e + 0.11, e - 0.05, e + 0.08))
        trades, _ = bt.run_backtest(bars, opts())
        self.assertEqual(len(trades), 1)
        t = trades[0]
        self.assertEqual((t["side"], t["reason"]), ("buy", "tp"))
        self.assertAlmostEqual(t["pnl"], 0.10 * 7000 - 14)

    def test_both_touched_stop_loss_wins(self):
        bars = falling_bars(self.MON - timedelta(minutes=5 * 14))
        e = bars[-1]["close"]
        bars.append(bar(self.MON + timedelta(minutes=5), e, e + 0.2, e - 0.2, e))
        t = bt.run_backtest(bars, opts())[0][0]
        self.assertEqual(t["reason"], "sl")
        self.assertAlmostEqual(t["pnl"], -0.10 * 7000 - 14)

    def test_entry_window(self):
        # 7:55 と 12:00 ではエントリーしない、土曜もしない
        for start in (datetime(2025, 1, 6, 7, 55), datetime(2025, 1, 6, 12, 0),
                      datetime(2025, 1, 4, 9, 0)):
            bars = falling_bars(start - timedelta(minutes=5 * 14))
            self.assertEqual(bt.run_backtest(bars, opts(open_at_end="close"))[0], [], start)
        bars = falling_bars(datetime(2025, 1, 6, 12, 0) - timedelta(minutes=5 * 14))
        self.assertEqual(len(bt.run_backtest(bars, opts(session_end_inclusive=True,
                                                        open_at_end="close"))[0]), 1)

    def test_time_exit_after_two_hours(self):
        bars = falling_bars(self.MON - timedelta(minutes=5 * 14))
        e = bars[-1]["close"]
        for k in range(1, 30):  # 値動きなし（利確・損切りに触れない）
            bars.append(bar(self.MON + timedelta(minutes=5 * k), e, e + 0.01, e - 0.01, e + 0.01))
        trades, _ = bt.run_backtest(bars, opts())
        # 2 時間後の 10:00 の足の終値で決済。保有中は再エントリーしない
        t = trades[0]
        self.assertEqual((t["reason"], t["exit_time"], t["bars_held"]),
                         ("time", self.MON + timedelta(hours=2), 24))
        self.assertAlmostEqual(t["pnl"], 0.01 * 7000 - 14)

    def test_single_position(self):
        # 下落が続いて RSI<30 が続いても、決済まで新規エントリーしない
        bars = falling_bars(self.MON - timedelta(minutes=5 * 14), n=19, step=0.02)
        trades, still_open = bt.run_backtest(bars, opts())
        self.assertEqual(len(trades), 0)
        self.assertIsNotNone(still_open)
        bars = falling_bars(self.MON - timedelta(minutes=5 * 14), n=21, step=0.02)
        trades, _ = bt.run_backtest(bars, opts())
        self.assertEqual(len(trades), 1)
        self.assertEqual(trades[0]["reason"], "sl")
        self.assertEqual(trades[0]["bars_held"], 5)


if __name__ == "__main__":
    unittest.main()
