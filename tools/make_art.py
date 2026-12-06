# Z32 KVM by soybean_alien
# Renders the icon and hero mockups into assets/mockups. Apple-style: plain field,
# one hero object, semibold centred type, colour only in the object. No signature.
import math
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter, ImageFont

OUT = Path(__file__).resolve().parent.parent / "assets" / "mockups"
OUT.mkdir(parents=True, exist_ok=True)
FONTS = Path("C:/Windows/Fonts")
SS = 4  # supersampling

PURPLE = (124, 58, 237)
PURPLE_LT = (196, 168, 255)
PURPLE_DK = (76, 29, 149)
INK = (18, 18, 20)
PARCH = (245, 243, 238)
WHITE = (255, 255, 255)
GREY = (110, 110, 118)


def font(size, weight="sb"):
    name = {"sb": "seguisb.ttf", "b": "segoeuib.ttf", "r": "segoeui.ttf", "l": "segoeuil.ttf"}[weight]
    return ImageFont.truetype(str(FONTS / name), size)


def canvas(w, h, color):
    return Image.new("RGBA", (w * SS, h * SS), color)


def finish(img, w, h, path):
    img.resize((w, h), Image.LANCZOS).save(path)
    return path


def vgrad(w, h, top, bottom):
    g = Image.new("RGBA", (w, h))
    d = ImageDraw.Draw(g)
    for y in range(h):
        t = y / max(1, h - 1)
        d.line([(0, y), (w, y)], fill=tuple(int(top[i] + (bottom[i] - top[i]) * t) for i in range(3)) + (255,))
    return g


def rounded_mask(w, h, r):
    m = Image.new("L", (w, h), 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, w - 1, h - 1], r, fill=255)
    return m


def tile(size, top, bottom):
    """Rounded app tile (squircle-ish) with a vertical gradient."""
    t = vgrad(size, size, top, bottom)
    t.putalpha(rounded_mask(size, size, int(size * 0.225)))
    return t


def shadow(base, box, radius, blur, alpha=70, offset=(0, 0)):
    s = Image.new("RGBA", base.size, (0, 0, 0, 0))
    x0, y0, x1, y1 = box
    ImageDraw.Draw(s).rounded_rectangle([x0 + offset[0], y0 + offset[1], x1 + offset[0], y1 + offset[1]],
                                        radius, fill=(0, 0, 0, alpha))
    base.alpha_composite(s.filter(ImageFilter.GaussianBlur(blur)))


def monitor(d, cx, cy, w, color, screen=None, stand=True, lw=None):
    """Front view of a monitor: bezel outline, optional filled screen, stand."""
    h = w * 0.6
    lw = lw or max(2, int(w * 0.055))
    box = [cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2]
    if screen:
        d.rounded_rectangle(box, int(w * 0.06), fill=screen)
    d.rounded_rectangle(box, int(w * 0.06), outline=color, width=lw)
    if stand:
        d.line([(cx, box[3]), (cx, box[3] + h * 0.22)], fill=color, width=lw)
        d.line([(cx - w * 0.2, box[3] + h * 0.24), (cx + w * 0.2, box[3] + h * 0.24)], fill=color, width=lw)
    return box


def swap_arrows(d, cx, cy, r, color, lw):
    """Two curved arrows chasing each other, the universal 'switch' glyph."""
    for start in (200, 20):
        d.arc([cx - r, cy - r, cx + r, cy + r], start, start + 120, fill=color, width=lw)
        a = math.radians(start + 120)
        tip = (cx + r * math.cos(a), cy + r * math.sin(a))
        ang = a + math.pi / 2
        for side in (-0.6, 0.6):
            back = (tip[0] - lw * 1.9 * math.cos(ang + side), tip[1] - lw * 1.9 * math.sin(ang + side))
            d.line([tip, back], fill=color, width=lw)


