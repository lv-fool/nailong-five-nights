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


def periodic_cloud(shape, seed, sigma):
    """在整张图上生成「首尾相接」的平滑云状噪声（零均值、单位方差）。

    做法：白噪声 → 频域高斯低通 → 逆 FFT。因为是频域相乘，结果在水平和竖直方向
    都严格周期，平铺时接缝处没有突变；而且不是镜像，不会出现左右对称的迷彩花纹。
    sigma 越大，斑块越大（单位：像素）。
    """
    rng = np.random.default_rng(seed)
    h, w = shape
    noise = rng.standard_normal((h, w)).astype(np.float32)
    fy = np.fft.fftfreq(h)[:, None]
    fx = np.fft.rfftfreq(w)[None, :]
    filt = np.exp(-2.0 * (np.pi * sigma) ** 2 * (fx * fx + fy * fy)).astype(np.float32)
    out = np.fft.irfft2(np.fft.rfft2(noise) * filt, s=(h, w)).astype(np.float32)
    out -= out.mean()
    out /= out.std() + 1e-6
    return out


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

    # 墙（含墙脚墙裙 0.62m）：一张 1024×1332 = 2m 宽 × 2.6m 高，横竖同像素密度（512px/m）。
    # ⚠️ 旧版是 400×200：2m 宽给 400px、2.6m 高只给 200px → 竖向被拉长 2.6 倍，
    # 手绘墙纸的水渍全被扯成竖条，3D 灯光一打就像一块「拉丝铁皮」（2026-12-29 用户反馈）。
    # 2026-12-29 第二轮（用户：「就是恐怖游戏那种阴暗的装饰」）：整体压成发霉的暗绿灰，
    # 叠上无缝的潮湿霉斑、从天花板往下淌的水痕、墙裙上沿的陈年污垢，把墙面做成老恐怖片里
    # 那种阴暗、脏旧、湿冷的墙 —— 不再是亮灰白的斑块。
    W, H = 1024, 1332
    # 以 1 个 2m 周期宽、2.6m 高为一张（u 0..2m, v 0..2.6m）
    us = (np.arange(W, dtype=np.float32) + 0.5) / W * 2.0
    vs_top = (1.0 - (np.arange(H, dtype=np.float32) + 0.5) / H) * 2.6  # v=0 底
    uu = us[None, :]
    vv = vs_top[:, None]

    # —— 底：手绘剥落墙纸，压暗并偏冷绿（发霉的旧墙）
    plaster = sample(wall, uu / 2.0, vv / 2.0) * np.array([0.24, 0.265, 0.245], np.float32)

    # —— 潮湿/霉斑：三档尺度的无缝云噪声
    damp = periodic_cloud((H, W), seed=23, sigma=58.0)     # 大块深浅（墙被潮气浸透的印子）
    mott = periodic_cloud((H, W), seed=37, sigma=9.0)      # 细碎斑驳
    mold = periodic_cloud((H, W), seed=71, sigma=26.0)     # 霉斑集中区
    plaster = plaster * (1.0 + 0.22 * np.clip(damp, -2.2, 2.2))[..., None]
    plaster = plaster * (1.0 + 0.10 * np.clip(mott, -2.0, 2.0))[..., None]
    # 霉：越靠近天花板越重，颜色压向黑绿
    height_t = np.clip(vv / 2.6, 0.0, 1.0)
    mold_amt = np.clip((mold - 0.10) * 0.95, 0.0, 1.0) * (0.34 + 0.66 * height_t)
    mold_col = np.array([0.022, 0.030, 0.018], np.float32)
    plaster = plaster * (1.0 - 0.66 * mold_amt)[..., None] + mold_col * (0.66 * mold_amt)[..., None]

    # —— 水渍：从天花板往下淌的暗色水痕（竖向、粗细不一、微微弯曲），
    #    以及少数从墙面中段（裂缝处）往下渗的短水痕。x 方向取模 → 左右接缝无缝。
    rng = np.random.default_rng(20261229)
    xs = np.arange(W, dtype=np.float32)[None, :]
    ys = np.arange(H, dtype=np.float32)[:, None]
    streak = np.zeros((H, W), np.float32)

    def add_drip(x0, y0, length, width, strength, wobble, phase):
        t = (ys - y0) / length
        mask_y = (t >= 0.0) & (t <= 1.0)
        tt = np.clip(t, 0.0, 1.0)
        fade = (1.0 - tt) ** 1.6 * np.minimum(1.0, tt * 18.0)   # 顶端淡入、往下渐隐
        center = x0 + wobble * np.sin(tt * 9.0 + phase) + wobble * 0.4 * np.sin(tt * 23.0 + phase * 1.7)
        dx = np.abs(((xs - center + W * 0.5) % W) - W * 0.5)
        ww = width * (0.75 + 0.55 * tt)                          # 往下流略微变宽
        core = np.exp(-(dx / ww) ** 2)
        halo = np.exp(-(dx / (ww * 3.2)) ** 2) * 0.22
        streak[:] += np.where(mask_y, (core + halo) * fade * strength, 0.0).astype(np.float32)

    for _ in range(22):
        add_drip(rng.uniform(0.0, W), rng.uniform(-0.02, 0.06) * H, rng.uniform(0.30, 0.86) * H,
                 rng.uniform(3.0, 10.0), rng.uniform(0.16, 0.46), rng.uniform(1.5, 8.0), rng.uniform(0, 6.28))
    for _ in range(12):
        add_drip(rng.uniform(0.0, W), rng.uniform(0.22, 0.60) * H, rng.uniform(0.10, 0.36) * H,
                 rng.uniform(2.0, 6.0), rng.uniform(0.12, 0.30), rng.uniform(0.8, 5.0), rng.uniform(0, 6.28))
    streak = np.clip(streak, 0.0, 1.0)
    plaster = plaster * (1.0 - 0.80 * streak)[..., None]

    # —— 墙裙上方：陈年污垢积在腰线上（一条发暗的潮气带）
    damp_band = np.exp(-np.maximum(vv - G.BAND_H, 0.0) / 0.16) * (vv >= G.BAND_H)
    plaster = plaster * (1.0 - 0.30 * damp_band)[..., None]
    # —— 靠近天花板的烟熏/阴影
    top_shade = np.exp(-(2.6 - vv) / 0.22)
    plaster = plaster * (1.0 - 0.42 * top_shade)[..., None]
    plaster = np.clip(plaster, 0.0, 1.0)

    # —— 墙脚墙裙：同样旧、脏、暗的棋盘砖
    band_mask = vv < G.BAND_H
    band = sample(floor, uu / 0.30, vv / 0.30) * BAND_TINT * 0.66
    band = band * (1.0 + 0.16 * np.clip(damp, -2.0, 2.0))[..., None]
    band = band * (1.0 + 0.10 * np.clip(mott, -2.0, 2.0))[..., None]
    floor_dirt = 1.0 - 0.42 * np.clip(1.0 - vv / G.BAND_H, 0.0, 1.0) ** 1.5   # 越靠地面越脏
    band = band * floor_dirt[..., None]
    band = band * (1.0 - 0.62 * streak)[..., None]                            # 水痕也流到墙裙上
    band = band * (1.0 - 0.35 * mold_amt)[..., None]

    # 墙裙上沿：一条深色木腰线（上缘一点反光，下面一道窄影落在墙裙上）
    rail_top = G.BAND_H
    rail_h = 0.045
    rail = (vv > rail_top - rail_h) & (vv <= rail_top)
    rail_t = np.clip((vv - (rail_top - rail_h)) / rail_h, 0.0, 1.0)          # 0 底 → 1 顶
    rail_shade = 0.055 + 0.10 * rail_t ** 3
    rail_col = rail_shade[..., None] * np.array([1.0, 0.86, 0.72], np.float32)
    rail_col = np.broadcast_to(rail_col, (H, W, 3))
    under = (vv <= rail_top - rail_h) & (vv > rail_top - rail_h - 0.05)
    under_t = np.clip(1.0 - (vv - (rail_top - rail_h - 0.05)) / 0.05, 0.0, 1.0)
    band = band * np.where(under, 1.0 - 0.50 * under_t, 1.0)[..., None]
    band = np.where(rail[..., None], rail_col, band)

    wall_arr = np.where(band_mask[..., None], band, plaster)
    wall_arr = np.clip(wall_arr, 0.0, 1.0)
    to_image(wall_arr).save(os.path.join(OUT_DIR, "wall.png"))
    print("wall.png", wall_arr.shape, "mean", (wall_arr.mean(axis=(0, 1)) * 255).round(1))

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
