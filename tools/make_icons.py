"""从 WPF 应用图标生成 Shell 扩展菜单图标资源。

用法：python tools/make_icons.py
"""
from pathlib import Path
import shutil
import struct

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
SRC_ICO = ROOT / "src" / "SimpleZip" / "Assets" / "app.ico"
EXPLORER = ROOT / "7zip" / "CPP" / "7zip" / "UI" / "Explorer"


def save_bmp32(path, image):
    """写 16x16 32bpp BI_RGB BMP（保留 alpha，底边在上）。"""
    image = image.convert("RGBA")
    w, h = image.size
    pixels = image.load()
    row_stride = w * 4
    pixel_data = bytearray()
    # BMP 像素从底行到顶行，通道顺序 B, G, R, A
    for y in range(h - 1, -1, -1):
        for x in range(w):
            r, g, b, a = pixels[x, y]
            if a == 0:
                r = g = b = 0
            pixel_data += bytes((b, g, r, a))
    image_size = row_stride * h
    file_header = struct.pack("<2sIHHI", b"BM", 14 + 40 + image_size, 0, 0, 54)
    info_header = struct.pack(
        "<IiiHHIIiiII",
        40, w, h, 1, 32, 0, image_size, 3780, 3780, 0, 0
    )
    Path(path).write_bytes(file_header + info_header + bytes(pixel_data))


def main():
    # 7-zip.dll 的 IDI_ICON：与 WPF 应用图标保持一致
    shutil.copyfile(SRC_ICO, EXPLORER / "SimpleZip.ico")

    # 资源管理器菜单项图标：16x16 32bpp BMP（透明背景）
    icon = Image.open(SRC_ICO)
    icon.size = (16, 16)
    icon = icon.convert("RGBA")
    save_bmp32(EXPLORER / "MenuLogo.bmp", icon)

    print(f"updated {EXPLORER / 'SimpleZip.ico'}")
    print(f"updated {EXPLORER / 'MenuLogo.bmp'} ({icon.size[0]}x{icon.size[1]} 32bpp)")


if __name__ == "__main__":
    main()