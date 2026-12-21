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
| `stenogram-source.txt`, `stenogram-text.html.gz` | the last sitting's `stenogramos_nuoroda` from `p2b.ad_seimo_posedziai` and its text |
| `tais-docs-conclusions.xml.gz` | `apps.lrs.lt/sip/p2b.tais_docs` of 2026-12-21 (fetched from a cloud container), trimmed to two bills (XVP-1810, XVP-1812) with their main committees' conclusions linked |
| `exchange-log.json` | every request in order with status and response headers |
