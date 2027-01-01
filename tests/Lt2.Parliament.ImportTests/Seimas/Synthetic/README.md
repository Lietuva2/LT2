# Synthetic Seimas responses — invented, NOT recorded

Every file here was written by Lietuva 2.0, not received from the Seimas. Each one starts with the comment
`LT2-SYNTHETIC`, and the stand-in service (`tools/Lt2.SeimasStandIn`) also sends the header `X-Lt2-Synthetic` with
it, so whatever the import stores from them is marked as invented and the site says so on every page.

These fixtures give the stand-in and tests repeatable input. Their shape comes from the evidence listed in
[`../ASSUMPTIONS.md`](../ASSUMPTIONS.md). Real responses go to [`../Recorded/`](../Recorded/), never here.

File names: `<service>.xml`, or `<service>@<parameter>=<value>.xml` for a request with a query parameter. The stand-in
answers a known service asked about an unknown identifier with an empty `<SeimoInformacija/>`.

## The invented parliament

Term 10 (2024–2028). All identifiers start with 99, which no Seimas identifier seen so far does, so these rows cannot
be confused with real ones. Only 14 of the 141 seats are filled: the **totals** of each vote are Seimas-wide numbers
(XVP-0412: 71 : 38 after presentation, 74 : 44 after consideration), so the per-MP votes here never add up to the
totals. The per-MP list of a vote includes every sitting MP of the 14, with an empty `kaip_balsavo` for one who did not
vote. The real results all carry the same standing `komentaras` (register R21), which the import drops unless the rows do
not add up; here they never do, so every synthetic vote with rows carries that sentence (design 7.2). The synthetic
results leave `komentaras` empty, except 99100004, whose note stands for one the Seimas gives on a single vote.

| `asmens_id` | MP | Nominated by | Faction (ballot label) | Notes |
|---|---|---|---|---|
| 99000001 | Jonas Petraitis | Reformų partija | RPF | votes against XVP-0412 while his faction votes for |
| 99000002 | Marius Ąžuolaitis | Reformų partija | RPF | faction elder; constituency |
| 99000003 | Eglė Beržinytė | Reformų partija | RPF | chairs the budget committee |
| 99000004 | Vytautas Klevinskas | Reformų partija | RPF | constituency |
| 99000005 | Ona Jonaitienė | Pilietinė sąjunga | PSF | faction elder |
| 99000006 | Laima Uosytė | Pilietinė sąjunga | PSF | chairs the social affairs committee |
| 99000007 | Darius Liepaitis | Pilietinė sąjunga | PSF until 2026-04-30, then RAF | **changed faction** |
| 99000008 | Asta Pušinskienė | Pilietinė sąjunga | PSF | |
| 99000009 | Kęstutis Gluosnis | Regionų aljansas | RAF | faction elder |
| 99000010 | Indrė Eglaitė | Regionų aljansas | RAF | |
| 99000011 | Tadas Alksninis | Regionų aljansas | RAF | **mandate ended** 2026-04-15 |
| 99000012 | Gintarė Šermukšnytė | Regionų aljansas | RAF | |
| 99000013 | Aurelija Kadagytė | Regionų aljansas | RAF | mandate from 2026-04-21 (took Alksninis's seat) |
| 99000014 | Rasa Ievaitė | Reformų partija | RPF until 2026-04-30, then MG | **left the faction for the mixed group**, which is not a faction |

Factions: Reformų partijos frakcija (99100001), Pilietinės sąjungos frakcija (99100002), Regionų aljanso frakcija
(99100003); the mixed group, Mišri Seimo narių grupė (99100009), is a group, not a faction. Committees: Biudžeto ir finansų komitetas (99200001), Socialinių reikalų ir darbo komitetas (99200002).
Official addresses are `pavyzdys.<vardas>.<pavardė>@lrs.lt`, so no invented address can be a real mailbox's.

## Sittings and votes

| Sitting | Date | Item | Vote | What it exercises |
|---|---|---|---|---|
| 99001001 | 2026-03-17 | agenda | 99100001 procedural | an MP who did not vote; no bill |
| | | XVP-0412 presentation | 99100002, 71 : 38 : 14 | Regionų aljanso frakcija splits 2 : 2, a **free vote** |
| | | XVP-0533 presentation | 99100003 | **approved by consensus**: no per-MP votes, no results file |
| 99001002 | 2026-04-14 | XVP-0618 presentation | 99100004, 64 : 20 : 30 | the official **mismatch note**; PSF free (2 : 2) |
| 99001003 | 2026-05-19 | XVP-0412 consideration | 99100005 amendment | after the faction change and the new mandate |
| | | | 99100006, 74 : 44 : 10 | stage result; Liepaitis votes in RAF |
| 99001101 | 2026-09-15 | agenda | 99100101 procedural | autumn session |
| | | XVP-0618 consideration | 99100102 | PSF exactly two thirds (2 of 3); RAF 3 of 5 = free |

XVP-0412's adoption is still planned. Open data lists only sittings that have started, so it is not here.

`p2b.tais_docs` (the day's TAIS projects, design 7.2) names XVP-0412 with another title and link, XVP-0618's second
revision, and a ministry's project (`26-00412`): only known bills, so it creates none and changes nothing (an agenda's
title and link stand). Import tests give it other answers to create and fill bills.

`p2b.ad_seimo_kk_posedziai` (the committee sittings, design 8.32.1) lists, for the import tests' 2026-11-12: the budget
committee's sitting on 2026-11-18 (99300001), a joint closed sitting of both committees listed under the budget committee
(99300003), an extraordinary one (99300004), a called-off one (99300006) and one in October, more than a week back
(99300008, only its agenda is asked for); the social committee's remote sitting (99300002) and hearings (99300005, no sitting); and a
commission's sitting (99300007, no committee's). The agendas (`p2b.ad_seimo_kk_pos_darb@posedzio_id=…`): 99300001 leads
XVP-0412 and XVP-0533 (a title with "|") and holds an additional committee's bill, an EU document and two other items,
each naming invented staff, which are never read; 99300002 is not drawn up; the joint 99300003 leads XVP-0618, which the
import does not enter; 99300004 holds no bill. So the budget committee's 2026-11-18 holds two bills, and no other day
changes.

