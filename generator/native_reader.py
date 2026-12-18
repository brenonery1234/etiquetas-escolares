"""Read supplied SignMaster jobs without opening a spooler or changing a source."""
from __future__ import annotations

import argparse
from collections import Counter
import hashlib
import json
import math
from pathlib import Path
import re
import struct
import xml.etree.ElementTree as ET

SVG = "http://www.w3.org/2000/svg"
ET.register_namespace("", SVG)


def scan_nodes(data: bytes, start: int, stop: int):
    """Inspect an observed x/y/verb stream, not arbitrary machine commands."""
    nodes = []
    offset = start
    while offset + 12 <= stop:
        x, y, verb = struct.unpack_from("<ffI", data, offset)
        if verb not in (1, 2, 3) or not all(math.isfinite(v) and abs(v) < 100000 for v in (x, y)):
            break
        nodes.append({"offset": offset, "x": x, "y": y, "verb": verb})
        offset += 12
    return nodes, offset


def path_data(nodes):
    if not nodes or nodes[0]["verb"] != 1:
        raise ValueError("Expected initial move node")
    commands = []
    index = 0
    while index < len(nodes):
        node = nodes[index]
        x, y, verb = node["x"], node["y"], node["verb"]
        if verb == 1:
            commands.append(f"M {x:.8f} {y:.8f}")
        elif verb == 2:
            commands.append(f"L {x:.8f} {y:.8f}")
        elif verb == 3:
            if index + 1 >= len(nodes) or nodes[index + 1]["verb"] != 2:
                raise ValueError("Control node is not followed by an endpoint")
            end = nodes[index + 1]
            commands.append(f"Q {x:.8f} {y:.8f} {end['x']:.8f} {end['y']:.8f}")
            index += 1
        index += 1
    return " ".join(commands)


def sample_nodes(nodes, per_curve=100):
    result = []
    previous = None
    index = 0
    while index < len(nodes):
        node = nodes[index]
        current = (node["x"], node["y"])
        if node["verb"] in (1, 2):
            result.append(current)
            previous = current
        else:
            if previous is None or index + 1 >= len(nodes) or nodes[index + 1]["verb"] != 2:
                raise ValueError("Invalid quadratic sequence")
            end = nodes[index + 1]
            endpoint = (end["x"], end["y"])
            for step in range(1, per_curve + 1):
                t = step / per_curve
                result.append(tuple((1 - t) ** 2 * previous[k] + 2 * (1 - t) * t * current[k] + t ** 2 * endpoint[k] for k in (0, 1)))
            previous = endpoint
            index += 1
        index += 1
    return result


def split_paths(nodes):
    paths = []
    for node in nodes:
        if node["verb"] == 1:
            paths.append([])
        if not paths:
            raise ValueError("Endpoint before initial move")
        paths[-1].append(node)
    return paths


