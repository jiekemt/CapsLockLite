# -*- coding: utf-8 -*-
"""Builds the shipped icons from assets/logo-option-1.png (the chosen star-ring mark)."""
import os
import numpy as np
from PIL import Image

OUT = os.path.dirname(os.path.abspath(__file__))
src = Image.open(os.path.join(OUT, "logo-option-1.png")).convert("RGBA")
if src.size != (1024, 1024):
    src = src.resize((1024, 1024), Image.LANCZOS)


def clear_rgb(img, rgb):
    """Give fully transparent pixels the tile colour so unpremultiplied resizes cannot fringe."""
    arr = np.array(img)
    mask = arr[..., 3] == 0
    arr[mask, 0] = rgb[0]; arr[mask, 1] = rgb[1]; arr[mask, 2] = rgb[2]
    return Image.fromarray(arr, "RGBA")


def resize_rgba(img, size):
    arr = np.asarray(img).astype(np.float32) / 255.0
    a = arr[..., 3:4]
    prem = arr[..., :3] * a
    chans = []
    for c in range(3):
        ch = Image.fromarray(prem[..., c].astype(np.float32), mode="F").resize((size, size), Image.LANCZOS)
        chans.append(np.asarray(ch))
    al = Image.fromarray(arr[..., 3].astype(np.float32), mode="F").resize((size, size), Image.LANCZOS)
    al = np.clip(np.asarray(al), 0, 1)
    rgb = np.stack(chans, axis=-1)
    rgb = np.where(al[..., None] > 1e-6, rgb / np.maximum(al[..., None], 1e-6), 0)
    out = np.concatenate([np.clip(rgb, 0, 1), al[..., None]], axis=-1)
    return Image.fromarray((np.clip(out, 0, 1) * 255.0 + 0.5).astype(np.uint8), "RGBA")


# ---- light-theme icon: graphite tile, ivory mark (same as the source) ----
light = clear_rgb(src, (24, 29, 40))
resize_rgba(light, 256).save(os.path.join(OUT, "logo.png"))
light.save(os.path.join(OUT, "app.ico"), format="ICO",
           sizes=[(s, s) for s in (16, 24, 32, 48, 64, 128, 256)])

# ---- dark-theme counterpart: porcelain tile, graphite mark ----
# Tile becomes a light gradient (top-left brighter than bottom-right); the mark
# becomes the same graphite as the original tile. Luminance drives the blend so
# antialiased edges keep their coverage and stay smooth.
arr = np.asarray(src).astype(np.float32) / 255.0
rgb = arr[..., :3]
al = arr[..., 3]
lum = rgb.mean(axis=-1)
h, w = lum.shape
yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
t = np.clip(0.62 * (yy / (h - 1)) + 0.38 * (xx / (w - 1)), 0.0, 1.0)
tile_top = np.array([251, 252, 254], dtype=np.float32)
tile_bottom = np.array([222, 228, 237], dtype=np.float32)
tile = tile_top[None, None, :] * (1 - t[..., None]) + tile_bottom[None, None, :] * t[..., None]
mark = np.array([17, 19, 24], dtype=np.float32)
# Tile pixels sit below ~0.2 luminance, the mark above ~0.9; the gap is the
# antialiased boundary coverage.
m = np.clip((lum - 0.22) / (0.86 - 0.22), 0.0, 1.0)
out_rgb = tile * (1 - m[..., None]) + mark[None, None, :] * m[..., None]
# out_rgb is still in 0..255 here; normalize before packing the RGBA bytes.
dark_arr = np.concatenate([np.clip(out_rgb / 255.0, 0, 1), al[..., None]], axis=-1)
dark = Image.fromarray((dark_arr * 255.0 + 0.5).astype(np.uint8), "RGBA")
dark = clear_rgb(dark, (226, 232, 240))
resize_rgba(dark, 256).save(os.path.join(OUT, "logo-dark.png"))
dark.save(os.path.join(OUT, "app-dark.ico"), format="ICO",
          sizes=[(s, s) for s in (16, 24, 32, 48, 64, 128, 256)])

print("icons written")
for n in ("app.ico", "app-dark.ico", "logo.png", "logo-dark.png", "logo-option-1.png"):
    p = os.path.join(OUT, n)
    im = Image.open(p)
    print(n, os.path.getsize(p), im.size, im.mode, getattr(im, "ico", None) and sorted(im.ico.sizes()))
