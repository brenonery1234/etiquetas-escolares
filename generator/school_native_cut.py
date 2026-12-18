"""SignMaster C24/L9 vector job for approved school-label layouts.

Geometry and registration share the exact printed page coordinates. This
serializes an observed format; opening and cutting still require a shop test.
"""

from datetime import datetime, timezone
import hashlib
import math
import struct

from native_reader import inspect, sample_nodes
from registration_plan import make_plan


def _arc(cx, cy, radius, start, sweep):
    count = max(1, math.ceil(abs(sweep) / (math.pi / 32)))
    step = sweep / count
    result = []
    for index in range(count):
        mid = start + step * (index + .5)
        end = start + step * (index + 1)
        control_radius = radius / math.cos(step / 2)
        result.append((cx + control_radius * math.cos(mid), cy + control_radius * math.sin(mid), 3))
        result.append((cx + radius * math.cos(end), cy + radius * math.sin(end), 2))
    return result


def _outline(entry, dx, dy):
    x, y = entry['x'] + dx, entry['y'] + dy
    w, h = entry['width'], entry['height']
    if entry['shape'] == 'circle':
        r = w / 2
        return [(x + r, y, 1), *_arc(x + r, y + r, r, -math.pi / 2, math.tau)]
    r = min(3.0, h * .35)
    return [(x + r, y, 1), (x + w - r, y, 2),
            *_arc(x + w - r, y + r, r, -math.pi / 2, math.pi / 2),
            (x + w, y + h - r, 2),
            *_arc(x + w - r, y + h - r, r, 0, math.pi / 2),
            (x + r, y + h, 2),
            *_arc(x + r, y + h - r, r, math.pi / 2, math.pi / 2),
            (x, y + r, 2),
            *_arc(x + r, y + r, r, math.pi, math.pi / 2)]


def serialize(entries, plan, name):
    if not entries or not plan.frame_mm:
        raise ValueError('Faca escolar sem etiquetas ou marcas.')
    left, top = plan.origin_mm
    # The native frame begins at the upper-left L-mark. Contours begin 11 mm
    # inside it, exactly where their outlines appear on the printed PDF.
    paths = [_outline(entry, -left, -top) for entry in entries]
    nodes = [node for path in paths for node in path]
    fw, fh = plan.frame_mm
    nodes += [(0, 0, 1), (0, .5, 2), (fw, fh, 1), (fw, fh - .5, 2)]
    if len(nodes) > 100_000:
        raise ValueError('Excesso de nós no corte escolar.')
    geometry = struct.pack('<III', 0, 0, 0)
    geometry += b''.join(struct.pack('<ffI', *node) for node in nodes)
    geometry += struct.pack('<III', 0, 0, 7)
    header = bytearray(288)
    revision = int(hashlib.sha256((str(entries) + name).encode()).hexdigest()[:8], 16) & 0x7fffffff
    struct.pack_into('<IIIIIII', header, 0, 0x65843399, 2, 0, 0x20000001,
                     revision or 1, 0xffffffff, 1)
    now = datetime.now(timezone.utc).replace(tzinfo=None)
    struct.pack_into('<d', header, 0x20, (now - datetime(1899, 12, 30)).total_seconds() / 86400)
    struct.pack_into('<I', header, 0x30, 2)
    struct.pack_into('<fffffffff', header, 0x3c, fw, fh, -.25, -7.4641,
                     fw + .25, fh + .25, 0, 0, fw)
    struct.pack_into('<f', header, 0x60, fh)
    struct.pack_into('<I', header, 0x64, 0xff0080ff)
    label = b'Cutting Contour'
    header[0x68] = len(label)
    header[0x69:0x69 + len(label)] = label
    job = ('School Labels ' + name).encode('ascii', 'replace')[:41]
    header[0x91] = len(job)
    header[0x92:0x92 + len(job)] = job
    end = len(header) + len(geometry)
    struct.pack_into('<II', header, 0xbc, len(header), end)
    struct.pack_into('<IIIII', header, 0xc4, 0, 0, 0, 2, plan.vertical_spans << 8)
    struct.pack_into('<I', header, 0xd8, 0x14141414)
    struct.pack_into('<I', header, 0xe0, 16)
    struct.pack_into('<I', header, 0xe8, end)
    data = bytes(header) + geometry + bytes.fromhex('11000000eeffffff204c494e454d41524b57494454483d3520')
    read = inspect(data)
    if (read['contour_count'] != len(entries) or read['anchor_line_count'] != 2
            or not read['endpoint_closed']
            or any(abs(a - b) > .01 for a, b in zip(read['observed_frame_mm'], plan.frame_mm))):
        raise ValueError('Faca SignMaster não confere com a grade escolar.')
    return data, read


def plan_for_entries(entries):
    left = min(entry['x'] for entry in entries)
    top = min(entry['y'] for entry in entries)
    right = max(entry['x'] + entry['width'] for entry in entries)
    bottom = max(entry['y'] + entry['height'] for entry in entries)
    return make_plan(right - left, bottom - top, left, top)


def importable_plotter_file(entries, page_width, page_height):
    """Standard HP-GL/PLT contours for SignMaster's File > Import command.

    Unit: 0.025 mm (40 units/mm). Registration marks remain on the print PDF;
    this file contains only kiss-cut paths, so it cannot cut the black marks.
    """
    if not entries or not 0 < page_width <= 540 or not 0 < page_height <= 1000:
        raise ValueError('Grade inválida para PLT.')
    commands = ['IN;', 'PA;', 'SP1;']
    for entry in entries:
        nodes = _outline(entry, 0, 0)
        points = sample_nodes([{'x': x, 'y': y, 'verb': verb} for x, y, verb in nodes], per_curve=2)
        points = [(round(x * 40), round((page_height - y) * 40)) for x, y in points]
        if points[0] != points[-1]:
            raise ValueError('Contorno escolar aberto no PLT.')
        if len(set(points)) < 8:
            raise ValueError('Contorno escolar degenerado no PLT.')
        commands.append(f'PU{points[0][0]},{points[0][1]};')
        commands.append('PD' + ','.join(f'{x},{y}' for x, y in points[1:]) + ';')
    commands += ['PU;', 'SP0;']
    return ''.join(commands).encode('ascii')
