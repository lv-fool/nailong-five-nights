#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""《夜班》默片宣传片出片管线（v4，约 76 秒，全部真机录屏）。

把「拍片模式」录下来的长 take 切成八段素材（tools/split_promo_take.py），
加上字幕卡、跳杀视频、她的道歉真声，合成一条 1920x1080 / 24fps 的黑白默片。
**默认不配 BGM**：先出无配乐版，音乐以后单独加（--music 传进去即可）。

用法:
    # 1) 把 take 切成八段素材
    python tools/split_promo_take.py --take "C:/Users/qkmp6/Videos/xxx.mp4" --out Logs/promo/clips

    # 2) 出片（不配乐）
    python tools/make_silent_promo.py --clips Logs/promo/clips --out Logs/promo/yeban_v4.mp4

    # 以后想加配乐（At the Picture）
    python tools/make_silent_promo.py --clips Logs/promo/clips \
        --music Logs/promo/music/at_the_picture.mp3 --out Logs/promo/yeban_v4_music.mp4

    # 没有录屏时：真机截图出样片，核对时间轴/卡点
    python tools/make_silent_promo.py --demo --reuse

约定:
    * 时间轴由 build_segments 里段落的顺序和时长决定，音效用 starts[] 里的
      绝对时间码，不再写死数字（改一段时长，音效自己跟过去）。
    * 音效全部取自 Assets/ 里游戏自带的文件；配乐可选，片头到跳杀前硬切。
    * 全片唯一人声是 S14 起她的道歉（apology_1.wav）。
