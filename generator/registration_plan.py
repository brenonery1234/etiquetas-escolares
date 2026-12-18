"""Automatic C24 registration geometry, shared by preview and PDF export."""
from dataclasses import dataclass
import math

VERSION = "l9-auto-v1"
MARGIN_MM = 11.0
ARM_MM = 9.0
LINE_MM = 0.5
MAX_SPAN_MM = 300.0


@dataclass(frozen=True)
class RegistrationPlan:
    frame_mm: tuple | None
    origin_mm: tuple | None
    rows_mm: tuple
    strokes: tuple
    vertical_spans: int

    @property
    def mark_count(self):
        return len(self.rows_mm) * 2

    @property
    def intermediate(self):
        return self.vertical_spans > 1

    def report(self):
        return {"algorithm": VERSION, "mode": "automatic" if self.frame_mm else "manual",
                "frame_mm": list(self.frame_mm) if self.frame_mm else None,
                "origin_mm": list(self.origin_mm) if self.origin_mm else None,
                "mark_count": self.mark_count, "row_count": len(self.rows_mm),
                "vertical_spans": self.vertical_spans,
                "rows_mm_top_origin": list(self.rows_mm), "arm_mm": ARM_MM,
                "line_width_mm": LINE_MM, "maximum_span_mm": MAX_SPAN_MM,
                "actual_span_mm": self.frame_mm[1] / self.vertical_spans if self.frame_mm else None,
                "intermediate_marks": self.intermediate,
                "native_job_required_for_intermediate_marks": self.intermediate,
                "physical_multi_registration_verified": False}


def make_plan(width_mm, height_mm, offset_x_mm, offset_y_mm, *, manual=False):
    values = (width_mm, height_mm, offset_x_mm, offset_y_mm)
    if (not all(math.isfinite(v) for v in values) or not 0 < width_mm <= 3000
            or not 0 < height_mm <= 3000):
        raise ValueError("Invalid registration dimensions")
    if manual:
        return RegistrationPlan(None, None, (), (), 0)
    if width_mm > 540.001:
        raise ValueError("Registration plan exceeds the C24 useful width")
    left, top = offset_x_mm - MARGIN_MM, offset_y_mm - MARGIN_MM
    width, height = width_mm + 2 * MARGIN_MM, height_mm + 2 * MARGIN_MM
    right, bottom = left + width, top + height
    spans = max(1, math.ceil(height / MAX_SPAN_MM))
    rows = tuple(top + height * index / spans for index in range(spans + 1))
    # Keep the original four corner strokes, then add T-shaped side references.
    strokes = [
        ((left, top + ARM_MM), (left, top), (left + ARM_MM, top)),
        ((right - ARM_MM, top), (right, top), (right, top + ARM_MM)),
        ((left, bottom - ARM_MM), (left, bottom), (left + ARM_MM, bottom)),
        ((right - ARM_MM, bottom), (right, bottom), (right, bottom - ARM_MM)),
    ]
    for y in rows[1:-1]:
        strokes.extend([
            ((left, y - ARM_MM), (left, y + ARM_MM)),
            ((left, y), (left + ARM_MM, y)),
            ((right, y - ARM_MM), (right, y + ARM_MM)),
            ((right - ARM_MM, y), (right, y)),
        ])
    return RegistrationPlan((width, height), (left, top), rows, tuple(strokes), spans)


def plan_for_layout(layout):
    return make_plan(layout.cut_width_mm, layout.cut_height_mm,
                     layout.offset_x_mm, layout.offset_y_mm, manual=layout.manual)
