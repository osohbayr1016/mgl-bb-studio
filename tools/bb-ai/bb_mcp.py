"""MGL BB Studio MCP server (stdio).

Claude <-> this server <-> BB Studio "AI bridge" (127.0.0.1, token) inside Revit.
The bridge is OFF until the engineer presses «AI гүүр» on the «MGL ББ» ribbon tab.
Token and port are read from %APPDATA%\\MGL\\BbStudio\\ai-bridge.json on every call
(Revit issues a new token each time the bridge starts).

Only the named tools below exist - there is no arbitrary code execution.
"""
from __future__ import annotations

import json
import os
import urllib.error
import urllib.request
from pathlib import Path
from typing import Any

from mcp.server.fastmcp import FastMCP, Image

INFO = Path(os.environ.get("APPDATA", "")) / "MGL" / "BbStudio" / "ai-bridge.json"
LONG = 60 * 60 + 60  # rebar + drawings on a large model can take ~30 min

mcp = FastMCP(
    "bb-studio",
    instructions=(
        "Tools for MGL BB Studio (Revit structural reinforcement drawings). "
        "Typical flow: bb_status -> bb_lira_task_load -> bb_rebar_fill (preview) -> "
        "bb_rebar_generate -> bb_drawings_generate -> bb_view_image / bb_issues to check the result. "
        "Rules: never claim numbers the tools did not return; engineer-entered values and approved golden "
        "rules are never overwritten; members whose regeneration would delete other people's annotations "
        "are skipped - report them, do not try to work around it; never ask to Synchronize. "
        "Ask the engineer before generating on more than a handful of members, and before touch_others=true. "
        "Reply to the engineer in Mongolian."
    ),
)


class BridgeError(RuntimeError):
    pass


def _info() -> dict[str, Any]:
    if not INFO.exists():
        raise BridgeError(
            "ББ-ийн AI гүүр унтраалттай. Revit-ийн «MGL ББ» таб → «AI гүүр» товчийг дарна уу."
        )
    return json.loads(INFO.read_text(encoding="utf-8-sig"))


def _call(name: str, args: dict[str, Any], timeout: float = 120) -> dict[str, Any]:
    info = _info()
    body = json.dumps({"name": name, "args": {k: v for k, v in args.items() if v is not None}}, ensure_ascii=False).encode("utf-8")
    req = urllib.request.Request(
        f"http://127.0.0.1:{int(info['port'])}/tool",
        data=body,
        method="POST",
        headers={"Authorization": f"Bearer {info['token']}", "Content-Type": "application/json; charset=utf-8"},
    )
    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            data = json.loads(r.read().decode("utf-8"))
    except urllib.error.HTTPError as e:
        try:
            data = json.loads(e.read().decode("utf-8"))
        except Exception:
            raise BridgeError(f"HTTP {e.code}") from None
    except (urllib.error.URLError, ConnectionError, TimeoutError) as e:
        raise BridgeError(
            f"Revit-ийн AI гүүртэй холбогдсонгүй ({e}). Revit нээлттэй, «AI гүүр» асаалттай эсэхийг шалгана уу."
        ) from None
    if not data.get("ok", False):
        raise BridgeError(data.get("error", "алдаа"))
    data.pop("ok", None)
    return data


def _marks(marks: list[str] | str | None) -> list[str] | None:
    if marks is None:
        return None
    if isinstance(marks, str):
        marks = [m for m in marks.split(",")]
    return [m.strip() for m in marks if m and m.strip()]


@mcp.tool()
def bb_status() -> dict[str, Any]:
    """Open Revit project, whether BB Studio is busy, standard/option in use, LIRA task folders (newest first), levels."""
    return _call("bb_status", {})


@mcp.tool()
def bb_members(kind: str = "all", marks: list[str] | None = None, limit: int = 300) -> dict[str, Any]:
    """RC beams (chains) and columns (per level) BB Studio can reinforce.

    kind: "all" | "beam" | "column". marks: filter, e.g. ["ДН-1","Б-2"]; unmarked members are "#<elementId>".
    Each row says how much rebar BB made (own_rebar), manual rebar (manual_rebar) and why it would be skipped.
    """
    return _call("bb_members", {"kind": kind, "marks": _marks(marks), "limit": limit}, timeout=600)


