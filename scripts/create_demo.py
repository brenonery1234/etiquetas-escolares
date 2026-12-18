"""Create original, non-character sample artwork and a ready-to-run request."""
import hashlib
import json
import sys
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

root = Path(sys.argv[1] if len(sys.argv) > 1 else 'artifacts/demo').resolve()
root.mkdir(parents=True, exist_ok=True)
formats = [('grande', 'caderno', 70, 40), ('media', 'estojo', 50, 20),
           ('redonda', 'potes', 35, 35), ('fina', 'canetas', 40, 12), ('mini', 'lapis', 25, 10)]
paths = {}
for kind, filename, w, h in formats:
    width, height = round(w * 300 / 25.4), round(h * 300 / 25.4)
    image = Image.new('RGBA', (width, height), '#e9e8ff')
    draw = ImageDraw.Draw(image)
    draw.rounded_rectangle((6, 6, width-7, height-7), min(35, height//3), fill='#f7f5ff', outline='#7a53b5', width=5)
    size = min(height//4, width//8)
    fontfile = Path('C:/Windows/Fonts/arialbd.ttf')
    if not fontfile.exists():
        fontfile = Path('/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf')
    font = ImageFont.truetype(str(fontfile), size)
    text = 'ALUNO EXEMPLO'
    box = draw.textbbox((0,0),text,font=font)
    draw.text(((width-(box[2]-box[0]))/2,height*.28),text,font=font,fill='#422759')
    font = ImageFont.truetype(str(fontfile), max(12, size//2))
    text = '3º ano A'
    box = draw.textbbox((0,0),text,font=font)
    draw.text(((width-(box[2]-box[0]))/2,height*.66),text,font=font,fill='#422759')
    path = root / f'{filename}.png'
    image.save(path)
    paths[kind] = str(path)
def digest(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest().upper()
request = dict(name='ALUNO EXEMPLO', short_name='ALUNO', class_name='3º ano A',
               job_name='DEMONSTRACAO', theme='CF04', catalog_code='CF04', kit=100,
               photo_path=paths['grande'], photo_sha256=digest(paths['grande']), name_in_art=True,
               model_paths=paths, model_sha256={k:digest(p) for k,p in paths.items()})
(root/'pedido.json').write_text(json.dumps(request,ensure_ascii=False,indent=2),encoding='utf-8')
print(root)
