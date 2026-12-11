"""Nova görsel varlık üreticisi.

Masaüstündeki nowa klasöründen arka planları, uygulama ikonunu ve kurulum
açılış görselini üretir. Kullanım:

    python tools/make_assets.py "C:/Users/<kullanıcı>/Desktop/nowa"
"""
import os
import sys
from PIL import Image, ImageDraw, ImageFilter, ImageFont

SRC = sys.argv[1] if len(sys.argv) > 1 else os.path.expanduser("~/Desktop/nowa")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "src", "Nova", "Assets")
BG = os.path.join(ASSETS, "Backgrounds")
FONTS = os.path.join(ASSETS, "Fonts")
os.makedirs(BG, exist_ok=True)

GOLD = (214, 182, 122)
GOLD_HI = (240, 214, 160)
INK = (10, 10, 13)


def src(name):
    return Image.open(os.path.join(SRC, name))


def cutout(name, out, max_h=1000):
    im = src(name).convert("RGBA")
    alpha = im.getchannel("A").point(lambda v: 255 if v > 8 else 0)
    im = im.crop(alpha.getbbox())
    if im.height > max_h:
        im = im.resize((round(im.width * max_h / im.height), max_h), Image.LANCZOS)
    im.save(os.path.join(BG, out), optimize=True)
    return im


