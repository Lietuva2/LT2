namespace Lt2.Web.Components;

/// <summary>
/// The organisation that runs the site, VšĮ LT2.0: its public details, shown on <c>/kontaktai</c> (design 8.37) and, the
/// account, on <c>/parama</c> (8.30.3). The terms and the privacy notice name the same in their own text
/// (<c>Pages/LegalText.resx</c>), with the registered address, which the contacts page leaves out (owner, 2027-01-01); <c>NavigationTests</c> fails when they differ.
/// </summary>
public static class OperatorDetails
{
    public const string Name = "VšĮ LT2.0";
    public const string LegalCode = "302692874";
    public const string Director = "Donatas Šimelis";
    public const string Email = "info@lietuva2.lt";

    /// <summary>The account (IBAN) in groups of four, as it is read; banks accept it with the spaces.</summary>
    public const string Account = "LT71 3500 0100 0101 3860";
}
