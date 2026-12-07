"""生成程序图标 app.ico（深色圆角方块 + 简洁表盘）。用法：python3 make_icon.py 输出路径"""
import sys, math
from PIL import Image, ImageDraw

def draw(size):
    S = size * 4  # 超采样后缩小，边缘更平滑
    im = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    pad = S * 0.04
    d.rounded_rectangle([pad, pad, S - pad, S - pad], radius=S * 0.22, fill=(22, 24, 28, 255))
    c = S / 2
    r = S * 0.30
    w = max(4, int(S * 0.055))
    d.ellipse([c - r, c - r, c + r, c + r], outline=(242, 243, 245, 255), width=w)
    def hand(angle_deg, length, width, color):
        a = math.radians(angle_deg - 90)
        x, y = c + math.cos(a) * length, c + math.sin(a) * length
        d.line([c, c, x, y], fill=color, width=width)
        d.ellipse([x - width / 2, y - width / 2, x + width / 2, y + width / 2], fill=color)
    hand(0, r * 0.62, w, (242, 243, 245, 255))          # 12 点方向
    hand(120, r * 0.48, w, (143, 166, 196, 255))         # 强调色指针
    d.ellipse([c - w * 0.8, c - w * 0.8, c + w * 0.8, c + w * 0.8], fill=(242, 243, 245, 255))
    return im.resize((size, size), Image.LANCZOS)

out = sys.argv[1] if len(sys.argv) > 1 else "app.ico"
sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
big = draw(256)
big.save(out, format="ICO", sizes=[(s, s) for s in sizes], append_images=[draw(s) for s in sizes[:-1]])
draw(256).save(out.replace(".ico", "-preview.png"))
