# -*- coding: utf-8 -*-
"""生成办公室 3D 细节贴图：音箱喇叭单元、天花板角落蛛网、显示器电源灯。

输出（都在 Assets/Art/Office3D/Textures/）：
  speaker_driver.png  圆形喇叭单元（256×256，不透明；给 MakeDiscQuad 用）
  cobweb_left.png     左上角蛛网（RGBA，透明底；锚点在左上角）
  cobweb_right.png    右上角蛛网（左上角蛛网的水平镜像）
  led_green.png       显示器电源灯的小绿点（16×16）
"""
import math
import os

import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
OUT_DIR = os.path.join(ROOT, "Assets", "Art", "Office3D", "Textures")


def make_speaker_driver(size=256):
    """一个俯视的圆形扬声器单元：外框 / 折环 / 纸盆 / 防尘帽。"""
    yy, xx = np.mgrid[0:size, 0:size].astype(np.float32)
    c = (size - 1) * 0.5
    dx = (xx - c) / c
    dy = (yy - c) / c
    r = np.sqrt(dx * dx + dy * dy)
    val = np.full((size, size), 0.045, np.float32)

    # 外框（r .90..1）和折环（r .78...90）
    rim = (r <= 1.0)
    val[rim] = 0.13
    frame = (r >= 0.90) & (r <= 1.0)
    val[frame] = 0.19 + 0.06 * np.cos((r[frame] - 0.95) * math.pi / 0.05 * 0.5)
    surround = (r >= 0.76) & (r < 0.90)
    val[surround] = 0.15 + 0.07 * np.sin((r[surround] - 0.76) / 0.14 * math.pi)

    # 纸盆（r .26..76）：同心折纹 + 从外到内渐暗
    cone = (r >= 0.26) & (r < 0.76)
    rr = r[cone]
    t = (rr - 0.26) / 0.50
    val[cone] = 0.15 + 0.10 * t + 0.035 * np.sin(t * math.pi * 9.0)

    # 防尘帽
    cap = r < 0.26
    val[cap] = 0.26 - 0.10 * (r[cap] / 0.26) ** 2

    # 左上打光的金属/纸盆高光
    hl = np.clip(-(dx + dy) * 0.707, 0.0, 1.0)
    val += 0.11 * hl * np.clip(1.0 - r, 0.0, 1.0) ** 0.5
    # 边界压暗一点，读得出同心结构
    for edge, width, dark in ((0.26, 0.012, 0.12), (0.76, 0.014, 0.10), (0.90, 0.012, 0.08)):
        band = np.abs(r - edge) < width
        val[band] -= dark * (1.0 - np.abs(r[band] - edge) / width)

    # 外框 8 颗螺丝
    for k in range(8):
        a = math.radians(k * 45.0 + 22.5)
        sx, sy = 0.955 * math.cos(a), 0.955 * math.sin(a)
        d = np.sqrt((dx - sx) ** 2 + (dy - sy) ** 2)
        val[d < 0.030] = 0.34

    val = np.clip(val, 0.0, 1.0)
    rgb = np.stack([val * 0.97, val * 0.95, val * 0.92], axis=-1)
    return Image.fromarray(np.uint8(rgb * 255.0 + 0.5), "RGB")


def make_cobweb(size=512, ss=3):
    """左上角蛛网：从角上放射的丝 + 带一点下垂的同心弧丝。"""
    w = size * ss
    base = (208, 212, 220)
    img = Image.new("RGBA", (w, w), base + (0,))
    d = ImageDraw.Draw(img)
    rng = np.random.default_rng(20261228)

    angles = [2.0, 13.0, 24.0, 35.5, 46.0, 57.0, 68.5, 79.0, 88.0]
    rays = []
    for a in angles:
        aa = math.radians(a + rng.uniform(-1.5, 1.5))
        length = w * (0.86 + rng.uniform(-0.04, 0.08))
        rays.append((aa, length))

    # 放射主丝
    for aa, length in rays:
        d.line([(0, 0), (math.cos(aa) * length, math.sin(aa) * length)],
               fill=base + (185,), width=int(2.4 * ss))

    # 同心弧：相邻两根放射丝之间拉一条稍向内垂的弧
    radii = [0.10, 0.19, 0.29, 0.39, 0.49, 0.59, 0.69, 0.79, 0.88]
    for ri, rf in enumerate(radii):
        for i in range(len(rays) - 1):
            # 留一些断口，别像规整的蜘蛛网图库
            if rng.random() < 0.16:
                continue
            r0 = w * rf * (1.0 + rng.uniform(-0.015, 0.015))
            a0 = rays[i][0]
            a1 = rays[i + 1][0]
            p0 = (math.cos(a0) * r0, math.sin(a0) * r0)
            p1 = (math.cos(a1) * r0, math.sin(a1) * r0)
            sag = 0.84 + rng.uniform(-0.03, 0.03)
            ctrl = ((p0[0] + p1[0]) * 0.5 * sag, (p0[1] + p1[1]) * 0.5 * sag)
            pts = []
            for k in range(15):
                t = k / 14.0
                x = (1 - t) ** 2 * p0[0] + 2 * (1 - t) * t * ctrl[0] + t * t * p1[0]
                y = (1 - t) ** 2 * p0[1] + 2 * (1 - t) * t * ctrl[1] + t * t * p1[1]
                pts.append((x, y))
            alpha = int(130 + rng.uniform(0, 55))
            d.line(pts, fill=base + (alpha,), width=int(2.0 * ss))

    # 几根零散垂丝
    for _ in range(5):
        a = math.radians(rng.uniform(10, 80))
        r0 = w * rng.uniform(0.25, 0.7)
        r1 = r0 + w * rng.uniform(0.04, 0.16)
        d.line([(math.cos(a) * r0, math.sin(a) * r0), (math.cos(a) * r1, math.sin(a) * r1)],
               fill=base + (110,), width=int(1.6 * ss))

    img = img.resize((size, size), Image.LANCZOS)
    return img


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    make_speaker_driver(256).save(os.path.join(OUT_DIR, "speaker_driver.png"))
    web = make_cobweb(512)
    web.save(os.path.join(OUT_DIR, "cobweb_left.png"))
    web.transpose(Image.FLIP_LEFT_RIGHT).save(os.path.join(OUT_DIR, "cobweb_right.png"))
    Image.new("RGB", (16, 16), (90, 255, 120)).save(os.path.join(OUT_DIR, "led_green.png"))
    print("wrote speaker_driver.png, cobweb_left.png, cobweb_right.png, led_green.png")


if __name__ == "__main__":
    main()