# ---------------------------------------------------------------- icons (1024 px)
def icon_a():  # three monitors, middle lit
    S = 1024 * SS
    img = tile(S, (40, 40, 46), (14, 14, 16))
    d = ImageDraw.Draw(img)
    w = S * 0.235
    for i, x in enumerate((0.24, 0.5, 0.76)):
        lit = i == 1
        monitor(d, S * x, S * 0.47, w, PURPLE_LT if lit else (95, 95, 104),
                screen=PURPLE if lit else None, lw=int(S * 0.016))
    return img


def icon_b():  # one monitor with swap arrows on a purple tile
    S = 1024 * SS
    img = tile(S, (150, 92, 255), PURPLE_DK)
    d = ImageDraw.Draw(img)
    monitor(d, S / 2, S * 0.45, S * 0.62, WHITE, lw=int(S * 0.04))
    swap_arrows(d, S / 2, S * 0.45, S * 0.12, WHITE, int(S * 0.032))
    return img


def icon_c(small=False):  # Z32 monogram; small sizes drop "KVM" and enlarge the letters
    S = 1024 * SS
    img = tile(S, (28, 28, 32), (8, 8, 10))
    d = ImageDraw.Draw(img)
    f = font(int(S * (0.50 if small else 0.42)), "b")
    zw = d.textlength("Z", font=f)
    nw = d.textlength("32", font=f)
    x = (S - zw - nw) / 2
    y = S * (0.17 if small else 0.24)
    if small:
        d.text((x, y), "Z", font=f, fill=PURPLE_LT)
        d.text((x + zw, y), "32", font=f, fill=(242, 240, 235))
        return img
    d.text((x, y), "Z", font=f, fill=PURPLE_LT)
    d.text((x + zw, y), "32", font=f, fill=(242, 240, 235))
    sub = font(int(S * 0.085), "sb")
    tw = d.textlength("KVM", font=sub)
    d.text(((S - tw) / 2, S * 0.70), "KVM", font=sub, fill=(150, 150, 158))
    return img


def icon_d():  # monitor with an input selector: three dots, one lit
    S = 1024 * SS
    img = tile(S, (250, 250, 252), (226, 224, 232))
    d = ImageDraw.Draw(img)
    box = monitor(d, S / 2, S * 0.44, S * 0.66, INK, screen=(30, 30, 34), lw=int(S * 0.035))
    cy = (box[1] + box[3]) / 2
    r = S * 0.05
    for i, x in enumerate((-1, 0, 1)):
        cx = S / 2 + x * S * 0.15
        d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=PURPLE_LT if i == 1 else (80, 80, 88))
    return img


def icon_e():  # monitor whose screen is a toggle switch
    S = 1024 * SS
    img = tile(S, (24, 24, 28), (6, 6, 8))
    d = ImageDraw.Draw(img)
    box = monitor(d, S / 2, S * 0.44, S * 0.66, (230, 230, 236), lw=int(S * 0.032))
    cy = (box[1] + box[3]) / 2
    tw, th = S * 0.34, S * 0.17
    d.rounded_rectangle([S / 2 - tw / 2, cy - th / 2, S / 2 + tw / 2, cy + th / 2], int(th / 2), fill=PURPLE)
    k = th * 0.42
    kx = S / 2 + tw / 2 - th / 2
    d.ellipse([kx - k, cy - k, kx + k, cy + k], fill=WHITE)
    return img


ICONS = [("A", "Three screens", "Your three Z32s, the active one lit.", icon_a),
         ("B", "Swap", "A monitor with switch arrows. Reads at 16 px.", icon_b),
         ("C", "Monogram", "Z32 wordmark, purple Z, near-black tile.", icon_c),
         ("D", "Input dots", "Light tile; three inputs, one selected.", icon_d),
         ("E", "Toggle", "A monitor whose screen is a toggle.", icon_e)]


