namespace Lt2.Parliament.Domain;

/// <summary>
/// The order of a body's members by their role (owner, 2026-12-04): the head first ("Komiteto pirmininkas",
/// "Frakcijos seniūnė"), then the deputies ("Komiteto pirmininko pavaduotojas"), then the rest; the open data's roles as
/// supplied, in Lithuanian.
/// </summary>
internal static class BodyRoleRules
{
    /// <summary>0 for the head, 1 for a deputy, 2 for any other role.</summary>
    public static int Rank(string role)
    {
        if (role.Contains("pavaduotoj", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return role.Contains("pirminink", StringComparison.OrdinalIgnoreCase) || role.Contains("seniūn", StringComparison.OrdinalIgnoreCase)
            ? 0
            : 2;
    }
}