@mcp.tool()
def bb_lira_task_load(dir: str | None = None, marks: list[str] | None = None) -> dict[str, Any]:
    """Read a «MGL Лира даалгавар» task and match LIRA to Revit (shift only, no rotation). Read-only.

    dir: task folder / project.json / model.snap; default = newest task. If match_good is false, tell the engineer before generating.
    """
    return _call("bb_lira_task_load", {"dir": dir, "marks": _marks(marks)}, timeout=600)


@mcp.tool()
def bb_rebar_fill(dir: str | None = None, marks: list[str] | None = None, save: bool = False, style: str | None = None) -> dict[str, Any]:
    """Fill the EMPTY cells of the project's rebar book from the LIRA task (engineer values are kept).

    save=false (default) is a preview and changes nothing. Show the engineer the result before save=true.
    style: approved bar-layout style for this project - "GATEWAY A" (default), "ЖИШЭЭ-1" or "Энгийн каркас".
    """
    return _call("bb_rebar_fill", {"dir": dir, "marks": _marks(marks), "save": save, "style": style}, timeout=900)


@mcp.tool()
def bb_column_plan(marks: list[str] | None = None, levels: list[str] | None = None, limit: int = 200) -> dict[str, Any]:
    """Column rebar plan per storey, read-only: bars, grid, ties, lap, couplers, provided vs required area
    (task bars / LIRA As; short=true means the planned bars are below the requirement), warnings and the book values.

    marks: e.g. ["Б-1"]; levels: Revit level names. Use it before and after bb_column_set.
    """
    return _call("bb_column_plan", {"marks": _marks(marks), "levels": _marks(levels), "limit": limit}, timeout=600)


@mcp.tool()
def bb_column_set(mark: str, level: str | None = None, bars: str | None = None, tie_layout: str | None = None,
                  tie_d: int | None = None, s: float | None = None, s_dense: float | None = None, dense_len: float | None = None, top_anchor: str | None = None,
                  enabled: bool | None = None,
                  custom_ties: str | None = None, scheme_file: str | None = None, overwrite: bool = False) -> dict[str, Any]:
    """Write one column mark's settings into the project rebar book (no rebar is created; then call bb_rebar_generate).

    bars: "4×4Ø25" or total "12Ø20" — for the whole mark, or only `level` when given ("" clears).
    tie_layout: Auto | Outer | Pairs | CEvery | CAlternate | OuterInner | Diamond | Hoop | Spiral (round columns: Hoop / Spiral).
    tie_d, s, s_dense: tie diameter and spacings (mm); dense_len: dense tie zone length at each storey end (mm, -1 = none); top_anchor: Inward | Outward | Straight (top storey bar ends). custom_ties (needs level): "x,y|x,y;x,y|x,y|x,y" bar centres in the
    column's local mm (see bb_column_plan) — 2 bars = C tie, 3+ = closed tie. scheme_file: a saved column scheme (.json).
    Engineer values are refused unless overwrite=true — ask the engineer first. Returns changed / refused and the new plan.
    """
    return _call("bb_column_set", {"mark": mark, "level": level, "bars": bars, "tie_layout": tie_layout, "tie_d": tie_d, "s": s,
                                   "s_dense": s_dense, "dense_len": dense_len, "top_anchor": top_anchor, "enabled": enabled, "custom_ties": custom_ties, "scheme_file": scheme_file,
                                   "overwrite": overwrite}, timeout=600)


@mcp.tool()
def bb_rebar_generate(marks: list[str] | None = None, all: bool = False, fill: bool = True, dir: str | None = None, style: str | None = None,
                      frame_system: str | None = None) -> dict[str, Any]:
    """Create beam/column rebar in Revit, exactly like the «Даалгавраас зураг» button.

    marks: members to reinforce (max 60 per call) or all=true. fill: first fill empty book cells from the LIRA task.
    Unchanged bars are kept; members with manual rebar or whose regeneration would delete annotations are skipped and listed.
    Each member is its own undo step. style: approved bar-layout style (see bb_rebar_fill); saved in the project book.
    frame_system: "moment" (раман холбоост) or "simple" (энгийн рам — support-only top bars, span bottom bars, full end hooks);
    saved in the project book; omitted = the book's current system. Ask the engineer which system the building uses if unknown.
    """
    return _call("bb_rebar_generate", {"marks": _marks(marks), "all": all, "fill": fill, "dir": dir, "style": style,
                                       "frame_system": frame_system}, timeout=LONG)