"""

from __future__ import annotations

import argparse
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent

FONT_PROJECT = ROOT / "Assets" / "Resources" / "Fonts" / "SourceHanSansCN-Normal.ttf"
FONT_SERIF = Path("C:/Windows/Fonts/NotoSerifSC-VF.ttf")

# 实机素材（真跳杀视频 / 真机截图 / 真道歉画面）
LULU_JUMPSCARE = ROOT / "Assets" / "StreamingAssets" / "Video" / "Jumpscares" / "char_lulu_jumpscare.mp4"
APOLOGY = ROOT / "Assets" / "Resources" / "Voice" / "apology_1.wav"
FAN = ROOT / "Assets" / "Audio" / "Ambient" / "amb_fan_loop.wav"
MUSIC_BOX = ROOT / "Assets" / "Audio" / "SFX" / "sfx_power_out_music.wav"
SFX_CAMERA = ROOT / "Assets" / "Audio" / "SFX" / "sfx_camera_switch.ogg"
SFX_LIGHT_ON = ROOT / "Assets" / "Audio" / "SFX" / "sfx_light_on.ogg"
SFX_DOOR = ROOT / "Assets" / "Audio" / "SFX" / "sfx_door_close.ogg"

SHOT_DIR = ROOT / ".workbuddy-ai" / "screenshots"
SCREENSHOT_OFFICE = SHOT_DIR / "story" / "04_normal_night.png"       # 真办公室夜景
SCREENSHOT_MISCHIEF = SHOT_DIR / "story" / "15_naibao_mischief.png"  # 真监控 + 她抢监控那句
SCREENSHOT_APOLOGY = SHOT_DIR / "story" / "16_naibao_apology.png"    # 真死亡画面 + 她道歉
SCREENSHOT_TITLE = SHOT_DIR / "story" / "01_title.png"               # 真标题页
SCREENSHOT_PHONE = SHOT_DIR / "phone_on_desk.png"                   # 真：桌上那部手机
MON_EMPTY = ROOT / "Assets" / "Art" / "Monitoring" / "mon_1b.png"  # 真监控底图：空餐厅
LULU_STARE = ROOT / "Assets" / "Art" / "Characters" / "char_lulu_stare.png"
LULU_STARTLED = ROOT / "Assets" / "Art" / "Characters" / "char_lulu_startled.png"

PORTABLE_FFMPEG = ROOT / ".tools" / "ffmpeg" / "ffmpeg.exe"

W, H, FPS = 1920, 1080, 24
CRF = 21  # 颗粒很吃码率：CRF 18 出 76 秒约 450MB，21 约 90MB

WHITE = "0xEDEDED"
DIM = "0x9A9A9A"
YELLOW = "0xE8C15A"

FILM_CHAIN = (
    "format=gray,"
    "eq=contrast=1.20:brightness=-0.04:gamma=1.02,"
    "noise=alls=10:allf=t+u,"
    "vignette=PI/5"
)

BASE_CANVAS = "2400:1350"  # 静帧先放大到这个画布，zoompan 才有推镜余量


# ---------------------------------------------------------------- 基础工具

def find_ffmpeg(explicit: str | None = None) -> str:
    if explicit:
        return explicit
    if PORTABLE_FFMPEG.exists():
        return str(PORTABLE_FFMPEG)
    found = shutil.which("ffmpeg")
    if found:
        return found
    sys.exit("找不到 ffmpeg：放一个到 .tools/ffmpeg/ffmpeg.exe，或用 --ffmpeg 指定")


def run(cmd: list[str], quiet: bool = True) -> None:
    if not quiet:
        print(" ".join(cmd))
    proc = subprocess.run(cmd, capture_output=True, text=True, errors="replace")
    if proc.returncode != 0:
        sys.stderr.write("ffmpeg 失败:\n" + " ".join(cmd) + "\n")
        sys.stderr.write(proc.stderr[-4000:] + "\n")
        raise SystemExit(1)


def probe_duration(ffmpeg: str, path: Path) -> float:
    proc = subprocess.run([ffmpeg, "-hide_banner", "-i", str(path)],
                          capture_output=True, text=True, errors="replace")
    for line in proc.stderr.splitlines():
        line = line.strip()
        if line.startswith("Duration:"):
            stamp = line.split("Duration:")[1].split(",")[0].strip()
            hh, mm, ss = stamp.split(":")
            return int(hh) * 3600 + int(mm) * 60 + float(ss)
    raise SystemExit("读不到时长: %s" % path)


def esc_path(path: Path) -> str:
    """Windows 路径放进 ffmpeg filter 参数里要转义盘符冒号。"""
    return str(path).replace("\\", "/").replace(":", "\\:")


def pick_font() -> Path:
    if FONT_SERIF.exists():
        return FONT_SERIF
    if FONT_PROJECT.exists():
        return FONT_PROJECT
    sys.exit("找不到中文字体：NotoSerifSC-VF.ttf 或项目自带思源黑体")


# ---------------------------------------------------------------- 字幕卡

CARD_GRAIN = "noise=alls=6:allf=t,vignette=PI/6"


def make_card(ffmpeg: str, lines: list[tuple[str, int, str]], dur: float, out: Path) -> None:
    """纯黑底 + 若干行居中文字。lines: (文字, 字号, 颜色)。"""
    font = pick_font()
    heights = [int(size * 1.62) for _, size, _ in lines]
    total_h = sum(heights)
    y = (H - total_h) // 2
    draw = []
    for (text, size, color), lh in zip(lines, heights):
        dt = ("drawtext=fontfile='%s':text='%s':fontsize=%d:fontcolor=%s"
              ":x=(w-text_w)/2:y=%d:enable='between(t,0,999)'"
              % (esc_path(font), text, size, color, y))
        draw.append(dt)
        y += lh
    vf = ",".join([CARD_GRAIN] + draw +
                  ["fade=t=in:st=0:d=0.35", "fade=t=out:st=%.2f:d=0.35" % max(0.0, dur - 0.35)])
    run([ffmpeg, "-y", "-loglevel", "error",
         "-f", "lavfi", "-i", "color=c=black:s=%dx%d:r=%d:d=%.3f" % (W, H, FPS, dur),
         "-vf", vf, "-c:v", "libx264", "-preset", "medium", "-crf", str(CRF),
         "-pix_fmt", "yuv420p", "-t", "%.3f" % dur, str(out)])


def make_black(ffmpeg: str, dur: float, out: Path) -> None:
    run([ffmpeg, "-y", "-loglevel", "error",
         "-f", "lavfi", "-i", "color=c=black:s=%dx%d:r=%d:d=%.3f" % (W, H, FPS, dur),
         "-vf", "noise=alls=6:allf=t,vignette=PI/6",
         "-c:v", "libx264", "-preset", "medium", "-crf", str(CRF),
         "-pix_fmt", "yuv420p", "-t", "%.3f" % dur, str(out)])


# ---------------------------------------------------------------- 实机静帧

def make_still(ffmpeg: str, src: Path, dur: float, out: Path,
               zoom: tuple[float, float] = (1.0, 1.10),
               pan: tuple[tuple[float, float], tuple[float, float]] = ((0.5, 0.5), (0.5, 0.5)),
               overlay: list[tuple[str, int, str, float]] | None = None,
               extra: str = "") -> None:
    """一张真机截图 → 电影式慢推镜（zoompan）+ 默片调色。"""
    frames = max(2, int(round(dur * FPS)))
    n = frames - 1
    z0, z1 = zoom
    (px0, py0), (px1, py1) = pan
    zexpr = "%.4f+(%.4f)*on/%d" % (z0, z1 - z0, n)
    xexpr = "(iw-iw/zoom)*(%.4f+(%.4f)*on/%d)" % (px0, px1 - px0, n)
    yexpr = "(ih-ih/zoom)*(%.4f+(%.4f)*on/%d)" % (py0, py1 - py0, n)
    chain = [
        # 先缩到 1800 宽再补到 1920：给推镜留 6% 边，不然一推就把最边上的电量条裁掉
        "scale=1800:1080:force_original_aspect_ratio=decrease",
        "pad=%d:%d:(ow-iw)/2:(oh-ih)/2:black" % (W, H),
        "scale=%s" % BASE_CANVAS,
        "zoompan=z='%s':x='%s':y='%s':d=1:s=%dx%d:fps=%d" % (zexpr, xexpr, yexpr, W, H, FPS),
        FILM_CHAIN,
    ]
    if extra:
        chain.append(extra)
    if overlay:
        font = pick_font()
        for text, size, color, ypos in overlay:
            dt = ("drawtext=fontfile='%s':text='%s':fontsize=%d:fontcolor=%s"
                  ":x=(w-text_w)/2:y=%d:alpha='if(lt(t,2.2),0,if(lt(t,3.2),(t-2.2)/1.0,1))'"
                  % (esc_path(font), text, size, color, int(H * ypos)))
            chain.append(dt)
    chain.append("fade=t=in:st=0:d=0.35")
    chain.append("fade=t=out:st=%.2f:d=0.35" % max(0.0, dur - 0.35))
    run([ffmpeg, "-y", "-loglevel", "error",
         "-loop", "1", "-t", "%.3f" % (dur + 0.5), "-i", str(src),
         "-vf", ",".join(chain), "-an",
         "-c:v", "libx264", "-preset", "medium", "-crf", str(CRF),
         "-pix_fmt", "yuv420p", "-t", "%.3f" % dur, str(out)])


def make_portrait(ffmpeg: str, sprite: Path, out: Path, height: int = 1010) -> None:
    """把一张游戏里的角色立绘（透明背景）放到纯黑画布上，当黑白特写用。"""
    if not sprite.exists():
        raise SystemExit("缺立绘: %s" % sprite)
    vf = ("color=c=black:s=%dx%d:d=1[bg];"
          "[0:v]scale=-1:%d[spr];"
          "[bg][spr]overlay=(W-w)/2:H-h-10:format=auto") % (W, H, height)
    run([ffmpeg, "-y", "-loglevel", "error", "-i", str(sprite),
         "-filter_complex", vf, "-frames:v", "1", str(out)])


# 样片用：把正门口的噜噜贴进“正面看办公室”的真机截图（真机录屏到位后整段替换）
# phone_on_desk.png 是 1568x918 的窗口截图，顶上带 32px 窗口标题栏，先切掉再当底板。
TITLEBAR = 32
LULU_FRAME = dict(cx=675, bottom=601, height=402)


def ensure_front_base(ffmpeg: str, work: Path) -> Path:
    base = work / "front_base.png"
    if not base.exists():
        run([ffmpeg, "-y", "-loglevel", "error", "-i", str(SCREENSHOT_PHONE),
             "-vf", "crop=iw:ih-%d:0:%d" % (TITLEBAR, TITLEBAR),
             "-frames:v", "1", str(base)])
    return base


def make_lulu_door_still(ffmpeg: str, startled: bool, out: Path) -> None:
    sprite = LULU_STARTLED if startled else LULU_STARE
    if not (SCREENSHOT_PHONE.exists() and sprite.exists()):
        raise SystemExit("缺素材：正面办公室截图或噜噜立绘")
    base = ensure_front_base(ffmpeg, out.parent)
    if startled:
        prep = "scale=-1:%d,eq=brightness=0.10:contrast=1.12" % LULU_FRAME["height"]
    else:
        prep = "scale=-1:%d,eq=brightness=-0.10" % LULU_FRAME["height"]
    vf = ("[1:v]%s[spr];"
          "[0:v][spr]overlay=%d-w/2:%d-h:format=auto") % (
        prep, LULU_FRAME["cx"], LULU_FRAME["bottom"])
    run([ffmpeg, "-y", "-loglevel", "error",
         "-i", str(base), "-i", str(sprite),
         "-filter_complex", vf, "-frames:v", "1", str(out)])


# ---------------------------------------------------------------- 录屏素材

def make_clip(ffmpeg: str, src: Path, dur: float, out: Path,
              start: float = 0.0, speed: float = 1.0, crop: str | None = None) -> None:
    """录屏素材 → 16:9 → 黑白默片处理 → 变速 → 24fps。"""
    chain = []
    chain.append("crop=" + crop if crop else "scale=%d:%d:force_original_aspect_ratio=decrease" % (W, H))
    chain.append("pad=%d:%d:(ow-iw)/2:(oh-ih)/2:black" % (W, H))
    chain.append("setsar=1")
    chain.append(FILM_CHAIN)
    chain.append("setpts=PTS/%.4f" % speed)
    chain.append("fps=%d" % FPS)
    chain.append("fade=t=in:st=0:d=0.25")
    chain.append("fade=t=out:st=%.2f:d=0.30" % max(0.0, dur - 0.30))
    # 素材不够长时复制最后一帧补满，避免整条时间轴往后错位
    chain.append("tpad=stop_mode=clone:stop_duration=%.3f" % max(0.0, dur))
    run([ffmpeg, "-y", "-loglevel", "error",
         "-ss", "%.3f" % start, "-t", "%.3f" % (dur * speed + 1.0), "-i", str(src),
         "-vf", ",".join(chain), "-an",
         "-c:v", "libx264", "-preset", "medium", "-crf", str(CRF),
         "-pix_fmt", "yuv420p", "-t", "%.3f" % dur, str(out)])


def make_jumpscare(ffmpeg: str, dur: float, out: Path, invert: bool = False) -> None:
    """跳杀素材：先裁掉右下角“千问AI生成”水印，再放大回 1080p。"""
    chain = [
        "crop=1680:945:0:0",
        "scale=%d:%d" % (W, H),
        "setsar=1",
        "format=gray",
        "eq=contrast=1.28:brightness=-0.03",
        "noise=alls=14:allf=t",
        "vignette=PI/4",
    ]
    if invert:
        chain.append("negate")
    chain.append("fps=%d" % FPS)
    run([ffmpeg, "-y", "-loglevel", "error",
         "-ss", "0.6", "-t", "%.3f" % dur, "-i", str(LULU_JUMPSCARE),
         "-vf", ",".join(chain), "-an",
         "-c:v", "libx264", "-preset", "medium", "-crf", str(CRF),
         "-pix_fmt", "yuv420p", "-t", "%.3f" % dur, str(out)])


# ---------------------------------------------------------------- 字幕卡文案

def card_title() -> list[tuple[str, int, str]]:
    return [("夜 班", 150, WHITE), ("THE NIGHT SHIFT · A SILENT FILM", 38, DIM)]


def card_night() -> list[tuple[str, int, str]]:
    return [("第 二 夜", 96, WHITE), ("十二点整", 44, DIM)]


def card_shout() -> list[tuple[str, int, str]]:
    # 他全片唯一一句“台词”，用默片字幕卡说；之后才是她道歉
    return [("奶包，你在干什么！", 64, WHITE)]


def card_cams() -> list[tuple[str, int, str]]:
    # 他翻了六个机位，什么都没有——默片式的干笑
    return [("六个摄像头，", 52, WHITE), ("一个好消息都没有。", 52, WHITE)]


def card_ring() -> list[tuple[str, int, str]]:
    # 手机响之前的一拍
    return [("然后，手机响了。", 56, WHITE)]


def card_quiet() -> list[tuple[str, int, str]]:
    # 监控落下、黑屏之后；下一拍才揭晓门口站着谁
    return [("餐厅里很安静。", 52, WHITE), ("安静得不对。", 52, DIM)]


def card_light() -> list[tuple[str, int, str]]:
    return [("它 只 怕 光。", 72, WHITE)]


def card_more() -> list[tuple[str, int, str]]:
    return [("还差一次。", 60, WHITE)]


def card_seen() -> list[tuple[str, int, str]]:
    # 她道歉句的回收：她说她什么都没看见
    return [("她说，她什么都没看见。", 48, DIM)]


def card_help() -> list[tuple[str, int, str]]:
    return [("她只是想帮忙。", 44, DIM)]


def card_end() -> list[tuple[str, int, str]]:
    # 只留片名 + 一句口号；不要再放“Windows · 搜索：xxx”这类获取/下载引导
    return [("奶龙的五夜后宫", 96, WHITE), ("撑到六点。", 48, DIM)]


def card_egg() -> list[tuple[str, int, str]]:
    return [("本片没有任何玩偶受到伤害。", 52, WHITE), ("除了那个人类。", 52, WHITE)]


# 各段录屏的剪法（时长 / 起播点 / 变速 / 裁切）—— take 切出来的八段素材
CLIP_PLAN = {
    "00_title": dict(dur=3.0),
    "01_look": dict(dur=8.0),
    "02_monitor": dict(dur=7.0),
    "03_phone": dict(dur=8.0),
    "04_grab": dict(dur=3.2, start=0.0),
    "05_door": dict(dur=4.1, speed=0.85),
    "06_flash": dict(dur=5.0, start=0.6),
    "07_panic": dict(dur=2.7),
}


def build_segments(ffmpeg: str, clips: Path, work: Path, demo: bool):
    """按顺序出所有段落；返回 (段落路径列表, 每段起始时间码)。"""
    segs: list[Path] = []
    starts: dict[str, float] = {}
    cursor = [0.0]

    def add(p: Path, dur: float, name: str) -> None:
        starts[name] = cursor[0]
        cursor[0] += dur
        segs.append(p)

    def card(lines, dur, name):
        p = work / (name + ".mp4")
        if not p.exists():
            make_card(ffmpeg, lines, dur, p)
        add(p, dur, name)

    def still(src, dur, name, zoom, pan, overlay=None, extra=""):
        p = work / (name + ".mp4")
        if not p.exists():
            if not src.exists():
                sys.exit("缺素材: %s" % src)
            make_still(ffmpeg, src, dur, p, zoom=zoom, pan=pan, overlay=overlay, extra=extra)
        add(p, dur, name)

    def clip(shot, dur, name, start=0.0, speed=1.0, crop=None):
        p = work / (name + ".mp4")
        if not p.exists():
            src = clips / (shot + ".mp4")
            if not src.exists():
                sys.exit("缺素材: %s（用 tools/split_promo_take.py 从 take 切出来）" % src)
            make_clip(ffmpeg, src, dur, p, start=start, speed=speed, crop=crop)
        add(p, dur, name)

    # S00a 真标题页（take 的 TAKE 0，比截图更“实机”）
    if demo:
        still(SCREENSHOT_TITLE, 3.0, "S00a_titlepage",
              zoom=(1.00, 1.12), pan=((0.5, 0.5), (0.5, 0.44)))
    else:
        clip("00_title", 3.0, "S00a_titlepage")
    # S00b 片名卡
    card(card_title(), 3.0, "S00b_titlecard")
    # S01 第二夜卡
    card(card_night(), 3.0, "S01_night")
    # S02 实机：黑夜里转头
    if demo:
        still(SCREENSHOT_OFFICE, 8.0, "S02_look",
              zoom=(1.00, 1.10), pan=((0.55, 0.5), (0.45, 0.5)))
    else:
        clip("01_look", **CLIP_PLAN["01_look"], name="S02_look")
    # S03 实机：监控升起 + 切机位
    if demo:
        still(SCREENSHOT_MISCHIEF, 7.0, "S03_monitor",
              zoom=(1.03, 1.16), pan=((0.5, 0.5), (0.5, 0.5)))
    else:
        clip("02_monitor", **CLIP_PLAN["02_monitor"], name="S03_monitor")
    # S03b 字幕卡：六个机位一无所获
    card(card_cams(), 2.4, "S03b_cams")
    # S04 实机插入：CAM 1B 空荡荡的餐厅
    if demo:
        still(MON_EMPTY, 2.5, "S04_empty",
              zoom=(1.00, 1.12), pan=((0.5, 0.46), (0.5, 0.5)),
              extra="noise=alls=8:allf=t")
    else:
        clip("02_monitor", 2.5, "S04_empty", start=5.5, crop="1024:576:128:72")
    # S04b 字幕卡：手机响之前的一拍
    card(card_ring(), 2.2, "S04b_ring")
    # S05 实机：桌上那部手机（她）
    if demo:
        still(ensure_front_base(ffmpeg, work), 8.0, "S05_phone",
              zoom=(1.02, 1.12), pan=((0.45, 0.55), (0.45, 0.62)))
    else:
        clip("03_phone", **CLIP_PLAN["03_phone"], name="S05_phone")
    # S06 实机：她抢监控
    if demo:
        still(SCREENSHOT_MISCHIEF, 5.0, "S06_grab",
              zoom=(1.10, 1.24), pan=((0.38, 0.42), (0.38, 0.42)))
    else:
        clip("04_grab", **CLIP_PLAN["04_grab"], name="S06_grab")
    # 他那句“奶包，你在干什么！”挪到后面：她第二次抢监控、把门口挡掉的那一刻
    # S07 实机：监控落下，回到办公室
    if demo:
        still(SCREENSHOT_OFFICE, 4.0, "S07_back",
              zoom=(1.14, 1.04), pan=((0.5, 0.5), (0.5, 0.5)))
    else:
        clip("01_look", 4.0, "S07_back", start=5.2)
    # S07b 字幕卡：安静得不对
    card(card_quiet(), 2.6, "S07b_quiet")
    # S08 实机：正门揭晓（噜噜堵在门口）
    if demo:
        if not (work / "lulu_door.png").exists():
            make_lulu_door_still(ffmpeg, False, work / "lulu_door.png")
        still(work / "lulu_door.png", 8.0, "S08_door",
              zoom=(1.04, 1.16), pan=((0.5, 0.5), (0.5, 0.54)))
    else:
        clip("05_door", **CLIP_PLAN["05_door"], name="S08_door")
    # S10 它只怕光卡（放到手电之前：先说规则，再失败）
    card(card_light(), 2.0, "S10_lightcard")
    # S09 实机：手电三下（被照到它变脸）
    if demo:
        if not (work / "lulu_door_lit.png").exists():
            make_lulu_door_still(ffmpeg, True, work / "lulu_door_lit.png")
        still(work / "lulu_door_lit.png", 5.0, "S09_flash",
              zoom=(1.18, 1.10), pan=((0.5, 0.5), (0.5, 0.5)),
              extra="eq=brightness=0.05:contrast=1.12")
    else:
        clip("06_flash", **CLIP_PLAN["06_flash"], name="S09_flash")
    # S10b 字幕卡：还差一次
    card(card_more(), 2.2, "S10b_more")
    # S10c 实机：她第二次抢监控——监控自己升起，正好把门口的它挡掉
    #（来源是 take 的 TAKE 8「抓」：先一帧还看得见门口，随即监控顶满全屏）
    if demo:
        still(SCREENSHOT_MISCHIEF, 1.75, "S10c_grab2",
              zoom=(1.24, 1.12), pan=((0.42, 0.40), (0.42, 0.40)))
    else:
        clip("09_grab2", 1.75, "S10c_grab2", speed=0.85)
    # S10d 字幕卡：他唯一一句台词
    card(card_shout(), 2.4, "S10d_shout")
    # S12 跳杀：0.9 正片 + 0.25 反相 + 0.35 黑
    if not (work / "S12_jump.mp4").exists():
        make_jumpscare(ffmpeg, 0.9, work / "S12_jump.mp4", invert=False)
    add(work / "S12_jump.mp4", 0.9, "S12_jump")
    if not (work / "S12_invert.mp4").exists():
        make_jumpscare(ffmpeg, 0.25, work / "S12_invert.mp4", invert=True)
    add(work / "S12_invert.mp4", 0.25, "S12_invert")
    if not (work / "S12_black.mp4").exists():
        make_black(ffmpeg, 0.35, work / "S12_black.mp4")
    add(work / "S12_black.mp4", 0.35, "S12_black")
    # S13 黑：默剧的呼吸
    if not (work / "S13_black.mp4").exists():
        make_black(ffmpeg, 2.5, work / "S13_black.mp4")
    add(work / "S13_black.mp4", 2.5, "S13_black")
    # S14 真死亡画面 + 她的道歉（推近到左下那句）
    if demo:
        still(SCREENSHOT_APOLOGY, 5.0, "S14_apology",
              zoom=(1.0, 1.45), pan=((0.5, 0.5), (0.12, 0.88)))
    else:
        # take 里的死亡画面在窗口化下会把左下道歉句顶出屏，这里用真机截图推近
        still(SCREENSHOT_APOLOGY, 5.0, "S14_apology",
              zoom=(1.0, 1.45), pan=((0.5, 0.5), (0.12, 0.88)))
    # S15 她只是想帮忙
    card(card_help(), 2.5, "S15_help")
    # S15b 字幕卡：回收她道歉里那句“我什么都没看见”
    card(card_seen(), 2.6, "S15b_seen")
    # S16 片尾卡（不放获取/下载引导）
    card(card_end(), 4.0, "S16_end")
    # S17 彩蛋卡
    card(card_egg(), 3.0, "S17_egg")
    return segs, starts, cursor[0]


def concat(ffmpeg: str, segs: list[Path], out: Path) -> None:
    listing = out.parent / "segments.txt"
    listing.write_text("".join("file '%s'\n" % str(p).replace("\\", "/") for p in segs), encoding="utf-8")
    run([ffmpeg, "-y", "-loglevel", "error", "-f", "concat", "-safe", "0",
         "-i", str(listing), "-c", "copy", str(out)])


# ---------------------------------------------------------------- 声音

def master_audio(ffmpeg: str, video: Path, target_i: float = -16.0) -> None:
    """整片做一次响度归一（-16 LUFS / 真峰 -1.5 dBFS），只重编码音频，画面直接 copy。"""
    pre = video.with_name(video.stem + "_pre.mp4")
    video.replace(pre)
    run([ffmpeg, "-y", "-loglevel", "error", "-i", str(pre), "-c:v", "copy",
         "-af", "loudnorm=I=%.1f:TP=-1.5:LRA=11,aformat=sample_rates=48000:channel_layouts=stereo" % target_i,
         "-c:a", "aac", "-b:a", "192k", str(video)])
    pre.unlink(missing_ok=True)


def build_audio(ffmpeg: str, silent_video: Path, out: Path, music: Path | None,
                starts: dict[str, float], total: float, music_box: bool = False) -> None:
    """把配乐（可选）/风扇/音效/尖叫/道歉真声按时间码叠到无声画面上。"""
    def at(name: str) -> float:
        return starts[name]

    events: list[dict] = []

    def looped(src: Path, need: float) -> Path:
        """把短循环音源先预渲染成够长的独立文件，再当普通输入用。

        坑：在多输入 filter_complex 的命令行里直接给某个输入加 `-stream_loop -1`，
        这台机器上的 ffmpeg 会卡死（wall 数分钟、CPU 几乎空转、输出文件已写出却不退出）。
        先单独循环渲染成文件则一切正常。"""
        p = out.parent / ("%s_loop_%ds.wav" % (src.stem, int(need) + 2))
        if not p.exists():
            run([ffmpeg, "-y", "-loglevel", "error", "-stream_loop", "-1",
                 "-t", "%.3f" % (need + 2), "-i", str(src),
                 "-c:a", "pcm_s16le", str(p)])
        return p

    if music and music.exists():
        # At the Picture 只用到跳杀那一刻，硬切（不是淡出）；做旧成 1930 年代光学声轨
        events.append(dict(file=music, start=0.0, at=0.0,
                           dur=max(1.0, at("S12_jump")), gain=0.50,
                           chain="highpass=f=180,lowpass=f=5000,"
                                 "acompressor=threshold=-18dB:ratio=2.5,"
                                 "afade=t=in:st=0:d=1.0"))

    if FAN.exists():
        events.append(dict(file=FAN, at=at("S02_look"), dur=at("S12_jump") - at("S02_look"),
                           gain=0.20, loop=True))
        events.append(dict(file=FAN, at=at("S14_apology"), dur=max(1.0, total - at("S14_apology")),
                           gain=0.20, loop=True))

    def sfx(path: Path, at_s: float, dur: float, gain: float, chain: str = "") -> None:
        if path.exists():
            events.append(dict(file=path, start=0.0, at=at_s, dur=dur, gain=gain, chain=chain))

    # S03 监控升起 / 切机位 / 落下
    m = at("S03_monitor")
    sfx(SFX_CAMERA, m + 0.8, 1.0, 0.65, "lowpass=f=2400")
    sfx(SFX_CAMERA, m + 3.6, 0.8, 0.70, "lowpass=f=2400")
    sfx(SFX_CAMERA, m + 5.4, 0.8, 0.70, "lowpass=f=2400")
    sfx(SFX_CAMERA, m + 6.6, 0.8, 0.75, "lowpass=f=900,volume=1.3")
    # S06 她抢监控：一声更沉、更“被按下去”的咔哒
    sfx(SFX_CAMERA, at("S06_grab") + 0.5, 1.0, 0.95,
        "lowpass=f=700,asetrate=44100*0.78,aresample=44100")
    # S07 回办公室
    sfx(SFX_CAMERA, at("S07_back") + 0.4, 0.9, 0.70, "lowpass=f=2400")
    # S09 手电三下（每下升调一点，像卓别林按门铃）
    for i, off in enumerate((0.6, 1.6, 2.6)):
        sfx(SFX_LIGHT_ON, at("S09_flash") + off, 0.7, 0.60,
            "highpass=f=300,asetrate=44100*%.2f,aresample=44100" % (1.0 + 0.04 * i))
    # S10c 她又按了一次监控：比第一次更重的一下
    sfx(SFX_CAMERA, at("S10c_grab2") + 0.18, 1.0, 1.0,
        "lowpass=f=700,asetrate=44100*0.72,aresample=44100")
    # S12 尖叫（从跳杀视频音轨里取）
    if LULU_JUMPSCARE.exists():
        events.append(dict(file=LULU_JUMPSCARE, start=0.7, at=at("S12_jump"), dur=1.6, gain=0.9,
                           chain="highpass=f=120,lowpass=f=7000,"
                                 "acompressor=threshold=-14dB:ratio=4"))
    # S14 全片唯一人声
    if APOLOGY.exists():
        events.append(dict(file=APOLOGY, start=0.0, at=at("S14_apology"), dur=5.6, gain=1.0,
                           chain="aecho=0.8:0.6:28|54:0.18|0.10"))
    # 八音盒：默认不加（先出无配乐版），要就 --music-box
    if music_box:
        sfx(MUSIC_BOX, at("S16_end") + 0.4, 2.6, 0.50,
            "atrim=0:2.6,lowpass=f=4200,afade=t=out:st=2.0:d=0.5")

    if not events:
        run([ffmpeg, "-y", "-loglevel", "error", "-i", str(silent_video),
             "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo",
             "-map", "0:v", "-map", "1:a", "-c:v", "copy",
             "-c:a", "aac", "-b:a", "192k", "-shortest", str(out)])
        return

    cmd = [ffmpeg, "-y", "-loglevel", "error", "-i", str(silent_video)]
    for ev in events:
        src = looped(ev["file"], ev["dur"]) if ev.get("loop") else ev["file"]
        cmd += ["-ss", "%.3f" % ev.get("start", 0.0), "-t", "%.3f" % ev["dur"],
                "-i", str(src)]

    parts = []
    for i, ev in enumerate(events, start=1):
        chain = "aresample=48000,aformat=channel_layouts=stereo"
        if ev.get("chain"):
            chain += "," + ev["chain"]
        chain += ",volume=%.3f" % ev["gain"]
        chain += ",adelay=%d|%d" % (int(ev["at"] * 1000), int(ev["at"] * 1000))
        parts.append("[%d:a]%s[a%d]" % (i, chain, i))
    mix_in = "".join("[a%d]" % i for i in range(1, len(events) + 1))
    parts.append("%samix=inputs=%d:duration=longest:normalize=0,"
                 "alimiter=limit=0.95[aout]" % (mix_in, len(events)))

    cmd += ["-filter_complex", ";".join(parts),
            "-map", "0:v", "-map", "[aout]",
            "-c:v", "copy", "-c:a", "aac", "-b:a", "192k",
            "-t", "%.3f" % total, str(out)]
    run(cmd)


def main() -> None:
    ap = argparse.ArgumentParser(description="《夜班》默片宣传片出片（v4，无配乐版）")
    ap.add_argument("--clips", default="Logs/promo/clips", help="八段实机录屏所在目录")
    ap.add_argument("--music", default="", help="可选配乐（At the Picture 的音频文件）")
    ap.add_argument("--music-box", action="store_true", help="片尾加游戏自带的八音盒")
    ap.add_argument("--out", default="Logs/promo/yeban_v5_music.mp4")
    ap.add_argument("--ffmpeg", default="")
    ap.add_argument("--demo", action="store_true", help="没有录屏时用真机截图出样片")
    ap.add_argument("--reuse", action="store_true", help="复用 work 目录里已经渲染好的段落")
    ap.add_argument("--work", default="Logs/promo/work")
    args = ap.parse_args()

    ffmpeg = find_ffmpeg(args.ffmpeg)
    clips = (ROOT / args.clips).resolve() if not Path(args.clips).is_absolute() else Path(args.clips)
    out = (ROOT / args.out).resolve() if not Path(args.out).is_absolute() else Path(args.out)
    work = (ROOT / args.work).resolve()
    out.parent.mkdir(parents=True, exist_ok=True)
    work.mkdir(parents=True, exist_ok=True)

    if args.reuse:
        for p in list(work.glob("S*.mp4")) + list(work.glob("*.png")):
            p.unlink()

    segs, starts, total = build_segments(ffmpeg, clips, work, args.demo)
    silent = work / "silent.mp4"
    concat(ffmpeg, segs, silent)
    dur = probe_duration(ffmpeg, silent)
    print("无声正片: %.2fs（脚本规划 %.1fs）" % (dur, total))
    for name in sorted(starts, key=starts.get):
        print("  %-14s %6.2f" % (name, starts[name]))

    music = Path(args.music) if args.music else None
    if music and not music.is_absolute():
        music = (ROOT / args.music).resolve()
    if music is None:
        print("没有给 --music：只铺风扇/音效/人声，先出无配乐版。")

    build_audio(ffmpeg, silent, out, music, starts, dur, music_box=args.music_box)
    master_audio(ffmpeg, out)
    print("成片: %s（%.2fs）" % (out, probe_duration(ffmpeg, out)))


if __name__ == "__main__":
    main()
