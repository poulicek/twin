namespace Twin;

// What text typed in the address / search box (or the address of an archive) means: text that looks like a path is an address, anything else
// is a name to search. The one rule for the folder box (PaneSearch), the archive's address (EditSession) and what is remembered as a search.
internal static class AddressText
{
    // A pasted path, a drive or service ("C:", "onedrive:"), ~ and ~\..., %ENV%, "." and "..", a sharing link. A leading dot alone is a search (".pdf"),
    // and so is "~x" or a lone "%" (names can have them). So is a regular expression with a \ in it ("img_\d+").
    public static bool IsPath(string q) =>
        !SearchPattern.IsRegexNotPath(q) && !Duplicates.Is(q) && IsAddress(q);

    private static bool IsAddress(string q) =>
        OnlinePath.IsLink(q) || q.IndexOfAny(Separators) >= 0 || q == "~" || q.StartsWith("~\\") || q.StartsWith("~/")
        || q.StartsWith('%') && q.IndexOf('%', 1) > 0 || q == ".." || q == ".";

    private static readonly char[] Separators = { '\\', '/', ':' };
}
