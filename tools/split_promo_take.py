#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""把「拍片模式」录下来的那一条长 take 切成八段素材。

拍片模式（-promo / F9）在每段前都会亮一块 1.2 秒的黑底字板：
    TAKE 0 · 标题页 / TAKE 1 · 张望 / ... / TAKE 8 · 抓
所以黑场就是剪辑点，不用手工对。

用法:
    python tools/split_promo_take.py ^
        --take "C:/Users/qkmp6/Videos/2026-10-31 14-40-27.mp4" ^
        --out Logs/promo/clips

输出（文件名和 docs/10 的 6.4 节一致）:
    00_title.mp4  01_look.mp4  02_monitor.mp4  03_phone.mp4  04_grab.mp4
    05_door.mp4   06_flash.mp4 07_panic.mp4    08_death.mp4

08_death 只取「你被抓住了」之后的死亡画面（字板之后先抢监控、再跳杀）。
切完会打印每段的起止时间，核对一遍再出片。
"""

from __future__ import annotations

import argparse
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PORTABLE_FFMPEG = ROOT / ".tools" / "ffmpeg" / "ffmpeg.exe"

NAMES = [
    "00_title", "01_look", "02_monitor", "03_phone",
    "04_grab", "05_door", "06_flash", "07_panic", "08_death",
]

# 字板本身 1.2 秒；片头倒计时那块黑是 3.7 秒，不能当字板
SLATE_MIN, SLATE_MAX = 0.9, 2.0
BLACK_PIX_TH, BLACK_MIN = 0.10, 0.35


def find_ffmpeg(explicit: str | None = None) -> str:
    if explicit:
        return explicit
    if PORTABLE_FFMPEG.exists():
        return str(PORTABLE_FFMPEG)
    import shutil
    found = shutil.which("ffmpeg")
    if found:
        return found
    sys.exit("找不到 ffmpeg：放一个到 .tools/ffmpeg/ffmpeg.exe，或用 --ffmpeg 指定")


def probe_duration(ffmpeg: str, path: Path) -> float:
    proc = subprocess.run([ffmpeg, "-hide_banner", "-i", str(path)],
                          capture_output=True, text=True, errors="replace")
    for line in proc.stderr.splitlines():
        line = line.strip()
        if line.startswith("Duration:"):
            hh, mm, ss = line.split("Duration:")[1].split(",")[0].strip().split(":")
            return int(hh) * 3600 + int(mm) * 60 + float(ss)
    raise SystemExit("读不到时长: %s" % path)


def black_intervals(ffmpeg: str, take: Path) -> list[tuple[float, float]]:
    proc = subprocess.run(
        [ffmpeg, "-hide_banner", "-loglevel", "info", "-i", str(take),
         "-vf", "blackdetect=d=%.2f:pix_th=%.2f" % (BLACK_MIN, BLACK_PIX_TH),
         "-an", "-f", "null", "-"],
        capture_output=True, text=True, errors="replace")
    starts = [float(x) for x in re.findall(r"black_start:([0-9.]+)", proc.stderr)]
    ends = [float(x) for x in re.findall(r"black_end:([0-9.]+)", proc.stderr)]
    return list(zip(starts, ends))


def mean_brightness(ffmpeg: str, take: Path) -> list[tuple[float, float]]:
    """逐帧平均亮度（0-255），用来找死亡画面开始的地方。"""
    proc = subprocess.run(
        [ffmpeg, "-hide_banner", "-loglevel", "info", "-i", str(take),
         "-vf", "signalstats,metadata=print", "-an", "-f", "null", "-"],
        capture_output=True, text=True, errors="replace")
    rows: list[tuple[float, float]] = []
    pts = None
    for line in proc.stderr.splitlines():
        if "pts_time:" in line:
            m = re.search(r"pts_time:([0-9.]+)", line)
            pts = float(m.group(1)) if m else None
        elif "signalstats.YAVG" in line and pts is not None:
            v = float(line.split("=")[-1])
            rows.append((pts, v))
    return rows


def clip(ffmpeg: str, take: Path, start: float, dur: float, out: Path) -> None:
    proc = subprocess.run(
        [ffmpeg, "-y", "-loglevel", "error",
         "-ss", "%.3f" % start, "-t", "%.3f" % (dur + 0.15), "-i", str(take),
         "-an", "-c:v", "libx264", "-preset", "medium", "-crf", "18",
         "-pix_fmt", "yuv420p", "-t", "%.3f" % dur, str(out)],
        capture_output=True, text=True, errors="replace")
    if proc.returncode != 0:
        sys.stderr.write(proc.stderr[-3000:])
        raise SystemExit("切片段失败: %s" % out)


def main() -> None:
    ap = argparse.ArgumentParser(description="拍片模式 take → 八段素材")
    ap.add_argument("--take", required=True, help="拍片模式录下来的整条视频")
    ap.add_argument("--out", default="Logs/promo/clips", help="输出目录")
    ap.add_argument("--ffmpeg", default="")
    args = ap.parse_args()

    ffmpeg = find_ffmpeg(args.ffmpeg)
    take = Path(args.take)
    if not take.exists():
        sys.exit("找不到 take: %s" % take)
    out = (ROOT / args.out).resolve() if not Path(args.out).is_absolute() else Path(args.out)
    out.mkdir(parents=True, exist_ok=True)

    total = probe_duration(ffmpeg, take)
    blacks = black_intervals(ffmpeg, take)
    slates = [(s, e) for s, e in blacks if SLATE_MIN <= e - s <= SLATE_MAX]
    print("视频总长 %.2fs，检出 %d 块黑场字板" % (total, len(slates)))
    if len(slates) != 9:
        for s, e in blacks:
            print("  黑场 %.2f–%.2f（%.2fs）" % (s, e, e - s))
        sys.exit("字板数量不是 9 块（TAKE 0…TAKE 8），先手动核对："
                 "多半是录的时候黑屏时间不对，或者录进了别的东西")

    # 两种 take 布局：
    #  A) 倒计时黑场之后先亮「TAKE 0 字板」，标题页在字板后面（常见）
    #  B) 倒计时和 TAKE 0 字板连成一片长黑场（>=4.5s），标题页在第一块字板之前
    head = blacks[0] if blacks else (0.0, 0.0)
    layout_b = (head[1] - head[0]) >= 4.5 and slates[0][0] > head[1] + 2.0
    tail_start = total - 0.2
    if layout_b:
        print("检测到倒计时与 TAKE 0 字板合并：标题页取第一块字板之前的内容")
        bounds = [(head[1], slates[0][0])]
        for i in range(len(slates) - 1):
            bounds.append((slates[i][1], slates[i + 1][0]))
        # 最后一块字板是「拍摄完成」，之后才是死亡画面
        tail_start = slates[-1][1]
    else:
        bounds = []
        for i, (s, e) in enumerate(slates):
            start = e
            end = slates[i + 1][0] if i + 1 < len(slates) else total - 0.2
            bounds.append((start, end))

    # 08_death：跳杀/死亡画面从「你被抓住了」那几个黑底帧开始，用亮度找
    rows = mean_brightness(ffmpeg, take)
    t8_start = bounds[8][0] if not layout_b else tail_start
    dark_needed = 1.0
    death_start = None
    run_from = None
    for t, y in rows:
        if t < t8_start + 2.0:
            continue
        if y < 35.0:
            if run_from is None:
                run_from = t
            if t - run_from >= dark_needed:
                death_start = run_from
                break
        else:
            run_from = None
    if death_start is None:
        death_start = bounds[8][0] + 4.8
        print("[!] 没找到死亡画面起点，按 +4.8s 猜：如果 08_death 里有别的东西，手动改")
    death_end = min(bounds[8][1] if not layout_b else (total - 0.2), death_start + 4.6)
    bounds[8] = (death_start, death_end)

    for name, (s, e) in zip(NAMES, bounds):
        dur = e - s
        path = out / (name + ".mp4")
        clip(ffmpeg, take, s, dur, path)
        print("  %-12s %7.2f → %7.2f  (%.2fs)  %s" % (name, s, e, dur, path.name))
    print("素材已写到: %s" % out)


if __name__ == "__main__":
    main()
