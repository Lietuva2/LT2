"""Writes the Seimas stand-in's local overlay, tools/Lt2.SeimasStandIn/Recent (every file in it), and the demonstration's
entered agendas, src/Lt2.DemoData/DemoAgenda.txt.

Local stack and trial only: the container loads Recent/ over the base fixture; tests never load it, so their data stays
the base fixture's 14 MPs. The overlay holds
- the invented parliament of 141 seats (tools/invented_seimas.py), and the base fixture's votes again with the per-MP
  rows of all 141 (the base fixture's 14 rows unchanged, the totals unchanged);
- the invented closed bills of the analytics page and XVP-0707 nine days ago (tools/demo_closed_bills.py, design 8.26.5);
- the last four sitting days, shaped after the real Seimas's (tools/standin_agenda.py), which also gives the next four;
- the open autumn session's list of sittings, which names them all;
- the committees' sittings around today (design 8.32.1).
Fixed seeds: running it again writes the same files.

    python tools/standin_overlay.py            # writes the files (and removes others from Recent/), prints the agenda counts
    python tools/standin_overlay.py --check    # exits 1 when Recent/ differs from what it would write
"""

from __future__ import annotations

import sys

sys.dont_write_bytecode = True  # no __pycache__ beside the scripts

import demo_closed_bills  # noqa: E402
import invented_seimas as seimas  # noqa: E402
import standin_agenda  # noqa: E402

AGENDA = seimas.ROOT / "src" / "Lt2.DemoData" / "DemoAgenda.txt"

SESSION_NOTE = (
    "{{day:N}} is today plus N days and {{past:N}} the N-th Tuesday or Thursday before today (yyyy-MM-dd).\n"
    "     " + "Written by tools/standin_overlay.py (fixed seed); do not edit by hand: the autumn session's sittings, the base\n"
    "     fixture's first, then the recent sitting days and the invented closed bills' sittings, listed in this open session's\n"
    "     answer whatever their date because the import reads a closed session's sittings only once.")


SITTINGS_NOTE = (
    "{{day:N}} is today plus N days (yyyy-MM-dd). Written by tools/standin_overlay.py; do not edit by hand: each committee's\n"
    "     sittings over three weeks around today (design 8.32.1), a joint closed one, an extraordinary one, a called-off one,\n"
    "     hearings and a commission's sitting, which are no committee's sitting. No agenda is canned: the stand-in answers each\n"
    "     one as not drawn up, so committee days are entered by staff.")


def committee_sittings_file() -> str:
    """p2b.ad_seimo_kk_posedziai: each committee sits on one of the next five days and once a week before and after, with
    sittings the import must leave out or mark (hearings, a commission's sitting, a called-off one)."""
    units: dict[tuple[int, str], list[str]] = {}
    next_id = [99400001]

    def sitting(unit: tuple[int, str], title: str, day: int, start: str, room: str, place: str = "") -> None:
        units.setdefault(unit, []).append(
            f'<SeimoKomitetoArKomisijosPosėdis posėdžio_id="{next_id[0]}" pavadinimas="{seimas.esc(title)}" '
            f'laikas="{{{{day:{day}}}}} {start}:00" patalpa="{seimas.esc(room)}" vieta="{seimas.esc(place)}" pirmininkas="" sekretorius=""/>')
        next_id[0] += 1

    for i, (unit_id, name, _) in enumerate(seimas.COMMITTEES):
        genitive = name[: -len("komitetas")] + "komiteto"
        hour = 8 + (i % 4) * 2
        for offset in (-7, 0, 7):
            day = 1 + i % 5 + offset
            remote = " (nuotoliniu būdu)" if i % 6 == 3 else ""
            sitting((unit_id, name), f"{genitive} posėdis{remote}", day, f"{hour:02d}:00",
                    "Nuotoliniu būdu" if remote else f"{300 + i} kab.", "" if remote else f"Seimo I rūmai, {300 + i} kab.")
    first, second = seimas.COMMITTEES[0], seimas.COMMITTEES[1]
    sitting(first[:2], f"Bendras uždaras {first[1][:-9]}komiteto ir {second[1][:-9]}komiteto posėdis", 2, "15:00",
            "Seimo I rūmai, 315 kab.", "III r. 2 a.")
    sitting(first[:2], f"{first[1][:-9]}komiteto neeilinis posėdis", 0, "16:30", "Seimo I rūmai, 315 kab.")
    sitting(first[:2], f"{first[1][:-9]}komiteto posėdis (ATŠAUKTA)", 4, "16:30", "Seimo I rūmai, 315 kab.")
    sitting(second[:2], f"{second[1][:-9]}komiteto klausymai", 3, "13:00", "Seimo I rūmai, 210 kab.")
    sitting((99200099, "Antikorupcijos komisija"), "Antikorupcijos komisijos posėdis", 2, "13:00", "Seimo III rūmai")
    body = "\n".join(
        f'<SeimoPadalinys padalinio_id="{unit_id}" padalinio_pavadinimas="{seimas.esc(name)}">\n' + "\n".join(rows) + "\n</SeimoPadalinys>"
        for (unit_id, name), rows in units.items())
    return (seimas.HEADER.format(note=SITTINGS_NOTE) + "\n"
            '<SeimoInformacija pavadinimas="Seimo komitetų ir komisijų posėdžiai" suformavimo_laikas="{{day:0}} 07:00:00" '
            'šaltinis="www.lrs.lt" tiekėjas="Seimo kanceliarija" licencija="CC BY 4.0">\n<SeimoKadencija kadencijos_id="10">\n'
            + body + "\n</SeimoKadencija>\n</SeimoInformacija>\n")


