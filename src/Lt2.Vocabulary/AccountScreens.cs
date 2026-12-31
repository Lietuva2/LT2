namespace Lt2.Vocabulary;

/// <summary>
/// The account screens (design 8.21; the owner, 2026-11-16: "split into several forms"): pages joined by a row of plain
/// links, and the anchors emails, legal texts and hints link to. Every link to an account screen is built from here.
/// </summary>
public static class AccountScreens
{
    /// <summary>"Profilis": the display name, "Apie mane", "Viešas profilis", party support, the MP part, the invitation code.</summary>
    public const string Profile = "/paskyra";

    /// <summary>"Pranešimai": what the person is told, by email and on a phone, and how often the emails come.</summary>
    public const string Notices = "/paskyra/pranesimai";

    /// <summary>"Organizacijos": the organisations the person represents and registering one.</summary>
    public const string Organisations = "/paskyra/organizacijos";

    /// <summary>"Saugumas ir duomenys": passkeys, a granted staff role's activation, sessions, known browsers, the positions consent, export and deletion.</summary>
    public const string Security = "/paskyra/saugumas";

    /// <summary>
    /// "Mano veikla" (design 8.35): the news of what the person follows. A page of its own in the account item, not one of the screens
    /// (owner, 2026-12-31).
    /// </summary>
    public const string Activity = "/mano-veikla";

    /// <summary>"Veikla" of "Mano veikla": what the person did.</summary>
    public const string OwnActivity = Activity + "/veikla";

    /// <summary>
    /// "Ką seku" of "Mano veikla": what the person follows (design 8.11.2). "Jūsų projektai" and the emails that count new arguments link here.
    /// </summary>
    public const string Follows = Activity + "/sekimas";

    /// <summary>
    /// The followed bills the Seimas has finished, with "Nebesekti visų baigtų" (design 8.11.2): the start page's "Jūsų projektai"
    /// and the emails about a final vote or a closed bill link here.
    /// </summary>
    public const string FinishedFollows = Follows + "#follows-finished";

    /// <summary>
    /// How often the emails come (design 8.24): "Keisti periodiškumą" in the footer of every email of the member's rhythm links
    /// here (design 8.24.1, owner 2026-11-17).
    /// </summary>
    public const string EmailRhythm = Notices + "#email-frequency";

    /// <summary>"Pranešimai telefone": turning phone notifications on and off (design 8.34); the first notification opens it.</summary>
    public const string PhoneNotices = Notices + "#phone-notices";

    /// <summary>The list "Apie ką pranešti" (design 8.34.1); the page of an email's stop link leads here (design 8.24.1).</summary>
    public const string NoticeChoices = Notices + "#follow-notices";

    /// <summary>"El. pašto adresas": the address in use and changing it (design 6.2).</summary>
    public const string Email = Security + "#email-address";

    /// <summary>
    /// The page the old address's link opens to put it back (design 6.2), its one-time code after the <c>#</c>. It needs no session;
    /// it is not one of the screens.
    /// </summary>
    public const string EmailRestore = "/paskyra/el-pastas/grazinti";

    /// <summary>The known browsers (design 8.20.2).</summary>
    public const string KnownBrowsers = Security + "#known-browsers";

    /// <summary>The account's passkeys on "Saugumas ir duomenys" (design 6.2, 8.21).</summary>
    public const string Passkeys = Security + "#passkeys";

    /// <summary>The export and deleting the account (design 6.5); the legal texts link here.</summary>
    public const string MyData = Security + "#my-data";

    /// <summary>The personal invitation code (design 6.2).</summary>
    public const string MyInvitation = Profile + "#my-invitation";

    /// <summary>The offer to take over an MP's profile (design 8.5.1); the notice on every page links here (owner, 2026-11-17).</summary>
    public const string MpOffer = Profile + "#mp-offer";

    /// <summary>The MP part of a linked account (design 8.5.4).</summary>
    public const string MpLink = Profile + "#mp-link";

    /// <summary>
    /// "Profilis" on the visit that follows a registration just completed (design 8.28.5): the mark after <c>#</c> makes the
    /// page say that all of it is optional and offer "Praleisti", and "Išsaugoti" lead on to <see cref="ProfileSavedHome"/>.
    /// Nothing is stored.
    /// </summary>
    public const string AfterRegistration = Profile + "#po-registracijos";

    /// <summary>
    /// The front page after that visit's "Išsaugoti" (design 8.28.5): it shows "Profilis išsaugotas." once and takes the mark out
    /// of the address. Nothing is stored.
    /// </summary>
    public const string ProfileSavedHome = "/#profilis-issaugotas";

    /// <summary>The screens in their order.</summary>
    public static readonly IReadOnlyList<string> All = [Profile, Notices, Organisations, Security];
}
