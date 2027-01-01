# Register of assumptions about the Seimas open data

Every element, attribute, value, format, query parameter and behaviour the parsers and the import rely on, each marked
**seen** (seen in a live response, with the source) or **assumed**. `AGENTS.md` says to confirm any field not seen live
before relying on it. To check the register against the official feeds, run the live
contract suite (`LT2_SEIMAS_LIVE=1`, see `Recorded/README.md`) and it reports on every line.

Sources of "seen":

- **live XML**: official `apps.lrs.lt/sip` responses for term 10, session 145, sittings -502176, -502205 and -502206, and vote -60034;
  `p2b.tais_docs` of 2026-11-25 (lines marked with that date); `p2b.ad_seimo_kk_posedziai` and `p2b.ad_seimo_kk_pos_darb` of 2026-12-21; and session 145's sittings and the agendas of sittings
  -502206, -502207 and -502208, read through 2026-12-01 before and after the day's two sittings began (lines marked with
  that date);
- the following are from the September 2026 discovery work on the `docs` branch:

- **notes**: `discovery/design-notes.md`, section 3 "Seimas open data";
- **fetch_vote**: `discovery/prototypes/seimas-vote-hemicycle/fetch_vote.py`, whose regular expressions matched live
  responses of `p2b.ad_sp_balsavimo_rezultatai` (vote `-60034`, 2026-09-15);
- **design**: `design/07-mp-profiles.md` (section 7.1), endpoints marked ✔ (checked September 2026);
- **AGENTS**: `agents/seimas-data.md`.

How the tests use this file:

- `RegisterTests` parses every synthetic response while recording each element and attribute the parsers read, and
  requires the `element` and `attribute` lines of each service to be exactly that set: a parser cannot read a name that
  is not here, and no line here is stale.
- `LiveContractTests` checks every line against the real responses. Verdicts: **confirmed**, **contradicted** (the
  response has the context but not this), **not observed** (the sample did not contain the case, for example no
  consensus vote), **manual** (a behaviour no single response can show).

Columns: `Within` is the element an element is looked for under, or an attribute's element; `(document)` means anywhere
in the response, so neither the root element's name nor the nesting depth is relied on; `(root)` means the response's
root element, relied on only where an empty list is taken as news. Elements are matched by local name; a namespace on
the real elements would contradict every element line.

