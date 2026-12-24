namespace Twin;

// Has the row under the address bar (the column titles of a list, the sorting of the tiles) a place in the panel? Without it the rows begin right under the address bar. Tests: tests/ListHeaderTests.cs.
internal static class ListHeader
{
    // nameOnly = the panel has no room for a column beside the name (as for AddressRow.Narrow); sorting = the width the sorting of the tiles needs, with its margins.
    public static bool Shown(bool tiles, bool nameOnly, int width, int sorting) => tiles ? width >= sorting : !nameOnly;
}
