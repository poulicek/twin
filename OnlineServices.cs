namespace Twin;

// One account of one online service, as a value: which service (its path scheme) and which account (null = the first one).
// Two paths are on the same account exactly when their keys are equal; this is what decides copy or move, and what the menus match against.
internal readonly record struct OnlineAccountKey(string Scheme, string? Who)
{
    public bool Google => Scheme == OnlinePath.GoogleScheme;
    public string Root => Google ? OnlinePath.GoogleAccountRoot(Who) : OnlinePath.AccountRoot(Who);

    public bool Equals(OnlineAccountKey other) => Scheme == other.Scheme && string.Equals(Who, other.Who, StringComparison.OrdinalIgnoreCase);
    public override int GetHashCode() => HashCode.Combine(Scheme, Who?.ToLowerInvariant());
}

// Which online service and which account a path belongs to: the one place that asks.
internal static class OnlineServices
{
    // null = not an online path
    public static OnlineService? For(string path) => !OnlinePath.Is(path) ? null : OnlineService.All[OnlinePath.IsGoogle(path) ? 1 : 0];

    // The account whose sign-in opens this path (a folder from a OneDrive sharing link: the account it was opened with); null = not an online path.
    public static OnlineAccountKey? AccountOf(string path) =>
        !OnlinePath.Is(path) ? null
        : OnlinePath.IsGoogle(path) ? new(OnlinePath.GoogleScheme, OnlinePath.AccountName(OnlinePath.Split(path).Mount))
        : new(OnlinePath.Scheme, OnlineDrive.AccountOf(path));
}
