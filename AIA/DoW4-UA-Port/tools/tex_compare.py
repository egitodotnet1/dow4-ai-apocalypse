"""Old vs new crop, one map per picture: left = old (Lanczos to new size), right = new. Shown at 2x.
usage: python -I tex_compare.py OLD.png NEW.png OUT.png x y w   (x,y,w in NEW pixels)"""
import sys
from PIL import Image, ImageDraw
o, n, out = sys.argv[1:4]; x, y, w = map(int, sys.argv[4:7])
N = Image.open(n).convert("RGB"); O = Image.open(o).convert("RGB").resize(N.size, Image.Resampling.LANCZOS)
c = (x, y, x + w, y + w); Z = 2 * w
im = Image.new("RGB", (2 * Z + 8, Z + 20), (30, 30, 30))
im.paste(O.crop(c).resize((Z, Z), Image.Resampling.NEAREST), (0, 20)); im.paste(N.crop(c).resize((Z, Z), Image.Resampling.NEAREST), (Z + 8, 20))
d = ImageDraw.Draw(im); d.text((4, 4), "OLD (smooth-resized)", fill=(255, 255, 255)); d.text((Z + 12, 4), "NEW", fill=(255, 255, 255))
im.save(out)