`data.gov.lt/pasiulyti_ta.json` stands for data.gov.lt's proposals to draft acts (dataset 2611, design 7.2; JSON, so its
`LT2-SYNTHETIC` mark is the `_lt2` field). Of its eight rows the import keeps five: on XVP-0412 one by Jonas Petraitis,
a group's of four MPs on the second revision, a withdrawn one by an author who is no MP (Petras Pavyzdys, with a double
space), and an association's with the persons' names withheld (`CENZŪRUOTA`); one by Ona Jonaitienė on XVP-0618. It drops
a committee's conclusion (`IŠVADA`), a proposal to a bill it does not know (XVP-9999) and one to a ministry's project.

`data.gov.lt/teises_aktai.json` stands for the data portal's Register of Legal Acts (dataset 2613, design 7.2; JSON, its
`LT2-SYNTHETIC` mark is the `_lt2` field). Of its four rows the import keeps two: a law with a note on another in-force
day, and a resolution that ceases to be in force; it drops one whose address is not on e-tar.lt and one without an adoption
day. No bill here has an adoption-stage result, so none matches; the integration tests invent those.

## Statistics by hand

Seven votes have per-MP results (99100003 is a consensus vote and counts nowhere). A faction's position is the option at
least two thirds of its members who voted chose; "free" when no option reaches that. The mixed group (label MG) has no
position and its votes are neither counted nor free [decided 2026-11-12].

| MP | Recorded votes in mandate | Took part | With faction / faction had a position and MP voted | Free votes MP took part in |
|---|---|---|---|---|
| Jonas Petraitis | 7 | 7 | 5 / 7 | 0 |
| Ona Jonaitienė | 7 | 7 | 5 / 6 | 1 |
| Darius Liepaitis | 7 | 6 | 3 / 4 | 2 |
| Tadas Alksninis | 3 | 2 | 1 / 1 | 1 |
| Aurelija Kadagytė | 4 | 4 | 2 / 2 | 2 |
| Rasa Ievaitė | 7 | 7 | 3 / 3 (the four mixed-group votes have no figure) | 0 |

`tests/Lt2.Parliament.ImportTests/Import/ImportTests.cs` checks these numbers after a full import.

## The local stack's larger parliament (not here)

The stand-in container also loads its overlay, `tools/Lt2.SeimasStandIn/Recent`, over these files; tests never do. There
the parliament has the real Seimas's shape: these 14 MPs unchanged and 128 more (141 seated), in seven invented groups of
the real sizes (Reformų partijos frakcija 52, Pilietinės sąjungos 28, Regionų aljanso 17, Atviros visuomenės partijos 13,
Darnos sąjūdžio 11, Bendruomenių sąjungos 9, the mixed group 11), the votes above again with the ballots of all 141 (these
14 rows and the totals unchanged; the factions' positions and the statistics above hold for these files only), and the recent and upcoming sitting days.
`python tools/standin_overlay.py` writes it (fixed seeds); edit the generators, not the files.
