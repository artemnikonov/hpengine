#!/usr/bin/env python3
# The launchers' framed game shots (DECISIONS 2026-12-17 "Launcher redesign: direction A"): each tab's set from
# public/images, the letterbox bars cut off, cropped to the frame's aspect (404 x 456) centred on the picture's subject
# (CENTRE: a fraction of the width, chosen per picture; one shared position cut the subjects of several pictures) and written as <game>-<name>.jpg here. Both launchers ship these files (make_launcher.sh,
# launcher/Desktop/HPEngineLauncher.csproj); run again after a picture in public/images changes.
import os, sys
from PIL import Image

SETS = {
    "hp1": ["mirror-of-erised", "library", "great-staircase-hall", "norbert-charlie-moon"],
    "hp2": ["hp2-dueling-club", "hp2-tom-riddle", "hp2-lockhart-corridor", "hp2-great-hall-students"],
    "hp3": ["hp3-hagrid-buckbeak", "hp3-express-viaduct", "hp3-boggart-dementor", "hp3-castle-facade"],
}
FRAME = (404, 456)
CENTRE = {
    "mirror-of-erised": .53, "library": .40, "great-staircase-hall": .55, "norbert-charlie-moon": .72,
    "hp2-dueling-club": .53, "hp2-tom-riddle": .43, "hp2-lockhart-corridor": .64, "hp2-great-hall-students": .53,
    "hp3-hagrid-buckbeak": .62, "hp3-express-viaduct": .79, "hp3-boggart-dementor": .55, "hp3-castle-facade": .48,
}
here = os.path.dirname(os.path.abspath(__file__))
src = os.path.join(here, "..", "..", "public", "images")

def bars(im):
    # rows at the top and bottom whose brightest pixel is near black: the letterbox
    g = im.convert("L"); w, h = g.size
    dark = lambda y: max(g.crop((0, y, w, y + 1)).getdata()) < 12
    top = 0
    while top < h // 3 and dark(top): top += 1
    bot = h
    while bot > h - h // 3 and dark(bot - 1): bot -= 1
    return top, bot

for game, names in SETS.items():
    for n in names:
        im = Image.open(os.path.join(src, n + ".jpg")).convert("RGB")
        top, bot = bars(im)
        h = bot - top; w = round(h * FRAME[0] / FRAME[1])
        x = min(max(round(CENTRE[n] * im.width - w / 2), 0), im.width - w)
        out = im.crop((x, top, x + w, bot))
        name = n if n.startswith(game) else f"{game}-{n}"
        out.save(os.path.join(here, name + ".jpg"), quality=86, optimize=True, progressive=True)
        print(name, out.size, f"bars {top}/{im.height - bot}")
