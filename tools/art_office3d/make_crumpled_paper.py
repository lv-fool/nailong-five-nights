# -*- coding: utf-8 -*-
"""生成办公室桌上「纸团」的贴图 paper_ball.png。

原来的 paper_ball.png 只是一层几乎均匀的浅色噪点，贴在光滑球上看着就是个白球。
这里用 Voronoi 折面画揉皱的纸：每个多边形小块一个略有不同的明暗/坡度，
块与块之间压一道折痕，再加一点纸纤维噪点。

只覆盖 Assets/Art/Office3D/Textures/paper_ball.png（被 Mat_paper_ball 引用）。
"""
import os

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
OUT = os.path.join(ROOT, "Assets", "Art", "Office3D", "Textures", "paper_ball.png")

SIZE = 512
CELLS = 42
SEED = 20261228


def main():
    rng = np.random.default_rng(SEED)
    sites = rng.random((CELLS, 2)).astype(np.float32)
    gain = rng.uniform(0.84, 1.06, CELLS).astype(np.float32)
    slope_x = rng.uniform(-1.0, 1.0, CELLS).astype(np.float32)
    slope_y = rng.uniform(-1.0, 1.0, CELLS).astype(np.float32)

    ys, xs = np.mgrid[0:SIZE, 0:SIZE].astype(np.float32)
    px = (xs + 0.5) / SIZE
    py = (ys + 0.5) / SIZE

    d1 = np.full((SIZE, SIZE), np.inf, np.float32)
    d2 = np.full((SIZE, SIZE), np.inf, np.float32)
    owner = np.zeros((SIZE, SIZE), np.int32)
    for k in range(CELLS):
        dx = px - sites[k, 0]
        dy = py - sites[k, 1]
        dd = dx * dx + dy * dy
        closer = dd < d1
        d2 = np.where(closer, d1, np.minimum(d2, dd))
        owner = np.where(closer, k, owner)
        d1 = np.where(closer, dd, d1)

    # 到最近两个站点边界的距离（近似）→ 折痕
    edge = np.sqrt(d2) - np.sqrt(d1)
    crease = np.clip(1.0 - edge / 0.010, 0.0, 1.0)
    crease = crease * crease * (3.0 - 2.0 * crease)   # smoothstep

    dx = px - sites[owner, 0]
    dy = py - sites[owner, 1]
    shade = gain[owner] + 0.85 * (slope_x[owner] * dx + slope_y[owner] * dy)
    shade = shade * (1.0 - 0.30 * crease)

    # 折痕旁的一点高光（纸被折出来的棱）
    ridge = np.exp(-((edge - 0.022) / 0.006) ** 2)
    shade = shade + 0.045 * ridge

    # 纸纤维 / 颗粒
    fine = rng.normal(0.0, 0.012, (SIZE, SIZE)).astype(np.float32)
    # 低频脏污：把 32×32 的随机场放大插值
    low = rng.normal(0.0, 1.0, (32, 32)).astype(np.float32)
    low_img = Image.fromarray(np.uint8(np.clip(low * 24 + 128, 0, 255)), "L").resize(
        (SIZE, SIZE), Image.BICUBIC)
    mott = (np.asarray(low_img, np.float32) - 128.0) / 128.0
    shade = shade + fine + 0.025 * mott

    paper = np.array([0.84, 0.82, 0.785], np.float32)
    rgb = np.clip(shade[..., None] * paper[None, None, :], 0.0, 1.0)
    Image.fromarray(np.uint8(rgb * 255.0 + 0.5), "RGB").save(OUT)
    print("wrote", OUT, "mean", float(rgb.mean()), "min", float(rgb.min()), "max", float(rgb.max()))


if __name__ == "__main__":
    main()
