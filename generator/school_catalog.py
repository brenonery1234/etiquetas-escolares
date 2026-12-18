"""Compose school labels from the local catalogue artwork."""

import json
import os
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont, ImageOps

from school_labels import CATALOG_KINDS, MODEL_DPI, check, digest


# Zones are fractions of the finished canvas, measured after fitting the art.
# Each theme uses its original round artwork and a separate horizontal strip.
THEMES = {
    'lilas': {
        'font': 'georgiab.ttf', 'color': '#422759', 'edge': '#f4e0ff',
        'formats': {
            'grande': ('01.png', (.14, .18, .86, .68)),
            'media': ('06.png', (.08, .13, .92, .66)),
            'redonda': ('05.png', (.18, .27, .85, .72)),
            'fina': ('08.png', (.09, .12, .91, .78)),
            'mini': ('06.png', (.08, .09, .92, .84)),
        },
    },
    'jardim': {
        'font': 'segoeprb.ttf', 'color': '#23443a', 'edge': '#f2fffa',
        'formats': {
            'grande': ('01.png', (.40, .20, .92, .69)),
            'media': ('07.png', (.22, .23, .82, .77)),
            'redonda': ('05.png', (.16, .22, .74, .64)),
            'fina': ('08.png', (.13, .10, .87, .88)),
            'mini': ('08.png', (.07, .08, .93, .92)),
        },
    },
    'espaco': {
        'font': 'arialbd.ttf', 'color': '#ffffff', 'edge': '#1b123b',
        'formats': {
            'grande': ('01.png', (.23, .35, .86, .73)),
            'media': ('07.png', (.23, .13, .81, .74)),
            'redonda': ('04.png', (.13, .32, .85, .72)),
            'fina': ('08.png', (.10, .08, .90, .90)),
            'mini': ('08.png', (.09, .08, .91, .90)),
        },
    },
}


def fit_text(draw, value, font_path, width, height, lines, minimum, maximum, stroke):
    words = value.split()
    candidates = [value]
    if lines == 2:
        candidates.extend(' '.join(words[:i]) + '\n' + ' '.join(words[i:])
                          for i in range(1, len(words)))
    for size in range(min(maximum, round(height * 1.24)), minimum - 1, -1):
        font = ImageFont.truetype(str(font_path), size)
        spacing = max(2, size // 9)
        fits = []
        for candidate in candidates:
            box = draw.multiline_textbbox((0, 0), candidate, font=font, spacing=spacing,
                                          align='center', stroke_width=stroke)
            if box[2] - box[0] <= width and box[3] - box[1] <= height:
                fits.append((candidate, box))
        if fits:
            candidate, box = min(fits, key=lambda pair: (pair[0].count('\n'), pair[1][2] - pair[1][0]))
            return candidate, font, spacing, box
    raise ValueError('O texto ficou pequeno demais. Encurte o nome ou a turma e gere a prévia novamente.')


def place_text(draw, value, font_path, rect, style, lines, minimum, maximum=180):
    x0, y0, x1, y1 = rect
    stroke = 2 if style['color'] == '#ffffff' else 1
    content, font, spacing, box = fit_text(
        draw, value, font_path, x1 - x0, y1 - y0, lines, minimum, maximum, stroke)
    draw.multiline_text(((x0 + x1 - box[0] - box[2]) / 2,
                         (y0 + y1 - box[1] - box[3]) / 2), content, font=font,
                        fill=style['color'], align='center', spacing=spacing,
                        stroke_width=stroke, stroke_fill=style['edge'])
    return font.size


def compose_catalog_model(request, output):
    data = check(request)
    kind = request['kind']
    w_mm, h_mm, shape = next((w, h, shape) for id_, w, h, _, shape in CATALOG_KINDS if id_ == kind)
    width, height = (round(mm * MODEL_DPI / 25.4) for mm in (w_mm, h_mm))
    theme_dir = Path(request['catalog_root']) / data['theme']
    if data['theme'] in THEMES:
        style = THEMES[data['theme']]
        file, zone = style['formats'][kind]
    else:
        recipe = json.loads((theme_dir / 'recipe.json').read_text(encoding='utf-8'))
        options = recipe['formats'][kind]
        file, zone = options['file'], options['zone']
        style = dict(font=recipe['font'], color='#ffffff', edge='#20182b') if options['light_text'] else dict(
            font=recipe['font'], color='#211b2c', edge='#ffffff')
    with Image.open(theme_dir / file) as source:
        art = ImageOps.fit(source.convert('RGBA'), (width, height), Image.Resampling.LANCZOS)
        art = Image.alpha_composite(Image.new('RGBA', (width, height), 'white'), art)

    draw = ImageDraw.Draw(art)
    x0, y0, x1, y1 = [round(f * size) for f, size in zip(zone, (width, height, width, height))]
    font_path = Path(os.environ.get('WINDIR', 'C:/Windows')) / 'Fonts' / style['font']
    if not font_path.is_file():
        raise ValueError('Fonte local do catálogo não encontrada: ' + style['font'])
    compact = kind in ('fina', 'mini')
    name = data['short_name'] if compact else data['name']
    grade = data['class_name']
    grade_top = y0 + round((y1 - y0) * .66) if grade else y1
    name_size = place_text(draw, name, font_path, (x0, y0, x1, grade_top - 2),
                           style, 1 if compact else 2, 26)
    if grade:
        place_text(draw, grade, font_path, (x0, grade_top, x1, y1),
                   style, 1, 23, max(23, round(name_size * .67)))

    mask = Image.new('L', (width, height))
    mask_draw = ImageDraw.Draw(mask)
    bounds = (0, 0, width - 1, height - 1)
    if shape == 'circle':
        mask_draw.ellipse(bounds, fill=255)
    else:
        radius = round(min(3.0, h_mm * .35) * MODEL_DPI / 25.4)
        mask_draw.rounded_rectangle(bounds, radius=radius, fill=255)
    art.putalpha(mask)
    output.parent.mkdir(parents=True, exist_ok=True)
    art.save(output, format='PNG', optimize=True)
    return {'kind': kind, 'width_mm': w_mm, 'height_mm': h_mm,
            'pixels': [width, height], 'sha256': digest(output)}