| Id | Service | Kind | Name | Within | Status | Evidence | Relied on for |
|---|---|---|---|---|---|---|---|
| T1 | p2b.ad_seimo_kadencijos | element | SeimoKadencija | (document) | assumed | | one row per term |
| T2 | p2b.ad_seimo_kadencijos | attribute | kadencijos_id | SeimoKadencija | seen | live XML | term key |
| T3 | p2b.ad_seimo_kadencijos | attribute | pavadinimas | SeimoKadencija | assumed | | term name |
| T4 | p2b.ad_seimo_kadencijos | attribute | data_nuo | SeimoKadencija | assumed | | term start |
| T5 | p2b.ad_seimo_kadencijos | attribute | data_iki | SeimoKadencija | seen | live XML | term end; empty while current |
| M1 | p2b.ad_seimo_nariai | element | SeimoNarys | (document) | assumed | | one row per MP of the term |
| M2 | p2b.ad_seimo_nariai | attribute | asmens_id | SeimoNarys | seen | notes: "asmens_id stays the same across terms" | person key, stable for life |
| M3 | p2b.ad_seimo_nariai | attribute | vardas | SeimoNarys | seen | live XML | first name |
| M4 | p2b.ad_seimo_nariai | attribute | pavardė | SeimoNarys | seen | live XML | last name |
| M5 | p2b.ad_seimo_nariai | attribute | lytis | SeimoNarys | seen | live XML | gender (optional) |
| M6 | p2b.ad_seimo_nariai | attribute | data_nuo | SeimoNarys | seen | live XML | mandate start |
| M7 | p2b.ad_seimo_nariai | attribute | data_iki | SeimoNarys | seen | notes: "data_iki marks the end of a mandate" | mandate end; "former MP" |
| M8 | p2b.ad_seimo_nariai | attribute | iškėlusi_partija | SeimoNarys | seen | notes | nominating party |
| M9 | p2b.ad_seimo_nariai | attribute | išrinkimo_būdas | SeimoNarys | seen | live XML | list election or constituency, written in the same field |
| M11 | p2b.ad_seimo_nariai | attribute | kadencijų_skaičius | SeimoNarys | seen | notes | terms served |
| M12 | p2b.ad_seimo_nariai | element | Pareigos | SeimoNarys | seen | notes: memberships with dates (`Pareigos`) in the MP record | faction, committee and other memberships |
| M13 | p2b.ad_seimo_nariai | attribute | padalinio_id | Pareigos | assumed | | body key |
| M14 | p2b.ad_seimo_nariai | attribute | padalinio_pavadinimas | Pareigos | assumed | | body name, and its kind (M23) |
| M15 | p2b.ad_seimo_nariai | attribute | pareigos | Pareigos | assumed | | role in the body |
| M16 | p2b.ad_seimo_nariai | attribute | data_nuo | Pareigos | seen | live XML | membership start |
| M17 | p2b.ad_seimo_nariai | attribute | data_iki | Pareigos | seen | live XML | membership end; faction at the time of a vote |
| M18 | p2b.ad_seimo_nariai | element | Kontaktai | SeimoNarys | seen | notes: `<Kontaktai rūšis="El. p." reikšmė="…@lrs.lt"/>` | official contacts |
| M19 | p2b.ad_seimo_nariai | attribute | rūšis | Kontaktai | seen | notes | contact kind |
| M20 | p2b.ad_seimo_nariai | attribute | reikšmė | Kontaktai | seen | notes | contact value |
| M21 | p2b.ad_seimo_nariai | value | rūšis=El. p. | Kontaktai | seen | notes (145 records in Sept 2026) | the official `@lrs.lt` address |
| M22 | p2b.ad_seimo_nariai | behaviour | an MP whose mandate ended is still listed, with data_iki | SeimoNarys | seen | notes | former MPs keep their profile |
| M23 | p2b.ad_seimo_nariai | behaviour | a body's kind can be read from its name (frakcija, komitetas, komisija, grupė) | Pareigos | assumed | design 7.1: lists of bodies are separate services, not confirmed | faction vs committee; the mixed group ("…grupė") is not a faction, so has no position (decided 2026-11-12) |
| M24 | p2b.ad_seimo_nariai | attribute | parlamentinės_grupės_id | Pareigos | seen | live XML | group key |
| M25 | p2b.ad_seimo_nariai | attribute | parlamentinės_grupės_pavadinimas | Pareigos | seen | live XML | group name |
| S1 | p2b.ad_seimo_sesijos | element | SeimoSesija | (document) | assumed | | one row per session |
| S2 | p2b.ad_seimo_sesijos | attribute | sesijos_id | SeimoSesija | seen | live XML | session key |
| S3 | p2b.ad_seimo_sesijos | attribute | pavadinimas | SeimoSesija | assumed | | session name |
| S4 | p2b.ad_seimo_sesijos | attribute | data_nuo | SeimoSesija | assumed | | session start |
| S5 | p2b.ad_seimo_sesijos | attribute | data_iki | SeimoSesija | assumed | | session end; empty while it runs |
| P1 | p2b.ad_seimo_posedziai | element | SeimoPosėdis | (document) | assumed | | one row per sitting |
| P2 | p2b.ad_seimo_posedziai | attribute | posėdžio_id | SeimoPosėdis | seen | live XML | sitting key |
| P3 | p2b.ad_seimo_posedziai | attribute | numeris | SeimoPosėdis | assumed | | sitting number (optional); orders the sittings that have not started, to pick the next ones whose agenda is read (design 7.2) |
| P4 | p2b.ad_seimo_posedziai | attribute | tipas | SeimoPosėdis | assumed | | morning, evening… (optional) |
| P5 | p2b.ad_seimo_posedziai | attribute | pradžia | SeimoPosėdis | seen | live XML 2026-12-01 (sitting -502206: "2026-12-01 10:00") | the sitting started, and when: the refetch window, a sitting day, the approved agenda (design 7.2, 8.4) |
| P6 | p2b.ad_seimo_posedziai | attribute | pabaiga | SeimoPosėdis | assumed | | end time (optional) |
| P7 | p2b.ad_seimo_posedziai | behaviour | the session's sittings ahead are listed with an empty pradžia and pabaiga until each one starts | SeimoPosėdis | seen | session 145, rows -502214 onward; live XML 2026-12-01 (-502206 and -502207 before they began, -502208 onward) | stored as not started, dated by their agenda (A9); nothing that means "held" reads them (design 7.2) |
| P8 | p2b.ad_seimo_posedziai | behaviour | a sitting's pradžia appears within about half an hour after it began | SeimoPosėdis | seen | live XML 2026-12-01 (-502206 began 10:00, pradžia by 10:21; -502207 began 14:00, pradžia by 14:22) | the day's agenda counts as approved from the first run that sees it; on a sitting day the import runs every 15 minutes (design 7.2, 8.4) |
| P9 | p2b.ad_seimo_posedziai | element | Stenograma | SeimoPosėdis | seen | live XML 2026-12-21 (session 145: one per sitting once published, beside `Protokolas` and `VaizdoĮrašas`) | the sitting's stenogram (design 8.29.4) |
| P10 | p2b.ad_seimo_posedziai | attribute | stenogramos_nuoroda | Stenograma | seen | live XML 2026-12-21 (-502217: `https://e-seimas.lrs.lt/portal/legalAct/lt/TAK/53504b40fae211f18945f85c0859be65`) | the stenogram's e-seimas document, read for the debate summaries (design 8.29.4) |
| A1 | p2b.ad_sp_darbotvarke | element | DarbotvarkėsKlausimas | (document) | seen | live XML | agenda item |
| A2 | p2b.ad_sp_darbotvarke | attribute | darbotvarkės_klausimo_id | KlausimoStadija | seen | live XML | agenda stage key |
| A3 | p2b.ad_sp_darbotvarke | attribute | numeris | DarbotvarkėsKlausimas | seen | live XML | agenda item number; finds the items of a group of items voted on together (E16) |
| A4 | p2b.ad_sp_darbotvarke | attribute | pavadinimas | DarbotvarkėsKlausimas | seen | live XML | title may be blank (sitting -502050, stage -97201); otherwise it may end in a bill number and version |
| A5 | p2b.ad_sp_darbotvarke | element | KlausimoStadija | DarbotvarkėsKlausimas | seen | live XML | one row per stage of an item |
| A6 | p2b.ad_sp_darbotvarke | attribute | pavadinimas | KlausimoStadija | seen | live XML | name of the stage |
| A7 | p2b.ad_sp_darbotvarke | attribute | dokumento_nuoroda | KlausimoStadija | seen | live XML | e-seimas link |
| A8 | p2b.ad_sp_darbotvarke | element | SeimoPosėdis | (document) | seen | live XML 2026-12-01 (sittings -502206, -502207) | the sitting the agenda is for, which carries its planned time |
| A9 | p2b.ad_sp_darbotvarke | attribute | laikas_nuo | SeimoPosėdis | seen | live XML 2026-12-01 (-502206: "2026-12-01 10:00", -502207: "2026-12-01 14:00", both before the sitting began) | the planned start: dates a sitting that has not started (design 7.2); an item's own laikas_nuo is a time of day and is not read |
| A10 | p2b.ad_sp_darbotvarke | attribute | laikas_iki | SeimoPosėdis | seen | live XML 2026-12-01 (-502206: "2026-12-01 13:00") | the planned end, stored |
| A11 | p2b.ad_sp_darbotvarke | behaviour | a sitting's agenda lists its proposed items before the sitting starts; the Seimas approves the day's agenda in the day's first sitting ("Dienos darbotvarkės tvirtinimas") | DarbotvarkėsKlausimas | seen | live XML 2026-12-01 (-502206: 24 items by 09:17, -502207: 44 items, both before either began; -502208, two days ahead: none; approval vote at 10:10) | the agendas of the next sittings are read before they start; the day counts as approved only once a sitting of it started (design 8.4) |
| E1 | p2b.ad_seimo_posedzio_eiga_full | parameter | posedzio_id |  | seen | live XML | one request per sitting |
| E2 | p2b.ad_seimo_posedzio_eiga_full | element | balsavimas | (document) | seen | live XML | one row per vote in the proceedings |
| E3 | p2b.ad_seimo_posedzio_eiga_full | element | balsavimas | darbotvarkes-klausimas | seen | live XML | the item's votes |
| E4 | p2b.ad_seimo_posedzio_eiga_full | attribute | kl_stad_id | darbotvarkes-klausimas | seen | live XML | the item key shared with the agenda, when present |
| E5 | p2b.ad_seimo_posedzio_eiga_full | attribute | bals_id | balsavimas | seen | live XML | vote key; the results request |
| E6 | p2b.ad_seimo_posedzio_eiga_full | element | nuo | balsavimas | seen | live XML | vote time |
| E7 | p2b.ad_seimo_posedzio_eiga_full | element | aprasas | balsavimas | seen | live XML | wording and official outcome, including Pritarta and Nepritarta |
| E8 | p2b.ad_seimo_posedzio_eiga_full | element | antraste | balsavimas | seen | live XML | vote numbers or consensus heading |
| E9 | p2b.ad_seimo_posedzio_eiga_full | value | aprasas or antraste contains "bendru sutarimu" | balsavimas | seen | live XML | consensus votes |
| E10 | p2b.ad_seimo_posedzio_eiga_full | attribute | svarst_kl_stad_id | darbotvarkes-klausimas | seen | live XML | discussion key, including votes on a group of items |
| E11 | p2b.ad_seimo_posedzio_eiga_full | element | nr | darbotvarkes-klausimas | seen | live XML | agenda number in proceedings |
| E12 | p2b.ad_seimo_posedzio_eiga_full | element | pavadinimas | darbotvarkes-klausimas | seen | live XML | title for an item absent from the agenda |
| E13 | p2b.ad_seimo_posedzio_eiga_full | element | stadija | darbotvarkes-klausimas | seen | live XML | actual stage of the discussion |
| E14 | p2b.ad_seimo_posedzio_eiga_full | attribute | kl_gr_id | darbotvarkes-klausimas | seen | live XML (sittings -502205, -502206) | the group of items a discussion belongs to: a vote listed under a group is on each of its items' bills |
| E15 | p2b.ad_seimo_posedzio_eiga_full | element | darbotvarkes-klausimas | (document) | seen | live XML | every discussion, to find the items of a voted group that carry no vote themselves |
| E16 | p2b.ad_seimo_posedzio_eiga_full | behaviour | a vote on a group of items is listed only under the group's own discussion (`pavadinimas` "Klausimų grupė", a `kl_gr_id`, no `kl_stad_id`, no bill), whose `nr` lists its items' agenda numbers separated by commas ("1 -  5. 1, 1 -  5. 2"), written as the agenda writes them less its trailing dot ("1 -  5. 1."); an item of the group may also stand on its own with the group's `kl_gr_id`, without the vote; a group moved to the day's other sitting keeps the numbers of the agenda that listed it ("2 -  4. 1, 2 -  4. 2" voted on in the morning), and no number is in two agendas of one day | darbotvarkes-klausimas | seen | live XML (sitting -502206, 2026-12-01: group -5505, votes -60882 and -60883 on XVP-1986, XVP-2110, XVP-2111, XVP-2112; sitting -502205: four groups); checked 2026-12-28 on all 218 sittings held since the term began: 59 of 1 068 votes on groups name items only the day's other agenda lists, as -60166 of sitting -502182 does (XVP-1446, listed by -502183) | the vote's bills (`SeimasParsers.AgendaNumber` matches the numbers; design 7.2) |
| E17 | p2b.ad_seimo_posedzio_eiga_full | element | kalbos | darbotvarkes-klausimas | seen | live XML 2026-12-01 (sitting -502207, item XVP-2044) | the discussion's speeches (design 8.29.1) |
| E18 | p2b.ad_seimo_posedzio_eiga_full | element | kalbetojas | kalbos | seen | live XML 2026-12-01 (sitting -502207, item XVP-2044) | one speech |
| E19 | p2b.ad_seimo_posedzio_eiga_full | attribute | klb_id | kalbetojas | seen | live XML 2026-12-01 (sitting -502207, item XVP-2044) | the speech's key |
| E20 | p2b.ad_seimo_posedzio_eiga_full | attribute | asm_id | kalbetojas | seen | live XML 2026-12-01 (sitting -502207, item XVP-2044) | the MP who spoke (the MPs' `asmens_id`); missing for anyone else, who has `pran_id` instead |
| E21 | p2b.ad_seimo_posedzio_eiga_full | element | asmuo | kalbetojas | seen | live XML 2026-12-01 (sitting -502207, item XVP-2044) | the speaker's name, "Vardas Pavardė" |
| E22 | p2b.ad_seimo_posedzio_eiga_full | element | pareigos | kalbetojas | seen | live XML 2026-12-01 (sitting -502207, item XVP-2044) | the post of a speaker who is not an MP ("Susisiekimo viceministrė") |
| E23 | p2b.ad_seimo_posedzio_eiga_full | element | nuo | kalbetojas | seen | live XML 2026-12-01 (sitting -502207, item XVP-2044) | the speech's start |
| E24 | p2b.ad_seimo_posedzio_eiga_full | element | iki | kalbetojas | seen | live XML 2026-12-01 (sitting -502207, item XVP-2044) | the speech's end |
| E25 | p2b.ad_seimo_posedzio_eiga_full | behaviour | questions to the rapporteur and the answers are speeches of their own (an MP's 34-second question between two of the vice-minister's rows); a speech is not marked as a question, a presentation or a motive; a sitting's speeches are listed within hours of its end | kalbetojas | seen | live XML 2026-12-01 (sitting -502207, item XVP-2044): the evening sitting ended 17:59, its speeches were there at 20:35 | one card per speaker gathers all their speeches (design 8.29.1) |
| R0 | p2b.ad_sp_balsavimo_rezultatai | element | BendriBalsavimoRezultatai | SeimoNariųBalsavimas | seen | live XML | group containing the totals |
| R1 | p2b.ad_sp_balsavimo_rezultatai | element | BendriBalsavimoRezultatai | (document) | seen | fetch_vote | totals; its absence means no result |
| R2 | p2b.ad_sp_balsavimo_rezultatai | attribute | balsavimo_id | SeimoNariųBalsavimas | seen | live XML | which vote the result is for |
| R3 | p2b.ad_sp_balsavimo_rezultatai | attribute | už | BendriBalsavimoRezultatai | seen | fetch_vote; notes (68 for in -60034) | total for |
| R4 | p2b.ad_sp_balsavimo_rezultatai | attribute | prieš | BendriBalsavimoRezultatai | seen | fetch_vote; notes (14 against) | total against |
| R5 | p2b.ad_sp_balsavimo_rezultatai | attribute | susilaikė | BendriBalsavimoRezultatai | seen | fetch_vote; notes (23 abstained) | total abstained |
| R6 | p2b.ad_sp_balsavimo_rezultatai | attribute | balsavo | BendriBalsavimoRezultatai | seen | live XML | how many voted |
| R7 | p2b.ad_sp_balsavimo_rezultatai | attribute | viso | BendriBalsavimoRezultatai | seen | live XML | seats (optional) |
| R8 | p2b.ad_sp_balsavimo_rezultatai | attribute | komentaras | BendriBalsavimoRezultatai | seen | live XML | the Seimas's note shown with the result, unless it is only the standing disclaimer (R21) |
| R9 | p2b.ad_sp_balsavimo_rezultatai | element | IndividualusBalsavimoRezultatas | (document) | seen | live XML | one row per MP |
| R10 | p2b.ad_sp_balsavimo_rezultatai | attribute | asmens_id | IndividualusBalsavimoRezultatas | assumed | | ballot → person; without it the import matches by name |
| R11 | p2b.ad_sp_balsavimo_rezultatai | attribute | vardas | IndividualusBalsavimoRezultatas | seen | fetch_vote | name match |
| R12 | p2b.ad_sp_balsavimo_rezultatai | attribute | pavardė | IndividualusBalsavimoRezultatas | seen | fetch_vote | name match |
| R13 | p2b.ad_sp_balsavimo_rezultatai | attribute | frakcija | IndividualusBalsavimoRezultatas | seen | fetch_vote | faction at the time of the vote; two-thirds rule |
| R14 | p2b.ad_sp_balsavimo_rezultatai | attribute | kaip_balsavo | IndividualusBalsavimoRezultatas | seen | fetch_vote | the MP's choice |
| R15 | p2b.ad_sp_balsavimo_rezultatai | value | kaip_balsavo=Už, Prieš, Susilaikė | IndividualusBalsavimoRezultatas | seen | live XML | for, against, abstained |
| R16 | p2b.ad_sp_balsavimo_rezultatai | value | kaip_balsavo= (empty) | IndividualusBalsavimoRezultatas | seen | fetch_vote counts an empty value as "nebalsavo" | did not vote |
| R17 | p2b.ad_sp_balsavimo_rezultatai | behaviour | every sitting MP has a row, including those who did not vote | IndividualusBalsavimoRezultatas | seen | fetch_vote (empty values); notes (105 of 140 voted) | participation |
| R18 | p2b.ad_sp_balsavimo_rezultatai | behaviour | a consensus vote has no per-MP rows | IndividualusBalsavimoRezultatas | seen | notes | consensus votes count nowhere |
| R19 | p2b.ad_sp_balsavimo_rezultatai | behaviour | per-MP rows sum to the totals | BendriBalsavimoRezultatai | seen | notes (-60034 summed exactly); local import 2026-11-24 (all 6 295 results of term 10 summed exactly) | the ballot counts beside the result (design 8.17); a result whose rows do not sum carries lrs.lt's sentence (design 7.2) |
| R20 | p2b.ad_sp_balsavimo_rezultatai | value | frakcija=MG | IndividualusBalsavimoRezultatas | seen | fetch_vote only: the September 2026 prototype places "MG" (the mixed group) last; seen nowhere else | nothing: the mixed group is recognised by its membership's body (M23, not a faction), never by this label |
| R21 | p2b.ad_sp_balsavimo_rezultatai | behaviour | every result carries the same komentaras, "Elektroninėmis priemonėmis gauti individualūs balsavimo rezultatai neatitinka protokole įrašytų suminių rezultatų", whether or not its rows sum | BendriBalsavimoRezultatai | seen | local import 2026-11-24 (6 295 of 6 295 results of term 10, each summing exactly) | `VoteRules.OfficialNote` drops it unless the rows really do not add up (R19; design 7.2) |
| D1 | p2b.tais_docs | element | Document | (document) | seen | live XML 2026-11-25 (133 documents) | one row per project with an event in TAIS that day |
| D2 | p2b.tais_docs | attribute | projectRegistrationNo | Document | seen | live XML 2026-11-25 | the bill's number, its revision dropped (D5) |
| D3 | p2b.tais_docs | attribute | title | Document | seen | live XML 2026-11-25 | a new bill's title; a known bill's only when it has none |
| D4 | p2b.tais_docs | attribute | url | Document | seen | live XML 2026-11-25 (`https://e-seimas.lrs.lt/portal/legalAct/lt/TAP/…`) | the bill's e-seimas link when it has none |
| D5 | p2b.tais_docs | behaviour | a Seimas bill's projectRegistrationNo is its registration number, a revision written after it (XVP-1334(2), XIVP-3900(2)); other institutions' projects are numbered otherwise (26-14366) | Document | seen | live XML 2026-11-25 (21 of 133 documents are Seimas bills) | which projects are bills (`BillNumbers.Whole`); several revisions of one bill: the highest wins |
| D6 | p2b.tais_docs | behaviour | one answer, without parameters, holds only the projects with an event in TAIS on the current day (eventsDate) | TAISProjEvents | seen | live XML 2026-11-25 (`eventsDate="2026-11-25"`) | a day not read is not read later; earlier bills come from the agendas |
| D7 | p2b.tais_docs | behaviour | the answer is made anew during the day (creationDate), so a later request sees the day's later events | TAISProjEvents | assumed | one answer seen, `creationDate="2026-11-25 15:00:00"` | asked at most hourly (`ImportSchedule.IsProjectsDue`) |
| D8 | p2b.tais_docs | element | relatedDoc | (document) | seen | live XML 2026-12-21 (1 111 related documents, 33 "Pagrindinio komiteto išvada", 27 "Pagrindinio komiteto papildoma išvada") | a project's related document; the main committees' conclusions are read (design 8.32.3) |
| D9 | p2b.tais_docs | attribute | sort | relatedDoc | seen | live XML 2026-12-21 | the document's kind: "Pagrindinio komiteto išvada" or "… papildoma išvada" is a conclusion |
| D10 | p2b.tais_docs | attribute | registrationNo | relatedDoc | seen | live XML 2026-12-21 (`XVP-1810(2)`) | the bill the conclusion is for, its revision dropped (D5) |
| D11 | p2b.tais_docs | attribute | itemType | relatedDoc | seen | live XML 2026-12-21 (`TAK`) | only TAK documents are read |
| D12 | p2b.tais_docs | attribute | oid | relatedDoc | seen | live XML 2026-12-21 (32 hexadecimal characters, the id in `rs/legalact/TAK/{oid}/`) | the e-seimas document read |
| D13 | p2b.tais_docs | element | statusChronology | Document | seen | live XML 2026-12-21 (XVP-1810(2), XVP-1812(2)) | a project's status events; how the bill ended (design 7.2) |
| D14 | p2b.tais_docs | element | entry | statusChronology | seen | live XML 2026-12-21 (XVP-1810(2), XVP-1812(2)) | one event, the oldest first |
| D15 | p2b.tais_docs | element | dateFrom | entry | seen | live XML 2026-12-21 (XVP-1810(2), XVP-1812(2)) (`2026-12-17 00:00:00`) | the event's day |
| D16 | p2b.tais_docs | element | operation | entry | seen | live XML 2026-12-21 (XVP-1810(2), XVP-1812(2)) | the event |
| D17 | p2b.tais_docs | attribute | clsValue | operation | seen | live XML 2026-12-21 (XVP-1810(2), XVP-1812(2)) ("Priimtas teisės aktas") | the event's name; the last one is the bill's end when it is "Priimtas teisės aktas" or "Projektas atmestas" |
| D18 | p2b.tais_docs | element | notes | entry | seen | live XML 2026-12-21 (XVP-1810(2), XVP-1812(2)) (`XV-1374`) | the adopted act's number |
| D19 | p2b.tais_docs | value | clsValue=Projektas atmestas | operation | assumed | the e-seimas pages of rejected bills say it (2026-12-22); no rejected bill seen in an open-data answer | a rejected bill; until seen, rejections come from the pages (`BillStatusReader`) |
| D20 | p2b.tais_docs | element | preparedBy | Document | seen | live XML 2026-12-21 (XVP-1810(2), XVP-1812(2)) | who prepared the revision |
| D21 | p2b.tais_docs | element | name | preparedBy | seen | live XML 2026-12-21 (XVP-1810(2), XVP-1812(2)) (`Aplinkos apsaugos komitetas`) | one of them; that an MP is written by name there, with or without "Seimo narys", is assumed |
| C1 | p2b.ad_seimo_kk_posedziai | element | SeimoKomitetoArKomisijosPosėdis | (document) | seen | live XML 2026-12-21 (2 804 sittings of term 10, the earliest 2024-11, the latest 2027-10) | one sitting each: committees' and commissions' sittings, hearings, meetings |
| C2 | p2b.ad_seimo_kk_posedziai | element | SeimoKomitetoArKomisijosPosėdis | SeimoPadalinys | seen | live XML 2026-12-21 | the sitting is listed under its committee or commission |
| C3 | p2b.ad_seimo_kk_posedziai | element | SeimoKomitetoArKomisijosPosėdis | SeimoKadencija | seen | live XML 2026-12-21 (`kadencijos_id="10"`) | the term it belongs to; other terms are passed over |
| C4 | p2b.ad_seimo_kk_posedziai | attribute | padalinio_id | SeimoPadalinys | seen | live XML 2026-12-21 (`padalinio_id="14"` Aplinkos apsaugos komitetas, the same id as the MPs' memberships give) | the committee it is listed under, by the body's Seimas identifier |
| C5 | p2b.ad_seimo_kk_posedziai | attribute | kadencijos_id | SeimoKadencija | seen | live XML 2026-12-21 | the term |
| C6 | p2b.ad_seimo_kk_posedziai | attribute | posėdžio_id | SeimoKomitetoArKomisijosPosėdis | seen | live XML 2026-12-21 ("57203"; the same number is the lrs.lt agenda page's `p_event_id`) | the sitting's key, its agenda's parameter |
| C7 | p2b.ad_seimo_kk_posedziai | attribute | pavadinimas | SeimoKomitetoArKomisijosPosėdis | seen | live XML 2026-12-21 ("Aplinkos apsaugos komiteto posėdis", "… (ATŠAUKTA)", "Bendras uždaras Europos reikalų komiteto ir Užsienio reikalų komiteto posėdis") | which committees sit, and the closed, remote, extraordinary and called-off marks (design 8.32.1) |
| C8 | p2b.ad_seimo_kk_posedziai | attribute | laikas | SeimoKomitetoArKomisijosPosėdis | seen | live XML 2026-12-21 ("2026-12-21 10:00:00") | the sitting's start; no end is given |
| C9 | p2b.ad_seimo_kk_posedziai | attribute | patalpa | SeimoKomitetoArKomisijosPosėdis | seen | live XML 2026-12-21 ("Lietuvos Tarybos salė") | the room |
| C10 | p2b.ad_seimo_kk_posedziai | attribute | vieta | SeimoKomitetoArKomisijosPosėdis | seen | live XML 2026-12-21 ("I r. Lietuvos Tarybos salė", often holds the room again) | the room's place |
| C11 | p2b.ad_seimo_kk_posedziai | element | SeimoInformacija | (root) | seen | live XML 2026-12-21 (`<SeimoInformacija pavadinimas="Seimo komitetų ir komisijų posėdžiai" …>`) | an answer with this root is the whole list, and a sitting ahead it no longer lists is marked gone; any other answer is a format error that changes none |
| C12 | p2b.ad_seimo_kk_posedziai | behaviour | the list holds the term's sittings so far and those planned, about two weeks ahead; a joint sitting is listed once, under one committee, and its title names both | SeimoInformacija | seen | live XML 2026-12-21 (sittings to 2027-01-06; "Ateities komiteto ir Socialinių reikalų ir darbo komiteto bendras posėdis" under Ateities komitetas only) | asked at most hourly (`ImportSchedule.IsCommitteesDue`); a joint sitting is each named committee's (`CommitteeSittingRules.Match`) |
| C13 | p2b.ad_seimo_kk_pos_darb | parameter | posedzio_id | | seen | live XML 2026-12-21 | the agenda of one sitting |
| C14 | p2b.ad_seimo_kk_pos_darb | element | SeimoInformacija | (root) | seen | live XML 2026-12-21 | any other answer is a format error |
| C15 | p2b.ad_seimo_kk_pos_darb | element | SeimoKomitetoArKomisijosPosėdžioDarbotvarkė | (document) | seen | live XML 2026-12-21 (also for a sitting whose agenda is not drawn up, then with no item) | the agenda; no item means not drawn up yet |
| C16 | p2b.ad_seimo_kk_pos_darb | attribute | posėdžio_id | SeimoKomitetoArKomisijosPosėdžioDarbotvarkė | seen | live XML 2026-12-21 | must be the sitting asked for |
| C17 | p2b.ad_seimo_kk_pos_darb | element | SeimoKomitetoArKomisijosPosėdžioDarbotvarkėsKlausimas | SeimoKomitetoArKomisijosPosėdžioDarbotvarkė | seen | live XML 2026-12-21 (22 items of sitting 57086) | one agenda item each |
| C18 | p2b.ad_seimo_kk_pos_darb | attribute | eil_nr | SeimoKomitetoArKomisijosPosėdžioDarbotvarkėsKlausimas | seen | live XML 2026-12-21 ("1", "2", …) | the item's place in the agenda |
| C19 | p2b.ad_seimo_kk_pos_darb | attribute | pavadinimas | SeimoKomitetoArKomisijosPosėdžioDarbotvarkėsKlausimas | seen | live XML 2026-12-21 | the item's title, entered as the bill line's title |
| C20 | p2b.ad_seimo_kk_pos_darb | attribute | projekto_nr | SeimoKomitetoArKomisijosPosėdžioDarbotvarkėsKlausimas | seen | live XML 2026-12-21 ("XVP-1893(2)", "ES-2026-146, COM/2026/710", "221", "GP_XVP-2194", empty) | only a Seimas bill's number and nothing else is a bill (`BillNumbers.Whole`), its revision dropped |
| C21 | p2b.ad_seimo_kk_pos_darb | attribute | stadija | SeimoKomitetoArKomisijosPosėdžioDarbotvarkėsKlausimas | seen | live XML 2026-12-21 ("svarstymas", "pasiūlymų svarstymas", "Svarstymas dėl atitikties Konstitucijai", often empty) | the stage, read by the agendas' one rule (design 8.4) |
| C22 | p2b.ad_seimo_kk_pos_darb | attribute | ar_pagrindinis | SeimoKomitetoArKomisijosPosėdžioDarbotvarkėsKlausimas | seen | live XML 2026-12-21 ("Pagrindinis" or empty) | only the bills of which the committee is the main one are entered (design 8.32.2) |
| C23 | p2b.ad_seimo_kk_pos_darb | attribute | laikas_iki | SeimoKomitetoArKomisijosPosėdžioDarbotvarkėsKlausimas | seen | live XML 2026-12-21 ("2027-01-06 10:45:00") | the latest is the sitting's planned end |
| C24 | p2b.ad_seimo_kk_pos_darb | behaviour | each item names the staff who prepare it (`KlausimoIšvadųRengėjai`, `KlausimoKuratoriai`, first and last names) | SeimoKomitetoArKomisijosPosėdžioDarbotvarkėsKlausimas | seen | live XML 2026-12-21 | never read or stored (personal data the site does not need) |
| F1 | (all) | format | dates are yyyy-MM-dd | data_nuo, data_iki | assumed | | dates |
| F2 | (all) | format | times are Vilnius local time, yyyy-MM-dd HH:mm or with seconds | pradžia, pabaiga, the committee sittings' laikas and laikas_iki, balsavimo_laikas, balsavimas/nuo, the agenda's SeimoPosėdis laikas_nuo and laikas_iki | assumed | | times, stored in UTC |
| F3 | (all) | format | identifiers are integers and may be negative | *_id | seen | notes: vote -60034 | keys (bigint) |
| F4 | (all) | format | responses are well-formed UTF-8 XML without a namespace | | assumed | | parsing |
| F5 | (all) | behaviour | the service sometimes answers without the expected content; asking again helps | | seen | fetch_vote retries up to five times until the totals element appears | malformed answers are retried |
| Q1 | p2b.ad_seimo_nariai | parameter | kadencijos_id | | seen | AGENTS, design ✔ | MPs of term 10 |
| Q2 | p2b.ad_seimo_sesijos | parameter | kadencijos_id | | seen | AGENTS, design ✔ | sessions of a term |
| Q3 | p2b.ad_seimo_posedziai | parameter | sesijos_id | | seen | AGENTS, design ✔ | sittings of a session |
| Q4 | p2b.ad_sp_darbotvarke | parameter | posedzio_id | | seen | AGENTS, design ✔ | agenda of a sitting |
| Q5 | p2b.ad_sp_balsavimo_rezultatai | parameter | balsavimo_id | | seen | AGENTS, design ✔, fetch_vote | results of a vote |
| V4 | (import) | behaviour | stage results are recognised from the wording ("po pateikimo", "po svarstymo", "priimti"; "darbotvarkė" procedural; "pasiūlym" amendment) | aprasas | assumed | design 7.2 asks for rules tested on recorded items | vote kind and stage |

Totals are counted by `RegisterTests.The_register_counts_are_as_reported` and printed at the top of every contract
report.

## Proposals

data.gov.lt's proposals to draft acts (dataset 2611, `get.data.gov.lt/datasets/gov/lrsk/pasiulyti_ta/Pasiulymas`, JSON
from the Spinta API, not the Seimas's own open data) are kept out of the table above, which `RegisterTests` checks for XML
services only. `ProposalParser` and `ProposalRules` rely on these, all **seen** in live answers read in the owner's browser
on 2026-12-14 (2237 rows registered from 2024-11-14, about 1.1 MB, one page), except where marked:

- The answer is an object with a `_data` array, one object per row; `_page.next` appears only when more rows remain (with
  `limit(20000)` it did not; a `next` is a format error, so a cut-off list never deletes proposals).
- `_id` is a UUID that stays with the row (assumed: the same rows read on 2026-12-08 and 2026-12-14 had the same ids).
- `reg_data` is yyyy-MM-dd; the filter `reg_data>="yyyy-MM-dd"` and `select(...)` work as written.
- `reg_nr` is the bill's number with the revision the proposal amends (`XVP-2111`, `XVP-2111(3)`); a ministry's project
  has a number like `26-15273`.
- `pavadinimas` starts with "PASIŪLYMAS" for a proposal; other rows ("IŠVADA", a committee's conclusion) are dropped; a
  withdrawn proposal carries "(atsiimtas)" or "(atsiimti)" (the second assumed).
- `nuoroda` is an https link to the document on e-seimas.
- `seimo_narys` lists authors separated by commas, each as "Seimo narys Vardas Pavardė" or "Seimo narė …", without an
  identifier; `CENZŪRUOTA` stands for persons whose names are withheld; it may be null.
- `parengusi_inst` is null, "Lietuvos Respublikos Seimas" for MPs, or the organisation or institution that proposed.
- The service is sometimes slow or does not answer for hours (seen 2026-12-08): the import then logs a warning and the
  run goes on.

## Legal acts

The Register of Legal Acts as the Lithuanian Data Portal serves it (data.gov.lt dataset 2613, the Seimas Chancellery's
table `teisesaktai_dokumentas` at `api.dataportal.gov.lt`, JSON, not the Seimas's own open data) is also kept out of the
table above. `LegalActParser` and `LegalActMatch` rely on these, all **seen** in live answers on 2026-12-16 (1 313 Seimas
acts adopted from 2024-11-14, about 0.7 MB, one answer), except where marked:

- `POST v1/data/organizations/188605295/tables/teisesaktai_dokumentas/query` with a JSON body `filter`, `sort`, `select`,
  `limit` (at most 100 000) answers `{"data": [...], "total": n, "total_pages": 1, "current_page": 1}`; the filter
  `priemusi_inst=Lietuvos Respublikos Seimas&priimtas._ge=yyyy-MM-dd` works as written, spaces and all.
- `dokumento_id` is 32 hexadecimal characters, unique, and the last part of `nuoroda`,
  `https://e-tar.lt/portal/lt/legalAct/<dokumento_id>`; it stays with the act (assumed).
- `atv_dok_nr` is the act's number (`XV-1325`), unique among the Seimas's acts; `rusis` is "Įstatymas", "Nutarimas",
  "Statutas", "Konstitucinis įstatymas" or "Rezoliucija"; `tar_kodas` is `yyyy-nnnnn`.
- `priimtas`, `paskelbta_tar`, `isigalioja`, `negalioja` are yyyy-MM-dd or null; `priimtas` is the day of the Seimas's
  adoption vote (checked by the title match: 886 of 934 adoption-stage results since June 2025 found an act that day).
- `isigal_sal` is null or free text on parts that come into force on other days ("Įstatymo 2 straipsnio 3 dalis
  įsigalioja 2026-12-12."), up to about 1 200 characters.
- No column names the bill (`XVP-…`); `tekstas_lt`, the act's text, does not either.
- An act is in the table some days after its adoption: the President signs a law within ten days and TAR publishes it
  then (acts adopted on 2026-12-03 were there by 2026-12-11); the portal's copy lagged TAR by about two days.
