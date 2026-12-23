namespace Twin;

// The row above a list as numbers: Back, Forward, the address bar from X to Right, the view button. PaneView.PlaceAddress places the buttons by it. Tests: tests/AddressRowTests.cs.
// Narrow = the path does not fit: the bar shows only the folder's own name and is one button (the places menu). Forward = there is room for the forward button.
internal readonly record struct AddressRow(bool Narrow, bool Forward, int X, int Right)
{
    public static readonly AddressRow Start = new(false, true, 0, 0);
    public const int Button = 30, Edge = 8, Gap = 6;
    private const int NarrowUnder = 180, ForwardUnder = 90, Margin = 10;      // (what became narrower gets wider again only this much later: no flicker while the splitter is dragged)

    // px: 96-dpi pixels to real ones. forward / view = the button is wanted (decides), forwardIn / viewIn = how far it has slid in (0..1, places).
    // The forward button goes when it would leave the bar less than ForwardUnder.
    public static AddressRow Place(int width, Func<int, int> px, bool forward, double forwardIn, bool view, double viewIn, AddressRow before)
    {
        int button = px(Button), x = px(Edge) + button + px(2) + px(Gap), end = width - px(Edge);
        int room = end - x - (view ? button + px(Gap) : 0);
        int Least(int limit, bool wasNarrower) => px(limit + (wasNarrower ? Margin : 0));
        bool fits = room - button >= Least(ForwardUnder, !before.Forward);
        if (forward && fits) room -= button;
        if (fits) x += (int)Math.Round(button * forwardIn);
        return new(room < Least(NarrowUnder, before.Narrow), fits, x, Math.Max(x + button, end - (int)Math.Round((button + px(Gap)) * viewIn)));
    }
}
