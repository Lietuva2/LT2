namespace Lt2.Web.Client.Components;

/// <summary>
/// Design 8.21: the items of the menu and the footer, and which menu item a page belongs to. The menu has one level: "Projektai",
/// "Balsavimai", "Seimo nariai", "Suvestinės" and "Statistika" stand in it as links; on a phone the first three stand in the bar at
/// the bottom of the screen and the others under "Daugiau". A signed-in member has "Veikla" before them all, in the menu and in
/// the bar. "Artimiausi", "Svarstomi", "Pasiūlymai" and "Baigti" are views of
/// "Projektai". Paths are site paths with or without the leading <c>/</c>, query and fragment ignored.
/// </summary>
public static class MenuSections
{
    /// <summary>
    /// Design 8.28.2: the one list of every item of the menu and the footer, in the order they are shown: its address, its
    /// resource keys (the name <c>Menu.{Key}</c>, the line that says what the page is <c>Menu.{Key}.Line</c>, both in
    /// <c>UiText</c>), and where it stands. The menu, the phone's bar, the footer and "Kur ką rasti" on <c>/metodika</c> are all
    /// drawn from it; <c>MenuTests</c> fails for an item without a name or a line. Element ids are <c>nav-{Slug}</c> (the menu),
    /// <c>bar-{Slug}</c> (the phone's bar and its "Daugiau"), <c>foot-{Slug}</c> and <c>where-{Slug}</c>.
    /// </summary>
    public static readonly IReadOnlyList<MenuItem> Items =
    [
        new(ActivitySlug, AccountScreens.Activity, "Activity", MenuPlace.Member),
        new(ProjectsSlug, ProjectsHome, "Bills", MenuPlace.Bar),
        new(VotesSlug, VoteHistoryPath, "Votes", MenuPlace.Bar),
        new(MpsSlug, Mps, "Mps", MenuPlace.Bar),
        new(DigestsSlug, "/suvestines", "Digests", MenuPlace.Menu),
        new(StatisticsSlug, Statistics, "Statistics", MenuPlace.Menu),
        new("account", AccountScreens.Profile, "Account", MenuPlace.Account),
        new("methodology", "/metodika", "Methodology", MenuPlace.FooterAbout),
        new("import-log", Parliament.ImportLogRules.Path, "ImportLog", MenuPlace.FooterAbout),
        new("moderation-rules", "/moderavimo-taisykles", "ModerationRules", MenuPlace.FooterAbout),
        new("terms", "/taisykles", "Terms", MenuPlace.FooterAbout),
        new("privacy", "/privatumas", "Privacy", MenuPlace.FooterAbout),
        new("contacts", "/kontaktai", "Contacts", MenuPlace.FooterAbout),
        new("organisations", "/organizacijos", "Organisations", MenuPlace.FooterTakePart),
        new("feedback", "/atsiliepimai", "Feedback", MenuPlace.FooterTakePart),
        new("support", "/parama", "Support", MenuPlace.FooterTakePart),
    ];

    public const string ActivitySlug = "activity";
    public const string ProjectsSlug = "projects";
    public const string VotesSlug = "votes";
    public const string MpsSlug = "mps";
    public const string DigestsSlug = "digests";
    public const string StatisticsSlug = "statistics";

    /// <summary>The items standing in one place, in their order.</summary>
    public static IEnumerable<MenuItem> In(MenuPlace place) => Items.Where(i => i.Place == place);

    /// <summary>The menu's items in their order, what only a member has left out: the menu itself and the footer's group "Naršyti".</summary>
    public static readonly IReadOnlyList<MenuItem> Browse = [.. In(MenuPlace.Bar), .. In(MenuPlace.Menu)];

    /// <summary>Where "Projektai" leads: its first view, "Artimiausi", what is coming (design 8.21).</summary>
    public const string ProjectsHome = "/darbotvarke";

    /// <summary>The active bills' list, the view "Svarstomi" of "Projektai" (design 8.12.5, 8.21).</summary>
    public const string ProjectsPath = "/projektai";