def icon_sheet(rendered):
    W, H = 1700, 640
    img = canvas(W, H, (14, 14, 16, 255))
    d = ImageDraw.Draw(img)
    d.text((40 * SS, 30 * SS), "Z32 KVM: icon mockups (256, 48, 32, 16 px; bottom row on a light taskbar)",
           font=font(26 * SS), fill=PURPLE_LT)
    cw = 310
    for i, ((key, name, desc, _), big) in enumerate(zip(ICONS, rendered)):
        x0 = 40 + i * (cw + 18)
        d.rounded_rectangle([x0 * SS, 90 * SS, (x0 + cw) * SS, 610 * SS], 16 * SS, fill=(28, 28, 32), outline=(52, 52, 58), width=SS)
        for size, (ix, iy) in [(200, (x0 + 55, 112))]:
            img.alpha_composite(big.resize((size * SS, size * SS), Image.LANCZOS), (ix * SS, iy * SS))
        t = f"{key} · {name}"
        f1 = font(20 * SS)
        d.text(((x0 + cw / 2) * SS - d.textlength(t, font=f1) / 2, 326 * SS), t, font=f1, fill=WHITE)
        f2 = font(14 * SS, "r")
        d.text(((x0 + cw / 2) * SS - d.textlength(desc, font=f2) / 2, 358 * SS), desc, font=f2, fill=(170, 170, 178))
        x = x0 + 60
        for size in (48, 32, 16):
            img.alpha_composite(big.resize((size * SS, size * SS), Image.LANCZOS), (x * SS, (420 + (48 - size) // 2) * SS))
            x += size + 34
        d.rounded_rectangle([(x0 + 20) * SS, 500 * SS, (x0 + cw - 20) * SS, 580 * SS], 10 * SS, fill=(236, 233, 226))
        x = x0 + 80
        for size in (32, 16):
            img.alpha_composite(big.resize((size * SS, size * SS), Image.LANCZOS), (x * SS, (540 - size // 2) * SS))
            x += size + 40
    return finish(img, W, H, OUT / "icon-mockups.png")


# ---------------------------------------------------------------- heroes (1280 x 640)
HW, HH = 1280, 640


def headline(d, text, y, color, size=92, sub=None, subcolor=GREY, subsize=34):
    f = font(size * SS)
    d.text(((HW * SS - d.textlength(text, font=f)) / 2, y * SS), text, font=f, fill=color)
    if sub:
        fs = font(subsize * SS, "r")
        d.text(((HW * SS - d.textlength(sub, font=fs)) / 2, (y + size * 1.25) * SS), sub, font=fs, fill=subcolor)


def hero_1(icon):  # keynote slide: big icon on parchment
    img = canvas(HW, HH, PARCH + (255,))
    d = ImageDraw.Draw(img)
    s = 230
    x, y = (HW - s) // 2, 70
    shadow(img, [x * SS, y * SS, (x + s) * SS, (y + s) * SS], int(s * 0.225 * SS), 26 * SS, 60, (0, 14 * SS))
    img.alpha_composite(icon.resize((s * SS, s * SS), Image.LANCZOS), (x * SS, y * SS))
    headline(d, "Z32 KVM", 330, INK, 96, "Flip every monitor's input from the tray.")
    return img


def hero_2(_):  # three monitors on near-black, middle glowing
    img = canvas(HW, HH, (10, 10, 12, 255))
    glow = Image.new("RGBA", img.size, (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse([440 * SS, 300 * SS, 840 * SS, 560 * SS], fill=PURPLE + (150,))
    img.alpha_composite(glow.filter(ImageFilter.GaussianBlur(70 * SS)))
    d = ImageDraw.Draw(img)
    for i, x in enumerate((330, 640, 950)):
        lit = i == 1
        monitor(d, x * SS, 410 * SS, 260 * SS, PURPLE_LT if lit else (70, 70, 78),
                screen=(PURPLE if lit else (24, 24, 28)), lw=5 * SS)
        tag = ["DP 1", "HDMI 1", "DP 2"][i]
        f = font(22 * SS)
        d.text((x * SS - d.textlength(tag, font=f) / 2, 398 * SS), tag, font=f, fill=WHITE if lit else (120, 120, 128))
    headline(d, "Z32 KVM", 70, WHITE, 96, "One click. Any screen. Any input.", (160, 160, 170))
    return img


def frosted(base, box, radius, fill=(255, 255, 255, 170)):
    region = base.crop(box).filter(ImageFilter.GaussianBlur(30 * SS))
    m = rounded_mask(box[2] - box[0], box[3] - box[1], radius)
    base.paste(region, box[:2], m)
    ov = Image.new("RGBA", base.size, (0, 0, 0, 0))
    ImageDraw.Draw(ov).rounded_rectangle(box, radius, fill=fill, outline=(255, 255, 255, 200), width=SS)
    base.alpha_composite(ov)


def hero_3(icon):  # frosted notification over a blurred purple wallpaper
    img = canvas(HW, HH, (20, 10, 40, 255))
    blobs = Image.new("RGBA", img.size, (0, 0, 0, 0))
    bd = ImageDraw.Draw(blobs)
    bd.ellipse([-100 * SS, 250 * SS, 600 * SS, 900 * SS], fill=(124, 58, 237, 255))
    bd.ellipse([700 * SS, -200 * SS, 1400 * SS, 400 * SS], fill=(219, 39, 119, 220))
    bd.ellipse([500 * SS, 300 * SS, 1100 * SS, 800 * SS], fill=(59, 130, 246, 200))
    img.alpha_composite(blobs.filter(ImageFilter.GaussianBlur(120 * SS)))
    d = ImageDraw.Draw(img)
    headline(d, "Z32 KVM", 90, WHITE, 96, "Lives in the tray. Switches on a click.", (235, 230, 255))
    box = [290 * SS, 380 * SS, 990 * SS, 500 * SS]
    frosted(img, box, 28 * SS)
    img.alpha_composite(icon.resize((72 * SS, 72 * SS), Image.LANCZOS), (314 * SS, 404 * SS))
    d = ImageDraw.Draw(img)
    d.text((408 * SS, 400 * SS), "Z32 KVM", font=font(24 * SS), fill=INK)
    d.text((408 * SS, 436 * SS), "Display 2 switched to HDMI 1 · DP 2 on RTX 5080", font=font(22 * SS, "r"), fill=(60, 60, 66))
    d.text((900 * SS, 402 * SS), "now", font=font(18 * SS, "r"), fill=(90, 90, 96))
    return img


def hero_4(_):  # segmented control as the hero object, white field
    img = canvas(HW, HH, (255, 255, 255, 255))
    d = ImageDraw.Draw(img)
    headline(d, "Z32 KVM", 80, INK, 96, "Pick an input. The monitor follows.")
    labels = ["DP 1", "USB-C", "HDMI 1", "HDMI 2"]
    seg_w, h = 200, 84
    x0 = (HW - seg_w * len(labels)) // 2
    y0 = 400
    shadow(img, [x0 * SS, y0 * SS, (x0 + seg_w * 4) * SS, (y0 + h) * SS], 42 * SS, 22 * SS, 40, (0, 10 * SS))
    d.rounded_rectangle([x0 * SS, y0 * SS, (x0 + seg_w * 4) * SS, (y0 + h) * SS], 42 * SS, fill=(240, 240, 243))
    sel = 2
    d.rounded_rectangle([(x0 + sel * seg_w + 6) * SS, (y0 + 6) * SS, (x0 + (sel + 1) * seg_w - 6) * SS, (y0 + h - 6) * SS],
                        36 * SS, fill=PURPLE)
    f = font(28 * SS)
    for i, t in enumerate(labels):
        cx = (x0 + i * seg_w + seg_w / 2) * SS
        d.text((cx - d.textlength(t, font=f) / 2, (y0 + 22) * SS), t, font=f, fill=WHITE if i == sel else (70, 70, 78))
    return img


def hero_5(icon):  # the tray menu itself, near-black field
    img = canvas(HW, HH, (12, 12, 14, 255))
    d = ImageDraw.Draw(img)
    headline(d, "Z32 KVM", 60, WHITE, 88, "Every screen, one right-click away.", (160, 160, 170), 32)
    mx, my, mw = 330, 290, 560
    rows = [("Sceptre Z32 #1  ·  DP 1  ·  top left", False), ("Sceptre Z32 #2  ·  DP 2  ·  bottom left", True),
            ("Sceptre Z32 #4  ·  HDMI 1  ·  top right", False)]
    mh = 40 + len(rows) * 62
    shadow(img, [mx * SS, my * SS, (mx + mw) * SS, (my + mh) * SS], 18 * SS, 30 * SS, 160, (0, 16 * SS))
    d.rounded_rectangle([mx * SS, my * SS, (mx + mw) * SS, (my + mh) * SS], 18 * SS, fill=(36, 36, 40), outline=(66, 66, 72), width=SS)
    f = font(25 * SS, "r")
    for i, (t, hot) in enumerate(rows):
        y = my + 20 + i * 62
        if hot:
            d.rounded_rectangle([(mx + 10) * SS, y * SS, (mx + mw - 10) * SS, (y + 54) * SS], 12 * SS, fill=PURPLE)
        d.text(((mx + 32) * SS, (y + 11) * SS), t, font=f, fill=WHITE)
        d.text(((mx + mw - 46) * SS, (y + 8) * SS), "›", font=font(30 * SS), fill=WHITE)
    # submenu
    sx, sy, sw = mx + mw - 20, my + 70, 250
    subs = ["DP 1", "USB-C", "HDMI 1", "HDMI 2"]
    sh = 24 + len(subs) * 54
    shadow(img, [sx * SS, sy * SS, (sx + sw) * SS, (sy + sh) * SS], 16 * SS, 26 * SS, 160, (0, 14 * SS))
    d.rounded_rectangle([sx * SS, sy * SS, (sx + sw) * SS, (sy + sh) * SS], 16 * SS, fill=(44, 44, 50), outline=(70, 70, 78), width=SS)
    for i, t in enumerate(subs):
        y = sy + 12 + i * 54
        if i == 1:
            cx0, cy0 = (sx + 24) * SS, (y + 24) * SS
            d.line([(cx0, cy0), (cx0 + 7 * SS, cy0 + 7 * SS), (cx0 + 20 * SS, cy0 - 9 * SS)], fill=PURPLE_LT, width=3 * SS, joint="curve")
        d.text(((sx + 58) * SS, (y + 9) * SS), t, font=f, fill=WHITE)
    return img


HEROES = [("1", "Keynote icon", hero_1), ("2", "Three screens", hero_2), ("3", "Frosted notification", hero_3),
          ("4", "Segmented control", hero_4), ("5", "Tray menu", hero_5)]

if __name__ == "__main__":
    rendered = []
    for key, name, desc, fn in ICONS:
        big = fn()
        finish(big, 1024, 1024, OUT / f"icon-{key}.png")
        rendered.append(big.resize((1024, 1024), Image.LANCZOS))
    icon_sheet(rendered)
    hero_icon = rendered[1]  # heroes that show an icon use B until one is picked
    for key, name, fn in HEROES:
        finish(fn(hero_icon.resize((1024 * SS, 1024 * SS))), HW, HH, OUT / f"hero-{key}.png")
    # Final picks (user, 12/05/2026): icon C, hero 5.
    ASSETS = OUT.parent
    big_c = icon_c().resize((256, 256), Image.LANCZOS)
    small_c = icon_c(small=True)
    big_c.save(ASSETS / "icon.png")
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    frames = [(small_c if s <= 48 else icon_c()).resize((s, s), Image.LANCZOS) for s in sizes]
    frames[-1].save(ASSETS / "icon.ico", sizes=[(s, s) for s in sizes], append_images=frames[:-1])
    finish(hero_5(None), HW, HH, ASSETS / "hero.png")
    print("wrote", OUT)