def inspect(data: bytes):
    if len(data) < 0x120 or len(data) > 20_000_000:
        raise ValueError("Unsupported file size")
    if data[:8] != bytes.fromhex("9933846502000000"):
        raise ValueError("Header does not match either supplied sample")
    name_length = data[0x91]
    if name_length > 42:
        raise ValueError("Job name exceeds observed header field")
    job_name = data[0x92:0x92 + name_length].decode('ascii', errors='replace')
    block_start, block_end = struct.unpack_from("<II", data, 0xBC)
    if not 0x100 <= block_start < block_end <= len(data):
        raise ValueError("Invalid observed block bounds")
    nodes, next_offset = scan_nodes(data, block_start + 12, block_end)
    expected_node_count = (block_end - block_start - 24) / 12
    if expected_node_count != len(nodes) or next_offset != block_end - 12:
        raise ValueError("Unsupported geometry block layout")
    paths = split_paths(nodes)
    width, height = struct.unpack_from("<ff", data, 0x3C)
    anchor_coordinates = [[(0.0, 0.0), (0.0, 0.5)], [(width, height), (width, height - 0.5)]]
    anchors = []
    contours = []
    for part in paths:
        coordinates = [(node["x"], node["y"]) for node in part]
        if coordinates in anchor_coordinates and [node["verb"] for node in part] == [1, 2]:
            anchors.append(part)
        else:
            contours.append(part)
    contour_nodes = [node for contour in contours for node in contour]
    d = " ".join(path_data(contour) for contour in contours)
    sampled = [point for contour in contours for point in sample_nodes(contour)]
    bbox = [min(v[0] for v in sampled), min(v[1] for v in sampled), max(v[0] for v in sampled), max(v[1] for v in sampled)]
    strings = [{"offset": m.start(), "value": m.group().decode("ascii")} for m in re.finditer(rb"[ -~]{6,}", data) if m.start() < block_start or m.start() > len(data) - 256]
    signatures = {}
    for label, signature in {"png": b"\x89PNG\r\n\x1a\n", "jpeg": b"\xff\xd8\xff", "bmp": b"BM", "zip": b"PK\x03\x04", "zlib_78da": b"\x78\xda", "zlib_789c": b"\x78\x9c"}.items():
        signatures[label] = [m.start() for m in re.finditer(re.escape(signature), data)][:20]
    remaining_words = []
    for offset in range(next_offset, block_end - 3, 4):
        remaining_words.append({"offset": offset, "hex": data[offset:offset+4].hex(), "u32": struct.unpack_from("<I", data, offset)[0], "f32": struct.unpack_from("<f", data, offset)[0]})
    return {
        "sha256": hashlib.sha256(data).hexdigest(), "bytes": len(data),
        "inspection_only": True, "native_serializer_available": False,
        "machine_commands_sent": False,
        "observed_job_id": struct.unpack_from("<I", data, 0x10)[0],
        "observed_job_name": job_name,
        "observed_frame_mm": list(struct.unpack_from("<ff", data, 0x3C)),
        "observed_block_start": block_start, "observed_block_end": block_end,
        "path_start": block_start + 12, "path_end": next_offset,
        "node_count": len(nodes), "node_verbs": dict(Counter(n["verb"] for n in nodes)),
        "contour_count": len(contours), "contour_node_count": len(contour_nodes),
        "anchor_line_count": len(anchors), "anchor_lines": anchors,
        "quadratic_segment_count": sum(n["verb"] == 3 for n in contour_nodes),
        "endpoint_closed": all(contour[0]["x"] == contour[-1]["x"] and contour[0]["y"] == contour[-1]["y"] for contour in contours),
        "path_bbox_mm": bbox, "path_size_mm": [bbox[2] - bbox[0], bbox[3] - bbox[1]],
        "path_d": d, "nodes": nodes, "contours": contours, "tail_words": remaining_words,
        "signatures": signatures, "header_strings": strings,
        "header_288_bytes_hex": data[:block_start].hex(),
        "geometry_prefix_hex": data[block_start:block_start+12].hex(),
        "geometry_trailer_hex": data[next_offset:block_end].hex(),
        "preview_initial_128_bytes_hex": data[block_end:block_end+128].hex(),
        "file_final_128_bytes_hex": data[-128:].hex(),
        "interpretation_note": "Quadratic verbs inferred from two supplied samples; unknown blocks remain opaque. This is not a cut writer or a physical validation.",
    }


def encode_observed_geometry(report):
    prefix = bytes.fromhex(report["geometry_prefix_hex"])
    trailer = bytes.fromhex(report["geometry_trailer_hex"])
    return prefix + b"".join(struct.pack("<ffI", node["x"], node["y"], node["verb"]) for node in report["nodes"]) + trailer


def write_svg(report, destination):
    width, height = report["observed_frame_mm"]
    root = ET.Element(f"{{{SVG}}}svg", {"width": f"{width}mm", "height": f"{height}mm", "viewBox": f"0 0 {width} {height}"})
    ET.SubElement(root, f"{{{SVG}}}rect", {"width": str(width), "height": str(height), "fill": "white"})
    ET.SubElement(root, f"{{{SVG}}}path", {"d": report["path_d"], "fill": "none", "stroke": "#db008a", "stroke-width": "0.3"})
    ET.ElementTree(root).write(destination, encoding="utf-8", xml_declaration=True)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("source", type=Path)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    source = args.source.resolve(strict=True)
    output = args.output.resolve()
    if output == source or source.is_relative_to(output):
        raise ValueError("Output must not contain or replace the source")
    data = source.read_bytes()
    report = inspect(data)
    report["source"] = str(source)
    output.mkdir(parents=True, exist_ok=True)
    (output / "inspection.json").write_text(json.dumps(report, indent=2, allow_nan=False), encoding="utf-8")
    write_svg(report, output / "contour-reconstructed-INSPECTION-ONLY.svg")
    if source.read_bytes() != data:
        raise RuntimeError("Source changed during inspection")
    print(json.dumps({key: report[key] for key in ("source", "observed_job_id", "node_count", "node_verbs", "quadratic_segment_count", "path_size_mm", "observed_frame_mm", "inspection_only")}, indent=2))


if __name__ == "__main__":
    main()
