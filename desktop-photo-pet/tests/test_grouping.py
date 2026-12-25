import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))

from PIL import Image, ImageDraw

import grouping


def make(path: Path, seed: int, noise: int = 0):
    im = Image.new("RGB", (160, 120), (255, 255, 255))
    d = ImageDraw.Draw(im)
    for i in range(6):  # seed ごとに違う図形配置
        x = (seed * 37 + i * 53) % 130
        y = (seed * 71 + i * 29) % 90
        c = ((seed * 50 + i * 40) % 256, (i * 90) % 256, (seed * 20) % 256)
        d.rectangle([x, y, x + 25, y + 25], fill=c)
    if noise:
        d.point((3, 3), fill=(noise, noise, noise))
    path.parent.mkdir(parents=True, exist_ok=True)
    im.save(path, "JPEG")


class GroupingTest(unittest.TestCase):
    def test_burst_grouped_and_cache_reused(self):
        with tempfile.TemporaryDirectory() as t:
            root = Path(t) / "photos"
            make(root / "2020-01" / "a1.jpg", 1)
            make(root / "2020-01" / "a2.jpg", 1, noise=5)  # 連写(ほぼ同じ)
            make(root / "2020-02" / "b.jpg", 7)
            make(root / "2020-02" / "c.jpg", 13)
            cache = Path(t) / "cache" / "c.json"
            groups = grouping.load_groups(root, cache, threshold=5)
            names = sorted(sorted(p.name for p in g) for g in groups)
            self.assertIn(["a1.jpg", "a2.jpg"], names)
            self.assertEqual(len(groups), 3)
            self.assertTrue(cache.exists())
            msgs = []
            groups2 = grouping.load_groups(root, cache, threshold=5, progress=msgs.append)
            self.assertEqual(groups, groups2)
            self.assertTrue(any("キャッシュ" in m for m in msgs))

    def test_group_hashes(self):
        g = grouping.group_hashes([("a", 0), ("b", 0b111), ("c", (1 << 64) - 1), ("d", None)], 5)
        self.assertEqual(sorted(map(tuple, g)), [("a", "b"), ("c",), ("d",)])


if __name__ == "__main__":
    unittest.main()
