"""Build the optional Unicode outlines from Google Fonts Noto Sans SC.
Run with fonttools==4.69.1 and NotoSansSC[wght].ttf as the first argument.
https://github.com/google/fonts/tree/main/ofl/notosanssc
Copyright 2014-2021 Adobe. The derived glyph data is distributed under OFL.txt.
"""
import hashlib
from pathlib import Path
import struct
import sys
import zlib

from fontTools.pens.basePen import BasePen
from fontTools.ttLib import TTFont


class Outline(BasePen):
    def __init__(self, glyphs):
        super().__init__(glyphs)
        self.ops = []

    def add(self, op, *points):
        self.ops.extend(str(round(v)) for pt in points for v in pt)
        self.ops.append(op)

    def _moveTo(self, p):
        self.add('m', p)

    def _lineTo(self, p):
        self.add('l', p)

    def _curveToOne(self, p, q, r):
        self.add('c', p, q, r)

    def _closePath(self):
        self.ops.append('h')


def build(source, target):
    if hashlib.sha256(source.read_bytes()).hexdigest() != 'a3041811a78c361b1de50f953c805e0244951c21c5bd412f7232ef0d899af0da':
        raise ValueError('Unexpected font revision')
    font = TTFont(source)
    assert font['head'].unitsPerEm == 1000
    glyphs = font.getGlyphSet(location={'wght': 400})
    with target.open('wb') as stream:
        for code, name in sorted(font.getBestCmap().items()):
            if code < 0x80 or 0xd800 <= code <= 0xf8ff:
                continue
            glyph = glyphs[name]
            pen = Outline(glyphs)
            glyph.draw(pen)
            if not pen.ops:
                continue
            width = round(glyph.width)
            path = f"{width} 0 d0 {' '.join(pen.ops)} f\n"
            compressed = zlib.compress(path.encode('ascii'))
            stream.write(struct.pack('<iHi', code, width, len(compressed)))
            stream.write(compressed)


if __name__ == '__main__':
    build(Path(sys.argv[1]), Path(__file__).with_name('Fallback.glyphs'))
