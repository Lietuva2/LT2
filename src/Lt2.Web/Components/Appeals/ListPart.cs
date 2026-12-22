namespace Lt2.Web.Components.Appeals;

/// <summary>Which part of a list of bills or votes is shown, chosen with <c>ListSwitch</c> (design 8.12.5).</summary>
public enum ListPart
{
    /// <summary>"Aktualūs": on the bills marked "Aktualus daugeliui" (8.13.4).</summary>
    Marked,

    /// <summary>"Mano": on the bills the signed-in member follows.</summary>
    Mine,

    /// <summary>"Visi".</summary>
    All,
}
