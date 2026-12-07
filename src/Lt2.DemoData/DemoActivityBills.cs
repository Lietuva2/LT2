using Lt2.SharedKernel;

namespace Lt2.DemoData;

/// <summary>
/// What <c>--demo-activity</c> writes on the trial's real Seimas bills (design 8.26.5): invented members' sides, arguments
/// and comments, and invented organisations' statements. The bills are real (chosen from the trial's agenda of 2026-12-01
/// and 2026-12-03, and the rest from those of 2026-12-08 and 2026-12-10); everything said about them here is invented and is not anyone's opinion. A bill that is not in the data
/// or is already finished is skipped, so the list may outlive the bills.
/// </summary>
public static class DemoActivityBills
{
    /// <summary>
    /// Bills never touched: XVP-1322 (another piece of work is describing it, owner 2026-11-26), and decisions about named
    /// people (a judge's dismissal, an appointment), where invented members' sides would read as opinions about a person.
    /// </summary>
    public static readonly IReadOnlySet<string> Excluded = new HashSet<string>(StringComparer.Ordinal) { "XVP-1322", "XVP-2023", "XVP-2052" };

    /// <summary>An invented argument: its side, text, the share of its side who mark it "Man svarbu", and its author's display name.</summary>
    public sealed record Argument(string Side, string Text, double Marks, string Author);

    /// <summary>An invented comment under the bill's argument at <paramref name="Under"/>, by a named invented member.</summary>
    public sealed record Comment(int Under, string Author, string Text, int Agreements);

    /// <summary>One real bill: how many invented members take a side, the share asking to vote for, and the arguments and comments.</summary>
    public sealed record Bill(string Number, int Positions, double ForShare, IReadOnlyList<Argument> Arguments, IReadOnlyList<Comment>? Comments = null);

    private static Argument For(string text, double marks, string author) => new(Sides.For, text, marks, author);

    private static Argument Against(string text, double marks, string author) => new(Sides.Against, text, marks, author);

