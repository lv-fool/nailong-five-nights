# -*- coding: utf-8 -*-
"""为「办公室 3D 场景」烘焙专用贴图。

并不重新生成纹理：把 tools/handpainted/ 下的原手绘贴图 + gen_placeholder_art.py
里原来的 TINT / tile 原样烘进每张材质贴图里，这样 ProBuilder 场景直接用
Unlit/Texture 贴上去，颜色/平铺节奏和原来程序渲染的办公室一致。

也不是简单相乘：原来地板/天花板/墙/桌子每面都有各自的平铺频率与冷灰色调，
乘进去后再让 Unity 用 UV 平铺一次就会叠两层。这里在烘焙时按「每米周期」采样，
把壁纸、棋盘地砖、墙脚墙裙（0.62m 高）直接烘进一张「整面墙」的大贴图里。

输出：Assets/Art/Office3D/Textures/*.png（不覆盖 tools/handpainted 原图）。
"""
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, os.path.join(ROOT, "tools"))
sys.path.insert(0, os.path.join(ROOT, "tools", "art_office3d"))
import gen_placeholder_art as G  # noqa: E402
import office3d_spec as S  # noqa: E402

TEX_DIR = os.path.join(ROOT, "tools", "handpainted")
OUT_DIR = os.path.join(ROOT, "Assets", "Art", "Office3D", "Textures")


def load(name):
    im = Image.open(os.path.join(TEX_DIR, name + ".png")).convert("RGB")
    return np.asarray(im, np.float32) / 255.0


def sample(tex, u, v):
    """u/v 单位=米，交给 gen_placeholder_art 自己的 texel（平铺 + v 朝下）。"""
    return G.texel(tex, np.asarray(u, np.float32), np.asarray(v, np.float32))


def bake_cell(tex, tint, width_m, height_m, px_u, px_v, u0=0.0, v0=0.0):
    """在一张 (height_px, width_px) 图上，按世界坐标 u∈[u0,u0+width_m], v∈[v0,v0+height_m] 采样。
    像素 (r,c) 对应 u = u0 + c/pw*width_m · v_top = v0 + height_m - r/ph*height_m。"""
    h, w = px_v, px_u
    us = (np.arange(w, dtype=np.float32) + 0.5) / w
    vs = (np.arange(h, dtype=np.float32) + 0.5) / h
    u = (u0 + us * width_m)[None, :]
    v = (v0 + (1.0 - vs) * height_m)[:, None]
    col = sample(tex, u, v) * np.asarray(tint, np.float32)
    # 轻微脏污：原来 surface() 带的 grime（用同一个种子场，幅度同原值）
    return col