@mcp.tool()
def bb_drawings_generate(
    marks: list[str] | None = None,
    levels: list[str] | None = None,
    frames: list[str] | None = None,
    sheets: bool = True,
    annotate: bool = True,
    schedules: bool = True,
    section_mode: str = "auto",
    existing: str = "skip",
    slab_parts: str = "all",
    touch_others: bool = False,
    level: str | None = None,
    column_per_storey: bool | None = None,
) -> dict[str, Any]:
    """Make working drawings like «Ажлын зураг үүсгэх»: elevations, sections, dims, tags, MRA, sheets, schedules.

    marks: beams/columns/walls, or a floor slab's Mark (its own 3 plans) (max 30); levels: slab plans by level name; frames: frame plans by level name.
    level: for marks repeated on many floors, draw the member on this level (default: the one with most rebar).
    One call can take many minutes on a large model - start with 1-3 marks and tell the engineer it is running.
    section_mode: auto|all|mid|supports. existing: skip|new (same-named views); for marked slabs also "replace" =
    delete the plans / overlay sections / sheets BB generated before for that slab and make them again.
    In a workshared model other people's elements (grids, levels, neighbour rebar) are not edited unless touch_others=true -
    ask the engineer first. slab_parts: all | form (formwork plan only) | rebar (bottom + top layer plans only). Floors whose Mark is a
    level number ("4.40" and the dropped "4.10" on one Level) are drawn on ONE plan named by the marks. column_per_storey (columns): one elevation + section per reinforced storey and the GATEWAY A sheet layout
    with per-group schedules; default = the choice saved in the dialog. Returns sheets with view ids (use bb_view_image to look at them) and open issues.
    """
    return _call(
        "bb_drawings_generate",
        {
            "marks": _marks(marks), "levels": levels, "frames": frames, "sheets": sheets, "annotate": annotate,
            "schedules": schedules, "section_mode": section_mode, "existing": existing, "slab_parts": slab_parts, "touch_others": touch_others, "level": level, "column_per_storey": column_per_storey,
        },
        timeout=LONG,
    )


@mcp.tool()
def bb_view_image(view_id: int | None = None, sheet_number: str | None = None, view_name: str | None = None, pixels: int = 2400) -> Image:
    """PNG of a view or sheet, to check the drawing visually (overlapping tags, missing dims, MRA placement)."""
    r = _call("bb_view_image", {"view_id": view_id, "sheet_number": sheet_number, "view_name": view_name, "pixels": pixels}, timeout=600)
    return Image(path=r["path"])


@mcp.tool()
def bb_set_mark(member: str, mark: str, overwrite: bool = False) -> dict[str, Any]:
    """Give a beam (all elements of its chain) or column a Mark, e.g. member="#35176395", mark="ДН-1 Test".

    Unmarked members get sheets named «Unnamed» and no schedules. Existing marks are only replaced with overwrite=true - ask the engineer first.
    """
    return _call("bb_set_mark", {"member": member, "mark": mark, "overwrite": overwrite})


