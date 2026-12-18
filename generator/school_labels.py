"""Cartelas escolares de vinil: impressão e meio-corte vetorial no mesmo gabarito.

Uso: python school_labels.py pedido.json pasta-de-saida
Não envia trabalho à impressora nem à plotter.
"""

import hashlib
import json
import math
import re
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageFont, ImageOps
from reportlab.lib import colors
from reportlab.lib.utils import ImageReader
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.pdfgen import canvas
from school_native_cut import plan_for_entries, serialize as serialize_native_cut
from school_native_cut import importable_plotter_file


MM = 72 / 25.4
PAGE_W, PAGE_H = 540.0, 1000.0  # Limites do PDF que entra na plotter
EDGE = 22.0  # C24: 11 mm for L marks, plus space above for the feed triangle
LABEL_GAP = 2.0
GROUP_GAP = 8.0
PRINT_FILE = 'impressao-escolar.pdf'
CUT_FILE = 'faca-escolar.pdf'
NATIVE_CUT_FILE = 'faca-escolar.Cut'
IMPORT_CUT_FILE = 'faca-escolar-signmaster.plt'

KINDS = (
    ('grande', 70.0, 40.0, 4, 'roundrect'),
    ('media', 50.0, 20.0, 8, 'roundrect'),
    ('redonda', 35.0, 35.0, 4, 'circle'),
    ('fina', 40.0, 8.0, 14, 'roundrect'),
    ('mini', 25.0, 8.0, 20, 'roundrect'),
)
KIND_MAP = {kind: (w, h, shape) for kind, w, h, _, shape in KINDS}
CATALOG_THEMES = {'lilas', 'jardim', 'espaco'}


def is_catalog_theme(theme):
    return theme in CATALOG_THEMES or re.fullmatch(r'C?[FM][0-9]{2}', theme) is not None


CATALOG_KINDS = tuple((kind, w, {'fina': 12.0, 'mini': 10.0}.get(kind, h), count, shape)
                      for kind, w, h, count, shape in KINDS)
MODEL_DPI = 300

THEMES = {
    'arco-iris': ('#FFF0F6', '#C52E82', '#FFE0A8'),
    'espaco': ('#E8F1FF', '#20539D', '#C5D8FA'),
    'natureza': ('#ECF8E6', '#367948', '#C9EABF'),
    'esportes': ('#EFF4FF', '#29549D', '#D6E4FC'),
    'classico': ('#FFFFFF', '#333E50', '#E7ECF2'),
}