def to_image(arr):
    return Image.fromarray((np.clip(arr, 0.0, 1.0) * 255.0 + 0.5).astype(np.uint8), "RGB")


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    wall = load("wall")
    floor = load("floor")
    concrete = load("concrete")
    metal = load("metal")
    paper = load("paper")

    # 鸿蒙一下原来的色调（gen_placeholder_art 的同名常量，别自己调）
    WALL_TINT = G.WALL_TINT
    FLOOR_TINT = G.FLOOR_TINT
    CEIL_TINT = G.CEIL_TINT
    DESK_TINT = G.DESK_TINT
    DESK_TOP_TINT = G.DESK_TOP_TINT
    MONITOR_TINT = G.MONITOR_TINT
    CABINET_TINT = G.CABINET_TINT
    BAND_TINT = G.BAND_TINT
    FRAME_TINT = G.FRAME_TINT
    CORR_TINT = G.CORR_TINT

    # ---------------- 房间内壁：一整张 880×500 的墙纸贴图（2m 平铺周期）
    # 墙体内部 5.2m×2.6m 的地面按 0.65m 平铺的棋盘/壁纸直接铺满所有内壁
    # ——使用「世界平面坐标」的平铺：x/z 坐标除周期。
    #   前墙(x,z=3)：u=x, v=y；侧墙：u=z, v=y。
    # 拱门洞的位置不作布尔，用门框/门板遮住。

    def wall_panel(texkey, tint, width_m, height_m, tile_u, u_start=0.0, v_start=0.0):
        """整面内壁：平铺频率 1/tile（原来 surface 的 tile 就是米/周期）。"""
        pw = int(round(width_m / S.WALL_TEX_PER_M))
        ph = int(round(height_m / S.WALL_TEX_PER_M))
        us = (np.arange(pw, dtype=np.float32) + 0.5) / pw
        vs = (np.arange(ph, dtype=np.float32) + 0.5) / ph
        u = (u_start + us * width_m)[None, :]
        v = (v_start + (1.0 - vs) * height_m)[:, None]
        # surface(): texel(tex, u/tile, v/tile) · tint
        col = sample(texkey, u / tile_u, v / tile_u) * np.asarray(tint, np.float32)
        return col

    # 墙（含墙脚墙裙 0.62m）：一张 400×200 的小图，Unity 里靠 UV 缩放重复即可。
    W, H = 400, 200
    # 以 1 个 2m 周期宽、2.6m 高为一张（u 0..2m, v 0..2.6m）
    wall_arr = np.zeros((H, W, 3), np.float32)
    us = (np.arange(W, dtype=np.float32) + 0.5) / W * 2.0
    vs_top = (1.0 - (np.arange(H, dtype=np.float32) + 0.5) / H) * 2.6  # v=0 底
    uu = us[None, :]
    vv = vs_top[:, None]
    wall_arr[:] = sample(wall, uu / 2.0, vv / 2.0) * WALL_TINT
    band_mask = vv < G.BAND_H
    band = sample(floor, uu / 0.30, vv / 0.30) * BAND_TINT
    wall_arr = np.where(band_mask[..., None], band, wall_arr)
    to_image(wall_arr).save(os.path.join(OUT_DIR, "wall.png"))
    print("wall.png", wall_arr.shape)

    # 地板：黑白棋盘砖原图按 0.80m 周期平铺，色调 FLOOR_TINT（每张 = 1 个周期 0.8m）
    f_n = 256
    us = (np.arange(f_n, dtype=np.float32) + 0.5) / f_n
    gg, hh = np.meshgrid(us, us)
    floor_one = sample(floor, gg, hh) * FLOOR_TINT
    # 整张地板 5.2×7.6 用精确经纬坐标烘？——棋盘在平铺 UV 里直接重复即可，单张=1 周期。
    to_image(floor_one).save(os.path.join(OUT_DIR, "floor.png"))
    print("floor.png", floor_one.shape)

    # 天花板：concrete + CEIL_TINT，1 张=2.4m 周期
    c_n = 256
    us = (np.arange(c_n, dtype=np.float32) + 0.5) / c_n
    gg, hh = np.meshgrid(us, us)
    ceil_one = sample(concrete, gg, hh) * CEIL_TINT
    to_image(ceil_one).save(os.path.join(OUT_DIR, "ceiling.png"))
    print("ceiling.png", ceil_one.shape)

    # 桌子侧面（concrete + DESK_TINT，1.4m 周期）、桌面（concrete + DESK_TOP_TINT，1.1m 周期）
    desk_side = sample(concrete, gg, hh) * DESK_TINT
    to_image(desk_side).save(os.path.join(OUT_DIR, "desk_side.png"))
    top_n = 256
    us2 = (np.arange(top_n, dtype=np.float32) + 0.5) / top_n
    gt, ht = np.meshgrid(us2, us2)
    desk_top = sample(concrete, gt, ht) * DESK_TOP_TINT
    to_image(desk_top).save(os.path.join(OUT_DIR, "desk_top.png"))

    # 金属设备（metal + MONITOR_TINT 1 张）与机柜（metal + CABINET_TINT）
    m_n = 256
    us = (np.arange(m_n, dtype=np.float32) + 0.5) / m_n
    gmg, hm = np.meshgrid(us, us)
    to_image(sample(metal, gmg, hm) * MONITOR_TINT).save(os.path.join(OUT_DIR, "metal_monitor.png"))
    to_image(sample(metal, gmg, hm) * CABINET_TINT).save(os.path.join(OUT_DIR, "metal_cabinet.png"))
    # 门框/门板：metal + FRAME_TINT（原门框用 0.55m 周期）
    to_image(sample(metal, gmg, hm) * FRAME_TINT).save(os.path.join(OUT_DIR, "frame_metal.png"))

    # 走廊：wall 贴图 + CORR_TINT（原 2.0m 周期，CORR_GAIN 已在光照里做）
    wc_n = 256
    us = (np.arange(wc_n, dtype=np.float32) + 0.5) / wc_n * 2.0
    gg2, hh2 = np.meshgrid(us, us)
    corr = sample(wall, gg2 / 2.0, hh2 / 2.0) * CORR_TINT
    to_image(corr).save(os.path.join(OUT_DIR, "corridor.png"))
    # 走廊地板：concrete + CEIL_TINT?
    to_image(sample(concrete, gmg, hm) * CORR_TINT).save(os.path.join(OUT_DIR, "corridor_floor.png"))

    # 纸张（纸杯 / 纸团）：paper + 浅色调
    to_image(sample(paper, gmg, hm) * np.array([0.82, 0.80, 0.76], np.float32)).save(
        os.path.join(OUT_DIR, "paper_prop.png"))
    print("done ->", OUT_DIR)


if __name__ == "__main__":
    main()