@mcp.tool()
def bb_slab_rebar_generate(
    marks: list[str],
    bottom_d: int = 12,
    bottom_step: float = 200,
    top_d: int = 12,
    top_step: float = 200,
    system: str = "frame",
    bottom_mode: str = "bay",
    replace_all: bool = False,
    replace_annotated: bool = False,
) -> dict[str, Any]:
    """Uniform bottom and top rebar mesh in floor slabs chosen by Mark (e.g. "-0.75 /X4-X9/") or "#<elementId>".

    Both directions per layer, diameter (mm) and spacing (mm) as given by the engineer; 0 diameter = no such layer.
    system: the building's structural system - ask the engineer if unknown:
      "frame"  = «Энгийн раман систем» (default): top bars only over MAIN beams and walls, 1/4 of the clear span each side
                 from the support face, plus light Ø10@300 bars in mid-span; secondary beams (ТДН-…) are not supports.
      "braced" = «Рам-холбоост систем»: continuous top mesh in both directions.
    bottom_mode: "bay" (default, learned from the engineer) = bottom bars run bay by bay between MAIN beams/walls, 100 mm past the
      far face of each, distributed from 50-100 mm off the parallel main beam's side; "mesh" = continuous bars with 11.7 m laps.
    replace_all: delete ALL rebar in the slab, manual and hand-corrected included, and regenerate - only when the engineer says so.
    replace_annotated: regenerate even if tags/dims on replaced bars will be deleted - only after the engineer agrees.
    Bars run edge to edge, extend into edge beams/walls (top bars with a leg down), bars over 11.7 m are split with
    staggered 50d laps. Partition «ХУЧИЛТ <mark> ДООД ҮЕ / ДЭЭД ҮЕ». Slabs with manual rebar are skipped.
    Then call bb_drawings_generate(marks=[...]) for the formwork / bottom / top plans of each marked slab.
    """
    return _call(
        "bb_slab_rebar_generate",
        {"marks": marks, "bottom_d": bottom_d, "bottom_step": bottom_step, "top_d": top_d, "top_step": top_step,
         "system": system, "bottom_mode": bottom_mode, "replace_all": replace_all, "replace_annotated": replace_annotated},
        timeout=LONG,
    )


@mcp.tool()
def bb_raft_vertical_fill(sheet_number: str = "", view_name: str = "", d: int = 12, step: float = 200, dry_run: bool = False, sync: bool = True) -> dict[str, Any]:
    """Complete the VERTICAL additional bars of a raft foundation («хавтан суурийн босоо нэмэлт арматур»).

    The plan (given by its sheet number, e.g. "2-15", or by view name) must contain closed outlines drawn by the engineer
    with detail lines. Every 'step' x 'step' grid point inside an outline that has no vertical bar yet gets one bar of
    diameter d: existing bars are never touched or doubled, column / wall footprints are skipped, bar length = the real
    concrete depth at that point minus 50 mm cover at each end, same bar type and Partition as the existing vertical bars.
    sync (default): after the engineer edits an outline, run again - sets created earlier by THIS tool that now have a bar
    outside the outlines are deleted and the newly enclosed area is filled; hand-placed bars are never deleted.
    dry_run=True only counts. One transaction, so the engineer can undo it with Ctrl+Z.
    """
    return _call("bb_raft_vertical_fill", {"sheet_number": sheet_number, "view_name": view_name, "d": d, "step": step, "dry_run": dry_run, "sync": sync}, timeout=LONG)


@mcp.tool()
def bb_starter_sheets(dry_run: bool = False) -> dict[str, Any]:
    """Place the raft-foundation column starter-bar details («баганын гаргалгаа БГ-n») on sheets, GATEWAY A block layout.

    Three БГ per A2 sheet, each in its own column: elevation «БАГАНЫН ГАРГАЛГАА БГ-n …» (1:50) on top, section «БГ-n S 1»
    (1:25) below it, and at the bottom the schedules «101 … БГ-n ГАРГАЛГАА», «106 … НЭГДСЭН БГ-n» and (right aligned)
    «105 … ХЭСГИЙН ТОДОРХОЙЛОЛТ БГ-n». Existing «… БАГАНЫН ГАРГАЛГАА БГ-…» sheets are reused and renamed, an extra sheet
    gets the number "<last>.1" so later sheet numbers stay. dry_run=True only reports what would go where.
    """
    return _call("bb_starter_sheets", {"dry_run": dry_run}, timeout=LONG)