    /// <summary>The closed records' list, the view "Baigti" of "Projektai": its own address, same page as <see cref="ProjectsPath"/>.</summary>
    public const string ClosedProjectsPath = "/projektai/uzdaryti";

    /// <summary>The proposals to active bills, the view "Pasiūlymai" of "Projektai" (design 8.33.4).</summary>
    public const string ProposalsPath = "/projektai/pasiulymai";

    /// <summary>The vote history, "Balsavimai" (the page of one vote, <c>/seimas/balsavimai/{id}</c>, is under it).</summary>
    public const string VoteHistoryPath = "/seimas/balsavimai";

    /// <summary>The list of MPs, "Seimo nariai".</summary>
    public const string Mps = "/seimo-nariai";

    /// <summary>The statistics page, "Statistika" in the main menu (design 8.26).</summary>
    public const string Statistics = "/statistika";

    /// <summary>
    /// The menu item a page belongs to, by its slug, or null: the item's own pages and everything under them (a bill and its
    /// history under "Projektai", a vote under "Balsavimai", a profile, a faction and a committee under "Seimo nariai", a summary's
    /// date page and the introduction letter's public page under "Suvestinės"). The MP mail pages opened from emails belong to none.
    /// </summary>
    public static string? SectionOf(string? path)
    {
        var p = Normalise(path);
        return p == "darbotvarke" || Under(p, "projektai") ? ProjectsSlug
            : Under(p, "seimas/balsavimai") ? VotesSlug
            : Under(p, "seimas") ? ProjectsSlug
            : Under(p, "seimo-nariai") || Under(p, "p") || Under(p, "frakcijos") || Under(p, "komitetai") ? MpsSlug
            : Under(p, "suvestines") && !Under(p, "suvestines/nustatymai") && !Under(p, "suvestines/kopijos") ? DigestsSlug
            : Under(p, AccountScreens.Activity.TrimStart('/')) ? ActivitySlug
            : p == Statistics.TrimStart('/') ? StatisticsSlug
            : null;
    }

    /// <summary>How a menu item is marked on a page: <c>page</c> on its own page, <c>true</c> on the pages under it, else nothing.</summary>
    public static string? CurrentMark(MenuItem item, string? path) =>
        SectionOf(path) != item.Slug ? null : string.Equals("/" + Normalise(path), item.Path, StringComparison.Ordinal) ? "page" : "true";

    private static bool Under(string path, string section) =>
        path == section || path.StartsWith(section + "/", StringComparison.Ordinal);

    private static string Normalise(string? path)
    {
        var p = (path ?? "").Split('?', '#')[0].Trim('/');
        return p.ToLowerInvariant();
    }
}

/// <summary>One item of the menu or the footer (design 8.28.2).</summary>
/// <param name="Slug">The part of its element ids after <c>nav-</c>, <c>bar-</c>, <c>foot-</c> or <c>where-</c>.</param>
/// <param name="Path">Its address.</param>
/// <param name="Key">Its resource keys: <c>Menu.{Key}</c> the name, <c>Menu.{Key}.Line</c> what the page is.</param>
/// <param name="Place">Where it stands.</param>
public sealed record MenuItem(string Slug, string Path, string Key, MenuPlace Place)
{
    /// <summary>The resource key of its name.</summary>
    public string NameKey => "Menu." + Key;

    /// <summary>The resource key of the one line that says what the page is.</summary>
    public string LineKey => "Menu." + Key + ".Line";
}

/// <summary>Where an item of the menu or the footer stands (design 8.21, 8.28.2).</summary>
public enum MenuPlace
{
    /// <summary>First in the menu and in the phone's bar, for a signed-in member only.</summary>
    Member,

    /// <summary>The menu and, on a phone, the bar at the bottom of the screen.</summary>
    Bar,

    /// <summary>The menu and, on a phone, "Daugiau".</summary>
    Menu,

    /// <summary>The account item itself (a member's; a visitor has "Prisijungti" there).</summary>
    Account,

    /// <summary>The footer's group "Apie".</summary>
    FooterAbout,

    /// <summary>The footer's group "Dalyvauti".</summary>
    FooterTakePart,
}