    /// <summary>
    /// The open bills. A new bill goes at the end and names only authors already named above: the invented members' display
    /// names are given in the order names first appear here, once, so a name that moves would give its text to another
    /// account and the next run would fail on that account's existing sides.
    /// </summary>
    public static readonly IReadOnlyList<Bill> Open =
    [
        new("XVP-1980", 2480, 0.46,
        [
            For("Trejų metų biudžetas leidžia iš anksto planuoti gynybos ir sveikatos apsaugos išlaidas, o ne kasmet pradėti iš naujo.", 0.34, "Giedrė L."),
            For("Didesnės išlaidos gynybai šiuo metu būtinos, net jei dėl to teks skolintis.", 0.22, "Mindaugas R."),
            Against("Asignavimai pajamas viršija beveik 6 mlrd. eurų. Tokį deficitą teks dengti skola, kurią grąžins kitos kartos.", 0.41, "Aistė Kazlaitė"),
            Against("Prieš didinant išlaidas reikėtų peržiūrėti, kurios programos nepasiekia savo tikslų.", 0.18, "Paulius D."),
        ],
        [
            new(2, "Laura P.", "Ar yra skaičiavimas, kiek kainuotų skolos palūkanos 2029 metais? Būtų lengviau vertinti.", 41),
            new(2, "Tomas V.", "Aiškinamajame rašte yra lentelė apie valdžios sektoriaus skolą, verta pažiūrėti prieš balsuojant.", 18),
        ]),
        new("XVP-1450", 1640, 0.78,
        [
            For("Kai kainos paskelbiamos iš karto, vairuotojai gali palyginti degalines ir rinktis pigesnę.", 0.44, "Andrius K."),
            For("Agentūra matytų, ar kainos keičiamos vienu metu visose degalinėse.", 0.19, "Jurgita M."),
            Against("Pranešti per 10 minučių po kiekvieno kainos pakeitimo – nemaža našta mažai degalinei kaimo vietovėje.", 0.37, "Vytautas S."),
        ]),
        new("XVP-1445", 1920, 0.84,
        [
            For("Kilpos ir galūnes suspaudžiantys spąstai kankina gyvūnus ir dažnai sugauna ne tuos, kuriems buvo skirti, net šunis ir kates.", 0.52, "Eglė S."),
            For("Medžiotojui pakaktų elektroninio bilieto – mažiau popierių, tas pats patikrinimas.", 0.12, "Darius B."),
            Against("Draudimas laikyti spąstus paliestų ir tuos, kurie jais gaudo kenkėjus savo sodyboje.", 0.29, "Kęstutis J."),
        ],
        [
            new(2, "Rasa G.", "Pelėms ir žiurkėms skirtiems spąstams draudimas, regis, netaikomas: projektas kalba apie medžiojamuosius gyvūnus.", 27),
        ]),
        new("XVP-1446", 610, 0.79,
        [
            For("Be baudos draudimas laikyti kilpas liktų tik popieriuje.", 0.4, "Eglė S."),
        ]),
        new("XVP-1521", 1350, 0.71,
        [
            For("Nedidelis sodo namas nėra daugiabutis; leidimo procedūra užtrunka mėnesius ir kainuoja brangiai.", 0.46, "Rimas T."),
            Against("Be leidimo sodų bendrijose gali atsirasti namų, kurie užstos kaimynams saulę ir nesilaikys atstumų nuo sklypo ribos.", 0.33, "Inga V."),
        ],
        [
            new(1, "Rimas T.", "Atstumų nuo sklypo ribos reikalavimai lieka galioti ir be leidimo – keičiasi tik dokumentų tvarka.", 22),
        ]),
        new("XVP-2111", 1740, 0.71,
        [
            For("Kai išmoka skaičiuojama dienomis, o ne iki tam tikro vaiko amžiaus, šeima pati susiplanuoja, kada kuris iš tėvų lieka namie, pavyzdžiui, dalį dienų pasilieka vaiko pirmiesiems mėnesiams darželyje.", 0.38, "Giedrė L."),
            For("Pasirinkus 495 dienas visą laiką mokami 78 proc., o ne 60 proc. – šeimai, kurioje vienas iš tėvų pusantrų metų nedirba, tai juntamas skirtumas.", 0.31, "Laura P."),
            For("Neperleidžiamos 62 dienos paskatintų tėčius pabūti su vaiku, o mamoms būtų lengviau grįžti į darbą.", 0.22, "Tomas V."),
            Against("Papildomai reikėtų apie 135 mln. eurų per metus „Sodros“ lėšų, o aiškinamajame rašte nėra skaičiavimo, kiek tai iš tikrųjų padidintų gimstamumą.", 0.36, "Paulius D."),
            Against("Didžiausios ribos pakėlimas iki 4 vidutinių darbo užmokesčių labiausiai naudingas daugiausia uždirbantiems; tuos pinigus būtų galima skirti mažesnes pajamas gaunančioms šeimoms.", 0.34, "Aistė Kazlaitė"),
            Against("Projektas svarstomas skubos tvarka, todėl darbdaviai ir tėvai nespės gerai susipažinti su nauja tvarka, o „Sodrai“ reikės skubiai keisti sistemas.", 0.14, "Vytautas S."),
        ],
        [
            new(0, "Jurgita M.", "Ar dienas bus galima naudoti su pertraukomis – kelis mėnesius dirbti ir vėl grįžti? Projekte rašoma, kad kiekviena išmokos dalis turi būti ne trumpesnė kaip 7 dienos.", 34),
            new(0, "Giedrė L.", "Taip, bent jau taip suprantu: dienas galima išnaudoti dalimis, kol vaikui sukaks 3 metai.", 19),
            new(3, "Inga V.", "Aiškinamajame rašte tikslas įvardytas kaip šeimų finansinis saugumas, ne vien gimstamumas, tad gal vertinti reikėtų ir pagal tai.", 21),
        ]),
        new("XVP-1866", 540, 0.66, []),
        new("XVP-1447", 870, 0.41,
        [
            For("Šauliai ir kariai savanoriai neturėtų mokėti už ginkluotos apsaugos sutartį vien tam, kad galėtų laikyti tarnybai reikalingą ginklą namuose.", 0.38, "Marius Ž."),
            Against("Ginklai su didelės talpos dėtuvėmis be signalizacijos ir apsaugos – didesnė rizika, kad jie bus pavogti.", 0.43, "Lina A."),
        ]),
        new("XVP-177", 2210, 0.52,
        [
            For("Gydymas ir kursai padeda labiau nei teistumas, kuris jaunam žmogui ilgam uždaro kelią į darbą.", 0.39, "Simona R."),
            For("Policija ir teismai galėtų daugiau laiko skirti prekeiviams, o ne vartotojams.", 0.24, "Justas N."),
            Against("Tokia išimtis gali būti suprasta kaip ženklas, kad nedidelis narkotikų kiekis nėra pavojingas.", 0.42, "Ona K."),
            Against("Neaišku, kaip bus tikrinama, ar žmogus iš tikrųjų lanko kursus ar gydosi.", 0.21, "Arūnas P."),
        ],
        [
            new(3, "Simona R.", "Pagal projektą asmuo turėtų pats kreiptis į sveikatos priežiūros įstaigą – tai būtų matyti iš jos dokumentų.", 15),
        ]),
        new("XVP-1673", 760, 0.69,
        [
            For("Galimybė atsinešti savo indelį kavai ar maistui išsinešti sumažintų vienkartinių pakuočių.", 0.45, "Gabija M."),
            Against("Mažoms kavinėms teks keisti įrangą ir tvarką, o išlaidos atsidurs kainose.", 0.31, "Edvinas L."),
        ]),
        new("XVP-1675", 290, 0.62, []),
        new("XVP-1788", 1180, 0.81,
        [
            For("Vietinis maistas mokyklose šviežesnis, o pinigai lieka regiono ūkininkams.", 0.5, "Dalia Š."),
            Against("Savivaldybėms skiriama nauja funkcija, bet neaišku, iš kokių lėšų bus samdomi atsakingi darbuotojai.", 0.35, "Gintaras U."),
        ]),
        new("XVP-1787", 420, 0.76, []),
        new("XVP-1779", 990, 0.88,
        [
            For("Žmonės, išėję į išankstinę pensiją dėl ligos ar darbo netekimo, neturėtų už tai mokėti visą likusį gyvenimą.", 0.55, "Birutė A."),
        ]),
        new("XIVP-2536", 330, 0.57, []),
        new("XVP-1224", 1460, 0.23,
        [
            For("Teisininko pagalba padėtų Seimo nariams rengti tikslesnius įstatymų projektus.", 0.36, "Karolis E."),
            Against("Seimas jau turi Teisės departamentą, kurio išvadas gauna visi Seimo nariai; geriau stiprinti jį.", 0.47, "Neringa F."),
        ]),
        new("XVP-1404", 380, 0.26, []),
        new("XVP-1671", 450, 0.22,
        [
            For("Draudimas tiekti tokias prekes rinkai lieka, todėl Lietuvos vaikai jų parduotuvėse nepamatys.", 0.27, "Tadas O."),
            Against("Saldainiai ir žaislai, primenantys cigaretes, vaikams rūkymą paverčia įprastu dalyku.", 0.51, "Jolanta I."),
        ]),
        new("XVP-1886", 520, 0.74,
        [
            For("Tyrimuose dalyvaujantys žmonės turėtų gauti žalos atlyginimą taip pat greitai kaip pacientai, be ilgų ginčų dėl kaltės.", 0.42, "Milda C."),
        ]),
        new("XVP-1981", 640, 0.59,
        [
            For("Teismo leidimas laikinai apriboti veiklą apsaugo sąžiningus mokesčių mokėtojus nuo nesąžiningos konkurencijos.", 0.33, "Vaidas H."),
            Against("180 dienų veiklos apribojimas gali sužlugdyti įmonę dar prieš įrodant pažeidimą.", 0.38, "Agnė W."),
        ]),
        new("XVP-1253", 710, 0.83,
        [
            For("Saugumo aplinka nuo 2021 m. labai pasikeitė, todėl strategiją būtina atnaujinti.", 0.48, "Mindaugas R."),
        ]),
        new("XVP-1789", 560, 0.76,
        [
            For("Žvalgyba turi turėti aiškų teisinį pagrindą veikti prieš grėsmes, kol jos dar nepasiekė Lietuvos.", 0.41, "Laimonas Z."),
            Against("Tokioms operacijoms reikia aiškios parlamentinės priežiūros; norėtųsi, kad ji būtų įrašyta tame pačiame įstatyme.", 0.37, "Rūta Mockutė"),
        ]),
        new("XVP-781", 230, 0.55,
        [
            For("Automatiškai suformuoti protokolai sutaupytų pareigūnų laiko ir popieriaus.", 0.3, "Žilvinas Y."),
            Against("Jei protokolas suformuojamas automatiškai ir niekieno nepasirašomas, neaišku, kas atsako už klaidą.", 0.4, "Rasa G."),
        ]),
        new("XVP-1569", 310, 0.45, []),
        new("XVP-1611", 430, 0.58, []),
        new("XVP-1563", 180, 0.64, []),
        new("XVP-1950", 260, 0.61, []),
        new("XVP-1666", 210, 0.67, []),
        new("XVP-1605", 120, 0.6, []),
        new("XVP-1865", 140, 0.8, []),
        new("XVP-1108", 95, 0.7, []),
        new("XVP-1891", 85, 0.56, []),
        new("XVP-1908", 70, 0.44, []),
        new("XVP-783", 64, 0.52, []),
        new("XVP-1982", 38, 0.6, []),
        new("XVP-1858", 22, 0.68, []),
        new("XVP-1887", 14, 0.71, []),
        new("XVP-1362", 1380, 0.58,
        [
            For("Vaiko gimimas neturėtų reikšti, kad šeimos pajamos krenta: 100 proc. motinystės ir tėvystės išmokos tą riziką panaikintų.", 0.37, "Marius Ž."),
            For("Lėšos imamos iš „Sodros“ motinystės išmokoms skirto rezervo, todėl nereikia didinti mokesčių.", 0.2, "Lina A."),
            Against("Rezervas skirtas sunkesniems metams; išleidus jį nuolat didesnėms išmokoms, vėliau lėšų gali pritrūkti.", 0.35, "Simona R."),
            Against("Vyriausybės projektas XVP-2111 tą patį klausimą sprendžia lanksčiau; du skirtingi projektai tuo pačiu klausimu tik painioja.", 0.24, "Justas N."),
        ],
        [
            new(2, "Ona K.", "Ar žinoma, kiek dabar yra tame rezerve ir kelerius metus jo užtektų?", 17),
        ]),
        new("XVP-1683", 640, 0.66,
        [
            For("78 proc. visus 18 mėnesių – paprasta ir aišku, nereikia skaičiuoti skirtingų laikotarpių.", 0.34, "Rasa G."),
            For("Didesnė mažiausia išmoka padėtų tėvams, kurių atlyginimai maži.", 0.29, "Arūnas P."),
            Against("Išmoka lieka susieta su vaiko amžiumi, tad tėvai negali dalies laiko pasilikti vėlesniam laikui, kaip siūloma projekte XVP-2111.", 0.38, "Gabija M."),
        ]),
        new("XVP-1684", 720, 0.81,
        [
            For("Neapdraustiems tėvams – studentams, ūkininkams, ilgai nedirbusiems – 6 bazinių socialinių išmokų per mėnesį vaikui auginti neužtenka.", 0.46, "Edvinas L."),
            Against("Didinant išmokas neapdraustiems mažėja skirtumas tarp dirbančių ir nedirbančių, o tai gali mažinti norą įsidarbinti.", 0.31, "Dalia Š."),
        ],
        [
            new(1, "Gintaras U.", "Išmoka mokama tik iki vaikui sukaks 2 metai, tad poveikis darbo paieškai turėtų būti nedidelis.", 11),
        ]),
        new("XVP-2135", 2150, 0.52,
        [
            For("Saldūs gėrimai – vienas didžiausių pridėtinio cukraus šaltinių vaikų mityboje; brangesni gėrimai paskatintų rinktis vandenį.", 0.41, "Milda C."),
            For("Didesnis tarifas gėrimams, kuriuose cukraus daugiau, paskatintų gamintojus jo dėti mažiau.", 0.26, "Tadas O."),
            Against("Akcizas labiausiai paliestų mažesnes pajamas gaunančias šeimas, o 15,7 mln. eurų per metus biudžetui – nedidelė suma.", 0.38, "Edvinas L."),
            Against("Dalis žmonių gėrimus pirks Lenkijoje ar Latvijoje, o nukentės pasienio prekybininkai.", 0.19, "Kęstutis J."),
        ],
        [
            new(2, "Gintaras U.", "Pagal projektą sausiems gėrimų koncentratams akcizas mažinamas, tad brangsta ne viskas.", 9),
        ]),
        new("XVP-2136", 1840, 0.74,
        [
            For("Lošimų bendrovės uždirba ir iš priklausomybės; didesnis mokestis didžiausiems organizatoriams yra teisingas.", 0.44, "Jolanta I."),
            For("Didesnis tarifas taikomas tik metinės bazės daliai virš 3 mln. eurų, tad smulkesni organizatoriai mokėtų kaip iki šiol.", 0.21, "Vaidas H."),
            Against("Didesnis mokestis gali nustumti lošėjus į nelegalias užsienio svetaines, kur nėra nei apsaugos, nei mokesčių.", 0.39, "Agnė W."),
            Against("Padidinus loterijų mokestį, mažiau liktų labdaros loterijoms ir prizams.", 0.15, "Žilvinas Y."),
        ]),
        new("XVP-2110", 1260, 0.86,
        [
            For("Kelerius metus vaikus auginusios mamos gauna mažesnes pensijas; įmokos nuo vidutinio darbo užmokesčio šį skirtumą sumažintų.", 0.49, "Birutė A."),
            For("Slaugantys artimąjį namuose atlieka darbą, už kurį kitaip mokėtų valstybė; jų pensija neturėtų dėl to nukentėti.", 0.33, "Dalia Š."),
            Against("Apie 50 mln. eurų per metus iš valstybės biudžeto – gal tuos pinigus geriau skirti darželiams ir slaugos paslaugoms?", 0.4, "Arūnas P."),
        ]),
        new("XVP-2112", 980, 0.79,
        [
            For("Atostogos dalimis leidžia tėvams derinti darbą ir vaiko priežiūrą, ypač kai vaikas pradeda lankyti darželį.", 0.42, "Gabija M."),
            For("Neperleidžiamos 62 dienos aiškiai parodo, kad atostogos vaikui prižiūrėti skirtos abiem tėvams.", 0.25, "Tomas V."),
            Against("Mažoms įmonėms bus sunku planuoti darbą, kai darbuotojas atostogų dalimis gali išeiti įspėjęs vos prieš 14 dienų.", 0.37, "Vytautas S."),
        ]),
        new("XVP-1986", 410, 0.55,
        [
            For("„Sodros“ pajamos viršytų sąnaudas apie 1,44 mlrd. eurų, todėl būtų kaupiamas rezervas sunkesniems metams.", 0.31, "Mindaugas R."),
            Against("Kai pajamos taip viršija sąnaudas, dalį lėšų būtų galima skirti didesnėms pensijoms jau 2027 metais.", 0.36, "Ona K."),
        ]),
        new("XVP-1901", 1620, 0.72,
        [
            For("Nekilnojamasis turtas šalia karinių teritorijų gali būti panaudotas žvalgybai, todėl toks ribojimas suprantamas.", 0.47, "Laimonas Z."),
            For("Viešoji veikla neturėtų tapti būdu skleisti agresiją palaikančią propagandą.", 0.24, "Mindaugas R."),
            Against("Ribojimas pagal tai, ar žmogus pasirašė deklaraciją, gali paliesti ir tuos, kurie Lietuvoje gyvena seniai ir agresijos nepalaiko.", 0.38, "Neringa F."),
        ],
        [
            new(2, "Karolis E.", "Projekte numatyta, kad kiti galėtų dalyvauti kaip neutralūs dalyviai, tad draudimas taikomas ne visiems.", 14),
        ]),
        new("XVP-1724", 260, 0.81,
        [
            For("Pažymėti, už ką balsuoji, yra įprasta ir aišku – taip balsuojama ir rinkimuose.", 0.38, "Žilvinas Y."),
            Against("Seimo nariai prie esamos tvarkos pripratę; keisti procedūrą be aiškios bėdos nebūtina.", 0.2, "Darius B."),
        ]),
        new("XVP-2125", 1950, 0.24,
        [
            For("Nuo 2023 m. merai renkami tiesiogiai ir atsako už daugiau; atlyginimas turėtų atitikti atsakomybę.", 0.33, "Rimas T."),
            Against("Kol gyventojų atlyginimai savivaldybėse auga lėčiau, merų algų kėlimas neturėtų būti pirmiausia.", 0.45, "Inga V."),
            Against("Mažiausių savivaldybių merų koeficientas augtų nuo 2,8 iki 3,7 – didžiausias šuolis ten, kur gyventojų mažiausiai.", 0.22, "Lina A."),
        ]),
        new("XVP-2117", 720, 0.48,
        [
            For("Valstybės tarnyboje sunku išlaikyti specialistus; didesni koeficientai ir stažo priedas padėtų.", 0.37, "Justas N."),
            Against("Atsisakius centralizuotų konkursų, priėmimas į tarnybą gali tapti mažiau skaidrus.", 0.41, "Karolis E."),
        ]),
        new("XVP-2114", 880, 0.83,
        [
            For("Viešas sąrašas su vardais ir gimimo datomis – patogus šaltinis sukčiams ir priešiškoms tarnyboms.", 0.52, "Jurgita M."),
            Against("Jei asmuo laikomas informuotu vien nuo paskelbimo, kad sąrašas sudarytas, kai kas apie šaukimą gali nesužinoti laiku.", 0.33, "Paulius D."),
        ]),
        new("XVP-2113", 640, 0.89,
        [
            For("Kompensacijos dažnai nepadengia net gydymo išlaidų; didesnės ribos padėtų aukoms atsigauti.", 0.46, "Simona R."),
            Against("Jei fondo lėšos bus naudojamos ir administravimui, pačioms aukoms gali likti mažiau.", 0.3, "Andrius K."),
        ]),
    ];