@mcp.tool()
def bb_frame_sections_fix(sheet_prefix: str = "", kind: str = "frame", dry_run: bool = False) -> dict[str, Any]:
    """Repair the small beam sections (S1 ..., 1:50, «3.2 Рамын Огтлол») on the frame layout sheets after the model changed.

    Per section with one cross-cut beam: adds only what is MISSING - beam width below (two halves around the grid when a
    grid runs through the beam, plus the overall width), on the right the chain «slab thickness | beam drop» and the
    overall depth; moves break-line symbols back to the slab's mid depth; removes dimensions that no longer belong to the
    section (far outside the crop, or a lone slab-thickness left over from a broken chain); adds a spot elevation when the
    slab top is off the level and none exists. Correct existing dimensions are not touched. Wide sections and sections
    with several cut beams are only listed for the engineer. dry_run=True reports per section what would be done.

    kind="slab_formwork": the overlay sections on the slab formwork plans («7.4 Хучилтын хэвний огтлол», sheets "7-…",
    many beams per section) - every cross-cut beam that lost its vertical dimension gets «slab thickness | drop» again,
    2.5 mm (paper) right of the beam; lone slab-thickness leftovers next to such a beam and absurdly long dimensions are
    removed. sheet_prefix defaults to "3-" (frame) or "7-" (slab_formwork).
    """
    return _call("bb_frame_sections_fix", {"sheet_prefix": sheet_prefix, "kind": kind, "dry_run": dry_run}, timeout=LONG)


@mcp.tool()
def bb_drawings_fix(sheets: list[str] | None = None, views: list[str] | None = None, parts: list[str] | None = None,
                    touch_others: bool = False, dry_run: bool = False) -> dict[str, Any]:
    """Fix ONLY the working drawings of the sheets / views the engineer named - same code as the «Ажлын зураг засах» button.

    Values come from the latest APPROVED data only: the golden style (golden-style.txt -> styles\\<name>.json), company
    rules, the approved rows of golden-rules.json and the project's option. The «Зургийн загвар» choice and the raw
    learned standard.json are NOT used. sheets = sheet numbers (e.g. ["5-11"], all their viewports), views = view names
    or "#id". parts (empty = all): "views" (view template + scale), "annot" (dims, tags, MRA - replaces BB's previous
    annotation, manual ones stay), "schedules" (copy + place the member's required schedules that are on no sheet),
    "sheets" (title-block flags, empty sheet parameters only), "endsym" (coupler / bar-end marks on elevations without
    re-annotating; only when "annot" is not chosen), "layout" (column transition sections «Б-n S X» that overlap other
    views or schedules move to the nearest free spot, or to the mark's «ЕРӨНХИЙ МЭДЭЭЛЭЛ» sheet). Rebar, members, walls, slabs are never changed: a model
    fingerprint is compared before/after and everything is rolled back if anything would change. Views carrying other
    people's annotations are skipped unless touch_others=True (ask the engineer first). dry_run=True runs and rolls back.
    """
    return _call("bb_drawings_fix", {"sheets": sheets or [], "views": views or [], "parts": parts or [],
                                     "touch_others": touch_others, "dry_run": dry_run}, timeout=LONG)


@mcp.tool()
def bb_starter_negative_schedules(dry_run: bool = False) -> dict[str, Any]:
    """Copy the engineer's "negative" column starter-bar schedule (name ends with "/ Нийт хэмжээ сөрөг/") to every other БГ.

    For each kind (101 material schedule, 106 summary) that has a negative schedule for one БГ: duplicates it for the БГ
    that lack one, replaces "БГ-k" in the name and in the string filters by "БГ-n", and swaps the plain schedule of the
    same kind and БГ on the sheets for the negative one at the same place. dry_run=True lists the source schedule, its
    filters and what would be created / replaced.
    """
    return _call("bb_starter_negative_schedules", {"dry_run": dry_run}, timeout=LONG)


@mcp.tool()
def bb_dev_run(dll: str, args: str) -> dict[str, Any]:
    """Developer hot-load: run a gate op from a freshly built MglBbStudio.dll inside the open Revit without restarting it.

    dll = full path of the built MglBbStudio.dll (e.g. ...\\src\\MglBbStudio\\bin\\x64\\Release R27\\MglBbStudio.dll),
    args = the gate command ("op:key=value;key=value", see src/MglBbStudio/Gate). The DLL is loaded from bytes and
    MglBb.Gate.Entry.Run is called, so new code works at once. For development on the engineer's request only.
    """
    return _call("bb_dev_run", {"dll": dll, "args": args}, timeout=LONG)


@mcp.tool()
def bb_issues(open_only: bool = True, limit: int = 100) -> dict[str, Any]:
    """Rows of the project's «Асуудал – Шийдэл» Excel (what BB Studio could not do and its proposal)."""
    return _call("bb_issues", {"open_only": open_only, "limit": limit})


if __name__ == "__main__":
    mcp.run()
