# e-seimas samples (recorded 2026-12-21)

Real public Seimas pages, fetched with plain HTTP from the trial server (test.lietuva2.lt, IPv4) at about one request a
second. No Cloudflare challenge was met. They are kept by hand as reference for the server-side e-seimas readers, and `ESeimas/RecordedAgendaTests`, `RecordedSearchTests`, `RecordedConclusionTests`, `RecordedBillTextTests` and `RecordedStenogramTests` read them; unlike
`Seimas/Recorded`, the live contract suite does not fill this folder. The request files keep only the cookie names, not
their values, and only the ViewState's length; `exchange-log.json` leaves out Set-Cookie. `how-it-works.txt` explains
each exchange.

| File | What it is |
|---|---|
| `agenda-search-1-page.html.gz` | GET `portal/documentSearch/lt`: the JSF search form (sets the session cookies) |
| `agenda-search-2-request.json` | the partial-ajax POST that finds "posėdžių darbotvarkė" documents: URL, headers, every form field |
| `agenda-search-2-response.xml.gz` | its answer: `<partial-response>` with the results table |
| `agenda-search-hits.txt` | the results parsed: id, category, title, number, date |
| `agenda-text-2026-12-22.html.gz` | `rs/legalact/TAK/89bd6dc1f95711f1960acd8e813c4eb1/`, the 2026-12-22 draft agenda (SPDD-218) |
| `agenda-text-2026-12-17.html.gz` | `rs/legalact/TAK/856847aff47911f19c7ded9c3cba75ff/`, the 2026-12-17 agenda (SPDD-216; no other upcoming day existed) |
| `conclusion-source.json` | the `p2b.tais_docs` entry of a main committee's conclusion (XVP-1810(2)) |
| `conclusion-text.html.gz`, `conclusion-portal.html.gz` | that conclusion's `rs/legalact` text and its portal page |
| `related-docs-1-portal.html.gz` | a bill's portal page (TAP/105522302f2b11f1aa25f92450b16e7d, XVP-1375) |
| `related-docs-2-request.json`, `related-docs-2-response.xml.gz` | the AJAX request that loads its related-documents tab, and the answer |
| `comparison-XVP-2204.html.gz`, `comparison-XVP-1412.html.gz`, `comparison-XVP-641.html.gz` | `rs/legalact/TAK/{id}/` of three bills' comparison versions ("Lyginamasis variantas", 0e579ff0f4a911f19c7ded9c3cba75ff, 33384e20f9de11f1b916fcb32af1834f, 3ee5b820534011f0a19dcea0bcc863ad; 2026-12-30, from the trial server), the page's session value `_csrf_` emptied |
| `stenogram-source.txt`, `stenogram-text.html.gz` | the last sitting's `stenogramos_nuoroda` from `p2b.ad_seimo_posedziai` and its text |
| `tais-docs-conclusions.xml.gz` | `apps.lrs.lt/sip/p2b.tais_docs` of 2026-12-21 (fetched from a cloud container), trimmed to two bills (XVP-1810, XVP-1812) with their main committees' conclusions linked |
| `bill-search-XVP-2200.html.gz`, `bill-search-XVP-1810.html.gz`, `bill-search-none.html.gz` | the same search by "Registracijos Nr." (2026-12-23, from the trial server): the answer's results table for XVP-2200; for XVP-1810, which has a second revision, its start and first 4 of 11 rows; and for a number no document has |
| `exchange-log.json` | every request in order with status and response headers |
