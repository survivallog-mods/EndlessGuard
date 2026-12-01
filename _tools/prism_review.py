"""光棱塔特效审核图：把离线自测的帧（_candidates/prism-tower/review）整理成可直接看的成图。

- compare_idle.png：上排 RA2 原版待机帧（镜组旋转）、下排本作待机帧，按塔高等高对齐
- compare_fire.png：左 RA2 原版开火截图裁剪、右本作单塔开火
- idle.gif / fire_n3.gif：待机 6 帧循环；合束开火按 0.5 s 节拍回放（含充能、主光束、收束）
用法：python -I prism_review.py [ra2ref 目录]（默认 D:/temp/ra2ref，需有 prism3.webp / ares_prism.jpg）
"""
import os
import sys

from PIL import Image, ImageSequence

Review = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '_candidates', 'prism-tower', 'review')
Ref = sys.argv[1] if len(sys.argv) > 1 else 'D:/temp/ra2ref'
RA2_FRAME = (52, 0, 172, 110)       # 原版待机帧里塔的框（去掉右侧洋红阴影）
ARES_CROP = (90, 120, 290, 270)     # 原版开火截图里带光束的塔
BG = (26, 28, 34)


def frame(name):
    return Image.open(os.path.join(Review, name)).convert('RGB')


def fit_height(im, h):
    return im.resize((max(1, round(im.width * h / im.height)), h), Image.LANCZOS)


def ra2_idle_frames(k):
    im = Image.open(os.path.join(Ref, 'prism3.webp'))
    frames = [f.convert('RGBA') for f in ImageSequence.Iterator(im)]
    return [frames[i].crop(RA2_FRAME) for i in k]


def compare_idle():
    refs = ra2_idle_frames((0, 4, 8))
    cell_w, cell_h, pad = 560, 620, 16
    sheet = Image.new('RGB', (pad + (cell_w + pad) * 3, pad + cell_h + pad * 2 + cell_h + pad), BG)
    # 上排：原版帧放大到单元高度的 ~85%，最近邻保留像素感
    for i, r in enumerate(refs):
        s = int(cell_h * 0.85 / r.height)
        big = r.resize((r.width * s, r.height * s), Image.NEAREST)
        bg = Image.new('RGB', big.size, (18, 18, 20)); bg.paste(big, (0, 0), big)
        sheet.paste(bg, (pad + (cell_w + pad) * i + (cell_w - big.width) // 2, pad + (cell_h - big.height) // 2))
    # 下排：本作待机帧（900x760 裁剪，塔高≈495px）缩到单元高度
    for i, n in enumerate(('idle_01.png', 'idle_03.png', 'idle_05.png')):
        ours = fit_height(frame(n), cell_h)
        sheet.paste(ours, (pad + (cell_w + pad) * i + (cell_w - ours.width) // 2, pad * 2 + cell_h))
    sheet.save(os.path.join(Review, 'compare_idle.png'))
    return sheet


def compare_fire():
    ares = Image.open(os.path.join(Ref, 'ares_prism.jpg')).convert('RGB').crop(ARES_CROP)
    ares = ares.resize((600, 450), Image.NEAREST)
    # 自测直接出的 4:3 单塔开火裁剪（出射点与命中点的中点为中心）
    ours = frame('fire_review.png').resize((600, 450), Image.LANCZOS)
    sheet = Image.new('RGB', (600 * 2 + 48, 450 + 32), BG)
    sheet.paste(ares, (16, 16)); sheet.paste(ours, (600 + 32, 16))
    sheet.save(os.path.join(Review, 'compare_fire.png'))
    return sheet


def gif(names, out, box, duration, loop_extra=()):
    frames = []
    for n in names:
        im = frame(n).crop(box)
        im = im.resize((im.width // 2, im.height // 2), Image.LANCZOS)
        frames.append(im)
    for _ in loop_extra:
        frames.append(frames[0].copy())
    frames[0].save(os.path.join(Review, out), save_all=True, append_images=frames[1:], duration=duration, loop=0)


if __name__ == '__main__':
    compare_idle(); compare_fire()
    # 待机：900x760 裁剪的中心 700x700
    gif([f'idle_{i:02d}.png' for i in range(1, 7)], 'idle.gif', (100, 30, 800, 730), 50)
    # 合束开火：宽景帧，0.5 s 共 8 帧 = 62.5 ms/帧；末尾补 6 帧待机做间隔
    idle_like = Image.open(os.path.join(Review, 'fire_n0_8.png')).size
    gif([f'fire_n3_{i}.png' for i in range(1, 9)], 'fire_n3.gif', (0, 0, idle_like[0], idle_like[1]), 62, loop_extra=range(6))
    print('review images ->', os.path.normpath(Review))