def build() -> tuple[dict[str, str], list[str], str]:
    files: dict[str, str] = {seimas.MEMBERS_FILE: seimas.members_file()}

    def add(more: dict[str, str]) -> None:
        clash = files.keys() & more.keys()
        assert not clash, f"written twice: {sorted(clash)}"
        files.update(more)

    add(seimas.revoted_base_files())
    add({"p2b.ad_seimo_kk_posedziai.xml": committee_sittings_file()})
    closed, closed_sittings = demo_closed_bills.files()
    add(closed)
    recent, recent_sittings, report, agenda = standin_agenda.files()
    add(recent)
    add({"p2b.ad_seimo_posedziai@sesijos_id=99000102.xml": (
        seimas.HEADER.format(note=SESSION_NOTE) + "<SeimoInformacija>\n"
        '  <SeimoSesija sesijos_id="99000102" pavadinimas="Rudens sesija" data_nuo="2026-09-10" data_iki="">\n'
        '    <SeimoPosėdis posėdžio_id="99001101" numeris="241" tipas="Rytinis" pradžia="2026-09-15 10:00" pabaiga="2026-09-15 13:15"/>\n'
        + "\n".join(recent_sittings + closed_sittings) + "\n  </SeimoSesija>\n</SeimoInformacija>\n")})
    return files, report, agenda


def main() -> int:
    files, report, agenda = build()
    check = "--check" in sys.argv[1:]
    present = {p.relative_to(seimas.RECENT).as_posix() for p in seimas.RECENT.rglob("*") if p.is_file()}
    stale = sorted(present - files.keys())
    if check:
        differs = [name for name, text in sorted(files.items())
                   if not (seimas.RECENT / name).exists() or (seimas.RECENT / name).read_text(encoding="utf-8") != text]
        if not AGENDA.exists() or AGENDA.read_text(encoding="utf-8") != agenda:
            differs.append(AGENDA.relative_to(seimas.ROOT).as_posix())
        for name in differs:
            print(name)
        for name in stale:
            print(f"{name} (not written by this script)")
        if not differs and not stale:
            print("up to date")
        return 1 if differs or stale else 0
    for name in stale:
        (seimas.RECENT / name).unlink()
    for name, text in files.items():
        path = seimas.RECENT / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8", newline="\n")
    AGENDA.write_text(agenda, encoding="utf-8", newline="\n")
    print(f"wrote {len(files)} files to {seimas.RECENT.relative_to(seimas.ROOT).as_posix()}" + (f", removed {len(stale)}" if stale else ""))
    print("\n".join(report))
    return 0


if __name__ == "__main__":
    sys.exit(main())