    /// <summary>
    /// Three invented organisations (design 8.14.14), each with a statement on one of the bills above: names that say they are
    /// examples, websites on the reserved <c>pavyzdys.test</c> domain. One confirmed by its domain, one unconfirmed, one
    /// confirmed by a moderator.
    /// </summary>
    public static IReadOnlyList<InventedOrganisationSpec> Organisations(Func<int, Guid> representative) =>
    [
        new(
            "pavyzdine-gyvunu-globos-draugija",
            "Pavyzdinė gyvūnų globos draugija",
            "Išgalvota organizacija bandomiesiems duomenims: rūpinasi beglobiais ir laukiniais gyvūnais.",
            "https://gyvunai.pavyzdys.test",
            ConfirmationKinds.Domain,
            representative(1),
            new InventedStatement(
                "XVP-1445",
                StatementStances.For,
                "Prašome balsuoti už. Kilpos ir galūnes suspaudžiantys spąstai sužaloja gyvūnus, o į juos patenka ir saugomų rūšių gyvūnai bei augintiniai.\nSiūlome kartu numatyti, kaip bus surenkami jau turimi spąstai.",
                "https://gyvunai.pavyzdys.test/pozicija",
                2500)),
        new(
            "pavyzdinis-sodininku-bendriju-susivienijimas",
            "Pavyzdinis sodininkų bendrijų susivienijimas",
            "Išgalvota organizacija bandomiesiems duomenims: sodininkų bendrijų pirmininkai ir nariai.",
            "https://sodai.pavyzdys.test",
            null,
            representative(2),
            new InventedStatement(
                "XVP-1521",
                StatementStances.For,
                "Prašome balsuoti už. Daugelis sodo namų jau seniai stovi, o leidimų tvarka nedidelėms statyboms per sudėtinga.",
                null,
                null)),
        new(
            "pavyzdine-smulkiojo-verslo-mokesciu-taryba",
            "Pavyzdinė smulkiojo verslo mokesčių taryba",
            "Išgalvota organizacija bandomiesiems duomenims: smulkiųjų įmonių buhalteriai ir savininkai.",
            null,
            ConfirmationKinds.Moderator,
            representative(3),
            new InventedStatement(
                "XVP-1981",
                StatementStances.Remarks,
                "Pastabos: prašome įstatyme aiškiai nurodyti, kokius duomenis mokesčių administratorius turi pateikti teismui, ir numatyti, kaip įmonė gali greitai užginčyti apribojimą.",
                "https://mokesciu-taryba.pavyzdys.test/pastabos",
                null)),
    ];
}
