# /// script
# requires-python = ">=3.11"
# dependencies = ["fonttools==4.69.1", "skia-pathops==0.9.2"]
# ///
"""Rebuild with uv run build-icons.py. Normal Windows builds use the checked-in font."""
from io import BytesIO
from pathlib import Path
import sys
import re
import pathops
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.cu2quPen import Cu2QuPen
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.svgLib import SVGPath

root = Path(__file__).resolve().parent
assets = root / "Assets" / "IconPacks"
source = (root / "Views" / "IconPack.cs").read_text(encoding="utf-8")
pairs = re.findall(r'\["\\u([A-F0-9]{4})"\] = "([\w-]+)"', source)
cmap = {int(code, 16): name for code, name in pairs}
assert cmap and len(cmap) == len(pairs)
glyphs = {".notdef": TTGlyphPen(None).glyph()}
metrics = {".notdef": (1200, 0)}
for name in sorted(set(cmap.values())):
    path = pathops.Path()
    SVGPath(str(assets / "Default" / f"{name}.svg")).draw(path.getPen())
    # Lucide 24x24, 2px rounded stroke. Merge intersections before converting
    # the outlines so that the font rasterizer never punches holes at joins.
    path.stroke(2, pathops.LineCap.ROUND_CAP, pathops.LineJoin.ROUND_JOIN, 4)
    path.convertConicsToQuads(0.005)
    path.simplify()
    path = path.transform(50, 0, 0, -50, 0, 1050)
    pen = TTGlyphPen(None)
    path.draw(Cu2QuPen(pen, max_err=0.5))
    glyphs[name] = pen.glyph()
    assert glyphs[name].numberOfContours > 0
    metrics[name] = (1200, round(path.bounds[0]))

font = FontBuilder(1200, isTTF=True)
font.setupGlyphOrder(list(glyphs))
font.setupCharacterMap(cmap)
font.setupGlyf(glyphs)
font.setupHorizontalMetrics(metrics)
font.setupHorizontalHeader(ascent=1050, descent=-150)
font.setupNameTable(dict(familyName="SPCM Default", styleName="Regular",
                         uniqueFontIdentifier="SPCMDefault-Regular-1.0",
                         fullName="SPCM Default", psName="SPCMDefault-Regular",
                         licenseDescription=(assets / "Default/LICENSE.txt").read_text(encoding="utf-8").replace("\r\n", "\n")))
font.setupOS2(sTypoAscender=1050, sTypoDescender=-150, usWinAscent=1050, usWinDescent=150)
font.setupPost()
font.font.recalcTimestamp = False
font.font["head"].created = font.font["head"].modified = 3800000000
result = BytesIO()
font.save(result)
target = assets / "Default.ttf"
for page in [root / "MainWindow.xaml", *(root / "Views").glob("*.xaml")]:
    for icon in re.findall(r"<FontIcon [^>]+>", page.read_text(encoding="utf-8")):
        code = re.search(r"&#x([A-F0-9]{4});", icon)
        if code and "ManagerIcons" in icon and int(code[1], 16) not in cmap:
            raise ValueError(f"{page.name}: unmapped {icon}")
if "--check" in sys.argv:
    if target.read_bytes() != result.getvalue():
        raise SystemExit("Rebuild Default.ttf with uv run build-icons.py")
else:
    target.write_bytes(result.getvalue())
print(f"{len(cmap)} mappings, {len(glyphs)-1} icons")