def digest(path):
    with open(path, 'rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest().upper()


def load_font():
    candidates = (
        (Path('C:/Windows/Fonts/arial.ttf'), Path('C:/Windows/Fonts/arialbd.ttf')),
        (Path('/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf'),
         Path('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf')),
    )
    for regular, bold in candidates:
        if regular.exists() and bold.exists():
            pdfmetrics.registerFont(TTFont('SchoolRegular', str(regular)))
            pdfmetrics.registerFont(TTFont('SchoolBold', str(bold)))
            return
    raise ValueError('Fonte Arial/DejaVu não encontrada para gerar texto vetorial.')


def check(data):
    name = str(data.get('name', '')).strip()
    short = str(data.get('short_name', '')).strip() or (name.split()[0] if name else '')
    grade = str(data.get('class_name', '')).strip()
    job = str(data.get('job_name', '')).strip()
    theme = str(data.get('theme', 'arte-aprovada')).strip()
    kit = int(data.get('kit', 0))
    if not 1 <= len(name) <= 80 or not 1 <= len(short) <= 30 or len(grade) > 40 or len(job) > 80:
        raise ValueError('Confira nome, nome curto, turma e identificação do trabalho.')
    if kit not in (50, 100, 200):
        raise ValueError('Escolha o kit Inicial (50), Padrão (100) ou Completo (200).')
    if theme != 'arte-aprovada' and not is_catalog_theme(theme):
        raise ValueError('Tema não reconhecido.')
    photo = str(data.get('photo_path', '')).strip()
    if not photo:
        raise ValueError('Escolha a arte aprovada pelo cliente antes de gerar o kit.')
    if photo:
        source = Path(photo)
        if not source.is_file() or source.stat().st_size > 64 * 1024 * 1024:
            raise ValueError('Escolha JPG/PNG de até 64 MB para a foto ou ilustração.')
        with Image.open(source) as image:
            if image.width * image.height > 64_000_000:
                raise ValueError('Foto ou ilustração excede 64 milhões de pixels.')
            image.verify()
    return dict(name=name, short_name=short, class_name=grade, job_name=job,
                theme=theme, kit=kit, photo_path=photo,
                name_in_art=bool(data.get('name_in_art', False)))


def placements(kit, kinds=KINDS):
    # Each size occupies its own band. Try all useful widths and retain the
    # smallest sheet area, subject to the C24's 54 cm useful width.
    candidates = []
    for target_width in range(200, int(PAGE_W) + 1):
        groups = []
        for kind, w, h, base, shape in kinds:
            count = base * kit // 50
            capacity = max(1, int((target_width - 2 * EDGE + LABEL_GAP) // (w + LABEL_GAP)))
            rows = math.ceil(count / capacity)
            max_row = math.ceil(count / rows)
            groups.append((kind, w, h, shape, count, rows, max_row))
        width = max(2 * EDGE + max_row * w + (max_row - 1) * LABEL_GAP
                    for _, w, _, _, _, _, max_row in groups)
        height = 2 * EDGE + GROUP_GAP * (len(groups) - 1) + sum(
            rows * h + (rows - 1) * LABEL_GAP for _, _, h, _, _, rows, _ in groups)
        if width <= PAGE_W and height <= PAGE_H:
            candidates.append((width * height, height, width, groups))
    if not candidates:
        raise ValueError('O kit não cabe na largura útil da plotter.')
    _, height, width, groups = min(candidates)
    result = []
    y = EDGE
    for kind, w, h, shape, count, rows, _ in groups:
        quotient, extra = divmod(count, rows)
        for row in range(rows):
            row_count = quotient + (row < extra)
            row_width = row_count * w + (row_count - 1) * LABEL_GAP
            x0 = (width - row_width) / 2
            for column in range(row_count):
                result.append(dict(kind=kind, x=x0 + column * (w + LABEL_GAP), y=y,
                                   width=w, height=h, shape=shape))
            y += h + (LABEL_GAP if row < rows - 1 else 0)
        if kind != kinds[-1][0]:
            y += GROUP_GAP
    if len(result) != kit or abs(y + EDGE - height) > .001:
        raise ValueError('A quantidade montada não bate com o kit.')
    return result, width, height


def fit_size(text, maximum_pt, minimum_pt, width_mm):
    available = width_mm * MM
    size = maximum_pt
    while size >= minimum_pt and pdfmetrics.stringWidth(text, 'SchoolBold', size) > available:
        size -= .2
    if size < minimum_pt:
        raise ValueError(f'O texto “{text}” não cabe na etiqueta pequena. Informe um nome curto.')
    return size


def draw_marks(pdf, page_width, page_height, plan):
    pdf.setStrokeColor(colors.black)
    pdf.setLineWidth(.5 * MM)
    for stroke in plan.strokes:
        path = pdf.beginPath()
        path.moveTo(stroke[0][0] * MM, (page_height - stroke[0][1]) * MM)
        for x, y in stroke[1:]:
            path.lineTo(x * MM, (page_height - y) * MM)
        pdf.drawPath(path)
    # Feed direction marker used by the existing C24/SignMaster job.
    middle = page_width / 2
    y = plan.origin_mm[1] - 7.5 + 3.464
    triangle = pdf.beginPath()
    triangle.moveTo((middle - 2) * MM, (page_height - y) * MM)
    triangle.lineTo((middle + 2) * MM, (page_height - y) * MM)
    triangle.lineTo(middle * MM, (page_height - y + 3.464) * MM)
    triangle.close()
    pdf.drawPath(triangle, fill=1, stroke=0)


def card_x(column):
    return CARD_LEFT + column * (CARD_W + CARD_GAP)


def draw_card_guides(pdf, column, offset=0):
    x = offset + card_x(column)
    y = CARD_TOP
    pdf.setStrokeColor(colors.HexColor('#828282'))
    pdf.setLineWidth(.15 * MM)
    for px in (x, x + CARD_W):
        for py in (y, y + CARD_H):
            bottom = PAGE_H - py
            direction_x = -1 if px == x else 1
            direction_y = 1 if py == y else -1
            pdf.line((px + direction_x * 2) * MM, bottom * MM,
                     (px + direction_x * 7) * MM, bottom * MM)
            pdf.line(px * MM, (bottom + direction_y * 2) * MM,
                     px * MM, (bottom + direction_y * 7) * MM)


def motif(pdf, theme, cx, cy, radius, accent):
    pdf.setStrokeColor(accent)
    pdf.setFillColor(accent)
    if theme == 'espaco':
        path = pdf.beginPath()
        for i in range(10):
            angle = -math.pi / 2 + i * math.pi / 5
            r = radius if i % 2 == 0 else radius * .48
            x, y = cx + math.cos(angle) * r, cy + math.sin(angle) * r
            (path.moveTo if i == 0 else path.lineTo)(x, y)
        path.close(); pdf.drawPath(path, fill=1, stroke=0)
    elif theme == 'natureza':
        pdf.ellipse(cx - radius, cy - radius / 2, cx + radius, cy + radius / 2, fill=1, stroke=0)
        pdf.setStrokeColor(colors.white); pdf.line(cx - radius * .7, cy - radius * .25,
                                                   cx + radius * .7, cy + radius * .25)
    elif theme == 'esportes':
        pdf.circle(cx, cy, radius, fill=0, stroke=1)
        pdf.line(cx - radius, cy, cx + radius, cy)
        pdf.line(cx, cy - radius, cx, cy + radius)
    elif theme == 'arco-iris':
        for factor in (1, .73, .46):
            pdf.setLineWidth(max(.4 * MM, radius * .11))
            pdf.arc(cx - radius * factor, cy - radius * factor,
                    cx + radius * factor, cy + radius * factor, 0, 180)
    else:
        pdf.circle(cx, cy, radius * .65, fill=1, stroke=0)


def draw_picture(pdf, reader, theme, x, y, diameter, accent):
    cx, cy = x + diameter / 2, y + diameter / 2
    if reader is None:
        motif(pdf, theme, cx, cy, diameter * .28, accent)
        return
    pdf.saveState()
    clip = pdf.beginPath(); clip.circle(cx, cy, diameter / 2)
    pdf.clipPath(clip, stroke=0)
    pdf.drawImage(reader, x, y, diameter, diameter, mask='auto')
    pdf.restoreState()
    pdf.setStrokeColor(accent); pdf.setLineWidth(.35 * MM)
    pdf.circle(cx, cy, diameter / 2, fill=0, stroke=1)


def model_variants(source):
    """Preserva a imagem inteira e completa bordas com uma versão desfocada."""
    variants = {}
    for kind, w, h, _, _ in KINDS:
        size = (max(200, round(w * 300 / 25.4)), max(100, round(h * 300 / 25.4)))
        backdrop = ImageOps.fit(source, size, method=Image.Resampling.LANCZOS)
        backdrop = backdrop.filter(ImageFilter.GaussianBlur(max(3, size[0] // 35)))
        if kind in ('mini', 'fina'):
            # Estreitas demais para uma miniatura útil: mantêm as cores da arte.
            variants[kind] = ImageReader(backdrop)
            continue
        foreground = ImageOps.contain(source, size, method=Image.Resampling.LANCZOS)
        backdrop.paste(foreground, ((size[0] - foreground.width) // 2,
                                    (size[1] - foreground.height) // 2))
        variants[kind] = ImageReader(backdrop)
    return variants


def draw_approved_label(pdf, entry, data, variants):
    w, h = entry['width'], entry['height']
    x = card_x(entry['card'] % 3) + entry['x']
    y = PAGE_H - CARD_TOP - entry['y'] - h
    pdf.saveState()
    clip = pdf.beginPath()
    if entry['shape'] == 'circle':
        clip.circle((x + w / 2) * MM, (y + h / 2) * MM, w / 2 * MM)
    else:
        clip.roundRect(x * MM, y * MM, w * MM, h * MM, min(3.0, h * .35) * MM)
    pdf.clipPath(clip, stroke=0)
    pdf.drawImage(variants[entry['kind']], x * MM, y * MM, w * MM, h * MM)
    pdf.restoreState()


def draw_label(pdf, entry, data, picture):
    w, h = entry['width'], entry['height']
    x = card_x(entry['card'] % 3) + entry['x']
    y = PAGE_H - CARD_TOP - entry['y'] - h
    theme = data['theme']
    bg, accent_hex, soft = (colors.HexColor(v) for v in THEMES[theme])
    r = min(3.0, h * .35)
    pdf.setFillColor(bg)
    if entry['shape'] == 'circle':
        pdf.circle((x + w / 2) * MM, (y + h / 2) * MM,
                   (w / 2 + 1) * MM, fill=1, stroke=0)
    else:
        pdf.roundRect((x - 1) * MM, (y - 1) * MM, (w + 2) * MM,
                      (h + 2) * MM, (r + 1) * MM, fill=1, stroke=0)
    pdf.setStrokeColor(accent_hex); pdf.setLineWidth(.35 * MM)
    if entry['shape'] == 'circle':
        pdf.circle((x + w / 2) * MM, (y + h / 2) * MM,
                   (w / 2 - 1.3) * MM, fill=0, stroke=1)
    else:
        pdf.roundRect((x + .9) * MM, (y + .9) * MM,
                      (w - 1.8) * MM, (h - 1.8) * MM, r * MM, fill=0, stroke=1)

    kind = entry['kind']
    if kind in ('mini', 'fina'):
        label = data['short_name'] if kind == 'mini' else data['name']
        width = w - 3.6
        size = fit_size(label, 6.4 if kind == 'mini' else 7.0, 4.6, width)
        pdf.setFillColor(accent_hex); pdf.setFont('SchoolBold', size)
        pdf.drawCentredString((x + w / 2) * MM, (y + h / 2) * MM - size * .34, label)
        return

    if kind == 'redonda':
        draw_picture(pdf, picture, theme, (x + (w - 12) / 2) * MM,
                     (y + 16) * MM, 12 * MM, accent_hex)
        size = fit_size(data['short_name'], 8.0, 5.0, w - 9)
        pdf.setFillColor(accent_hex); pdf.setFont('SchoolBold', size)
        pdf.drawCentredString((x + w / 2) * MM, (y + 10) * MM, data['short_name'])
        return

    picture_mm = 12 if kind == 'media' else 24
    left_mm = x + 3
    picture_bottom_mm = y + (h - picture_mm) / 2
    draw_picture(pdf, picture, theme, left_mm * MM, picture_bottom_mm * MM,
                 picture_mm * MM, accent_hex)
    text_left = left_mm + picture_mm + 2
    text_width = x + w - 3 - text_left
    size = fit_size(data['name'], 8.5 if kind == 'media' else 14.0,
                    5.0 if kind == 'media' else 7.0, text_width)
    pdf.setFillColor(accent_hex); pdf.setFont('SchoolBold', size)
    pdf.drawString(text_left * MM, (y + h * (.53 if kind == 'media' else .57)) * MM,
                   data['name'])
    if data['class_name']:
        small = min(6.5 if kind == 'media' else 9.0,
                    fit_size(data['class_name'], 6.5 if kind == 'media' else 9.0,
                             4.5, text_width))
        pdf.setFont('SchoolRegular', small)
        pdf.drawString(text_left * MM, (y + h * (.25 if kind == 'media' else .30)) * MM,
                       data['class_name'])


def draw_cut(pdf, entry, page_height):
    w, h = entry['width'], entry['height']
    x = entry['x']
    y = page_height - entry['y'] - h
    pdf.setStrokeColor(colors.HexColor('#FF00FF'))
    pdf.setLineWidth(.12 * MM)
    if entry['shape'] == 'circle':
        pdf.circle((x + w / 2) * MM, (y + h / 2) * MM,
                   (w / 2) * MM, fill=0, stroke=1)
    else:
        pdf.roundRect(x * MM, y * MM, w * MM, h * MM,
                      min(3.0, h * .35) * MM, fill=0, stroke=1)


def school_font(size, bold=True):
    candidates = ['C:/Windows/Fonts/arialbd.ttf' if bold else 'C:/Windows/Fonts/arial.ttf',
                  '/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf' if bold else
                  '/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf']
    for path in candidates:
        if Path(path).exists():
            return ImageFont.truetype(path, size)
    raise ValueError('Fonte Arial/DejaVu não encontrada para o modelo escolar.')


def fit_pil_font(draw, text, max_size, min_size, available):
    for size in range(max_size, min_size - 1, -1):
        font = school_font(size)
        if draw.textbbox((0, 0), text, font=font)[2] <= available:
            return font
    raise ValueError('O nome não cabe neste modelo. Use um nome curto menor.')


def compose_model(request, output):
    data = check(request)
    kind = str(request.get('kind', ''))
    if kind not in KIND_MAP:
        raise ValueError('Tamanho escolar desconhecido.')
    source_path = Path(str(request.get('background_path', '')))
    if not source_path.is_file() or source_path.stat().st_size > 20 * 1024 * 1024:
        raise ValueError('Imagem de IA ausente ou acima de 20 MB.')
    w_mm, h_mm, shape = KIND_MAP[kind]
    width = round(w_mm * MODEL_DPI / 25.4)
    height = round(h_mm * MODEL_DPI / 25.4)
    with Image.open(source_path) as image:
        if image.width * image.height > 40_000_000:
            raise ValueError('Imagem da IA acima do limite de pixels.')
        rgba = image.convert('RGBA')
        base = Image.new('RGBA', rgba.size, 'white')
        base.alpha_composite(rgba)
        source = base.convert('RGB')
    # A arte enviada já contém o texto. Nenhum painel ou nome é acrescentado.
    # A faixa central da resposta da API (3:1) vira a etiqueta física estreita.
    result = ImageOps.fit(source, (width, height), method=Image.Resampling.LANCZOS).convert('RGBA')
    if shape == 'circle':
        mask = Image.new('L', (width, height), 0)
        ImageDraw.Draw(mask).ellipse((0, 0, width - 1, height - 1), fill=255)
        result.putalpha(mask)
    else:
        mask = Image.new('L', (width, height), 0)
        ImageDraw.Draw(mask).rounded_rectangle((0, 0, width - 1, height - 1),
                                               radius=round(min(width, height) * .11), fill=255)
        result.putalpha(mask)
    output = Path(output)
    output.parent.mkdir(parents=True, exist_ok=True)
    result.save(output, format='PNG', optimize=True)
    return {'kind': kind, 'width_mm': w_mm, 'height_mm': h_mm,
            'pixels': [width, height], 'sha256': digest(output)}


def generate(request, output):
    data = check(request)
    kinds = CATALOG_KINDS if is_catalog_theme(data['theme']) else KINDS
    formats = {kind: (w, h) for kind, w, h, _, _ in kinds}
    output = Path(output); output.mkdir(parents=True, exist_ok=True)
    model_paths = request.get('model_paths') or {}
    model_hashes = request.get('model_sha256') or {}
    if set(model_paths) != set(formats) or set(model_hashes) != set(formats):
        raise ValueError('Aprove os cinco modelos antes de montar a grade e a faca.')
    variants = {}
    for kind, (w_mm, h_mm) in formats.items():
        path = Path(str(model_paths[kind]))
        if not path.is_file() or path.stat().st_size > 20 * 1024 * 1024 or digest(path) != model_hashes[kind]:
            raise ValueError(f'Modelo {kind} ausente ou alterado após aprovação.')
        with Image.open(path) as img:
            expected = (round(w_mm * MODEL_DPI / 25.4), round(h_mm * MODEL_DPI / 25.4))
            if img.size != expected:
                raise ValueError(f'Medida digital do modelo {kind} não confere.')
            variants[kind] = ImageReader(img.copy())
    entries, page_width, page_height = placements(data['kit'], kinds)
    plan = plan_for_entries(entries)
    native, native_report = serialize_native_cut(entries, plan, data['job_name'] or data['name'])
    (output / NATIVE_CUT_FILE).write_bytes(native)
    (output / IMPORT_CUT_FILE).write_bytes(importable_plotter_file(entries, page_width, page_height))
    printed = canvas.Canvas(str(output / PRINT_FILE), pageCompression=1)
    knife = canvas.Canvas(str(output / CUT_FILE), pageCompression=1)
    for pdf in (printed, knife):
        pdf.setPageSize((page_width * MM, page_height * MM))
        draw_marks(pdf, page_width, page_height, plan)
    for entry in entries:
        x = entry['x']
        y = page_height - entry['y'] - entry['height']
        printed.drawImage(variants[entry['kind']], (x - .5) * MM, (y - .5) * MM,
                          (entry['width'] + 1) * MM, (entry['height'] + 1) * MM,
                          mask='auto')
        draw_cut(knife, entry, page_height)
    printed.showPage()
    knife.showPage()
    printed.save(); knife.save()
    counts = {kind: base * data['kit'] // 50 for kind, _, _, base, _ in kinds}
    manifest = {
        'schema': 3, 'kit': data['kit'], 'name': data['name'],
        'short_name': data['short_name'], 'class_name': data['class_name'],
        'job_name': data['job_name'], 'theme': data['theme'],
        'catalog_code': request.get('catalog_code'),
        'counts': counts, 'pages': 1, 'print_pages': 1,
        'page_width_mm': page_width, 'cut_page_width_mm': page_width,
        'page_height_mm': page_height,
        'max_plotter_width_mm': 540, 'label_gap_mm': LABEL_GAP,
        'group_gap_mm': GROUP_GAP,
        'group_order': [kind for kind, *_ in kinds],
        'format_dimensions_mm': {kind: [w, h] for kind, (w, h) in formats.items()},
        'manual_card_trim': False, 'kiss_cut_only': True, 'machine_commands_sent': False,
        'layout_style': 'compact-single-sheet',
        'registration': plan.report(),
        'native_cut': {'format': 'observed-signmaster-v2-c24-l9',
                       'contours': native_report['contour_count'],
                       'frame_mm': native_report['observed_frame_mm'],
                       'native_opening_verified': False, 'physical_cut_verified': False},
        'art_sha256': digest(data['photo_path']),
        'art_mode': 'five-approved-models',
        'name_in_art': data['name_in_art'],
        'model_sha256': model_hashes,
        'files': {filename: digest(output / filename) for filename in (PRINT_FILE, CUT_FILE, NATIVE_CUT_FILE, IMPORT_CUT_FILE)},
    }
    (output / 'manifest.json').write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding='utf-8')
    return manifest


if __name__ == '__main__':
    try:
        if len(sys.argv) == 4 and sys.argv[1] == '--catalog':
            from school_catalog import compose_catalog_model
            result = compose_catalog_model(json.loads(Path(sys.argv[2]).read_text(encoding='utf-8')),
                                           Path(sys.argv[3]))
        elif len(sys.argv) == 4 and sys.argv[1] == '--compose':
            result = compose_model(json.loads(Path(sys.argv[2]).read_text(encoding='utf-8')),
                                   sys.argv[3])
        else:
            request_file, folder = sys.argv[1:]
            result = generate(json.loads(Path(request_file).read_text(encoding='utf-8')), folder)
        print(json.dumps(result if 'kind' in result else
                         {'kit': result['kit'], 'pages': result['pages']}))
    except Exception as error:
        print(str(error), file=sys.stderr)
        raise SystemExit(1)