def thumb(im, out, size=(320, 180)):
    """Ayarlar ekranındaki seçim kartları için dekupe önizlemesi."""
    canvas = Image.new("RGBA", size, INK + (255,))
    glow = Image.new("RGBA", size, (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse((size[0] * 0.4, -size[1] * 0.4, size[0] * 1.2, size[1] * 0.8), fill=(110, 88, 50, 150))
    canvas = Image.alpha_composite(canvas, glow.filter(ImageFilter.GaussianBlur(30)))
    t = im.convert("RGBA")
    scale = size[1] * 1.05 / t.height
    t = t.resize((max(1, round(t.width * scale)), max(1, round(t.height * scale))), Image.LANCZOS)
    canvas.alpha_composite(t, (max(0, size[0] - t.width), size[1] - t.height) if t.width <= size[0] else (0, size[1] - t.height))
    canvas.convert("RGB").save(os.path.join(BG, out), quality=86)


def star(draw, cx, cy, r, fill, thin=0.18):
    pts = []
    import math
    for i in range(8):
        ang = math.pi / 2 * (i // 2) + (math.pi / 4 if i % 2 else 0) - math.pi / 2
        rad = r if i % 2 == 0 else r * thin
        pts.append((cx + rad * math.cos(ang), cy + rad * math.sin(ang)))
    draw.polygon(pts, fill=fill)


def icon(face_src):
    big = 1024
    layers = []
    # Büyük boyutlar: altın halkalı yuvarlak portre
    im = face_src.convert("RGBA")
    box = (782, 0, 1460, 678)
    face = im.crop(box).resize((big, big), Image.LANCZOS)
    base = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    bg = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    ImageDraw.Draw(bg).ellipse((0, 0, big - 1, big - 1), fill=INK + (255,))
    glow = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse((big * 0.25, big * 0.05, big * 0.95, big * 0.75), fill=(120, 96, 55, 110))
    bg = Image.alpha_composite(bg, glow.filter(ImageFilter.GaussianBlur(90)))
    mask = Image.new("L", (big, big), 0)
    ImageDraw.Draw(mask).ellipse((40, 40, big - 41, big - 41), fill=255)
    inner = Image.alpha_composite(bg, face)
    base.paste(inner, (0, 0), mask)
    ring = Image.new("RGBA", (big, big), (0, 0, 0, 0))
    rd = ImageDraw.Draw(ring)
    rd.ellipse((12, 12, big - 13, big - 13), outline=GOLD + (255,), width=34)
    rd.ellipse((44, 44, big - 45, big - 45), outline=GOLD_HI + (120,), width=6)
    base = Image.alpha_composite(base, ring)
    portrait = base

    def small(sz):
        s = 256
        img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
        d = ImageDraw.Draw(img)
        d.rounded_rectangle((0, 0, s - 1, s - 1), radius=58, fill=INK + (255,))
        d.rounded_rectangle((6, 6, s - 7, s - 7), radius=52, outline=GOLD + (200,), width=8)
        star(d, s / 2, s / 2, s * 0.36, GOLD_HI + (255,), thin=0.2)
        return img.resize((sz, sz), Image.LANCZOS)

    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    imgs = [small(s) if s <= 32 else portrait.resize((s, s), Image.LANCZOS) for s in sizes]
    imgs[-1].save(os.path.join(ASSETS, "nova.ico"), sizes=[(s, s) for s in sizes], append_images=imgs[:-1])
    portrait.resize((256, 256), Image.LANCZOS).save(os.path.join(ASSETS, "nova-avatar.png"))
    small(64).save(os.path.join(ASSETS, "nova-star.png"))
    return portrait


def splash(cut):
    w, h = 640, 360
    img = Image.new("RGBA", (w, h), INK + (255,))
    glow = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse((330, -80, 700, 280), fill=(110, 88, 50, 150))
    img = Image.alpha_composite(img, glow.filter(ImageFilter.GaussianBlur(70)))
    c = cut.copy()
    c = c.resize((round(c.width * h / c.height), h), Image.LANCZOS)
    img.alpha_composite(c, (w - c.width + 40, 0))
    shade = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    sd = ImageDraw.Draw(shade)
    for x in range(w):
        a = max(0, min(255, int(255 * (1 - x / (w * 0.62)))))
        sd.line([(x, 0), (x, h)], fill=INK + (a,))
    img = Image.alpha_composite(img, shade)
    d = ImageDraw.Draw(img)
    cinzel = ImageFont.truetype(os.path.join(FONTS, "Cinzel-Bold.ttf"), 64)
    manrope = ImageFont.truetype(os.path.join(FONTS, "Manrope-SemiBold.ttf"), 15)
    x, y = 48, 128
    for ch in "NOVA":
        d.text((x, y), ch, font=cinzel, fill=GOLD_HI)
        x += cinzel.getlength(ch) + 14
    star(d, x + 6, y + 14, 12, GOLD + (255,))
    d.text((52, 212), "R I C H   P R E S E N C E   S T U D I O", font=manrope, fill=(170, 164, 152))
    d.text((52, 300), "Kuruluyor…", font=manrope, fill=(120, 116, 108))
    img.convert("RGB").save(os.path.join(ASSETS, "splash.png"))


if __name__ == "__main__":
    crown = cutout("fb62e1f7-2cba-4423-a7d6-9e84f6649ab8.png", "crown.png")
    thumb(crown, "crown_thumb.jpg")
    silver = cutout("37f97afc-bbb3-437a-8ea7-342d8e0b15ae.png", "silver.png")
    thumb(silver, "silver_thumb.jpg")
    standing = cutout("nowa ayuzawa örn.png", "standing.png")
    thumb(standing, "standing_thumb.jpg")
    for name, out in [
        ("b2f1a83c-1daf-49a7-a48d-da5e483b69b1.png", "amethyst"),
        ("Karanlıkta Altın Taçlı Nowa.png", "noir"),
        ("5d8da883-0203-45b0-803c-23310ab2c0d4.png", "sakura"),
    ]:
        im = src(name).convert("RGBA")
        flat = Image.new("RGBA", im.size, INK + (255,))
        flat.alpha_composite(im)
        flat = flat.convert("RGB")
        if flat.width > 1920:
            flat = flat.resize((1920, round(flat.height * 1920 / flat.width)), Image.LANCZOS)
        flat.save(os.path.join(BG, f"{out}.jpg"), quality=88, optimize=True, progressive=True)
        t = flat.resize((320, round(320 * flat.height / flat.width)), Image.LANCZOS).crop((0, 0, 320, 180))
        t.save(os.path.join(BG, f"{out}_thumb.jpg"), quality=86)
    icon(src("fb62e1f7-2cba-4423-a7d6-9e84f6649ab8.png"))
    splash(crown)
    print("ok")
