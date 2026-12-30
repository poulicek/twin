namespace Twin;

// The row above a list as numbers: Back, Forward, the address bar from X to Right, the view button. PaneView.PlaceAddress places the buttons by it. Tests: tests/AddressRowTests.cs.
// Narrow = the panel is too narrow for the sorting of the tiles (the caller knows: PaneView.TooNarrow): the bar shows only the folder's own name and is one button (the places menu), from the left edge on: there is no Back button (the keys and the mouse's button go back). Forward = there is room for the forward button.
internal readonly record struct AddressRow(bool Narrow, bool Forward, int X, int Right)
{
    // Can a path be typed? Not in a narrow bar, which is a button only; a search already open keeps its box.
    public bool Opens(bool searching) => !Narrow || searching;

    // How a new search starts. A narrow bar has no room for its options: it finds files by name and by contents, in all subfolders too.
    public SearchQuery NewSearch(string root) => new(root, "", Content: Narrow, Names: Narrow);

    public static readonly AddressRow Start = new(false, true, 0, 0);
    public const int Button = 30, Edge = 8, Gap = 6;
    private const int ForwardUnder = 90, Margin = 10;      // (it comes back only this much later: no flicker while the splitter is dragged)

    // px: 96-dpi pixels to real ones. forward / view = the button is wanted (decides), forwardIn / viewIn = how far it has slid in (0..1, places).
    // The forward button goes when it would leave the bar less than ForwardUnder.
    public static AddressRow Place(int width, Func<int, int> px, bool narrow, bool forward, double forwardIn, bool view, double viewIn, AddressRow before)
    {
        int button = px(Button), x = px(Edge) + (narrow ? 0 : button + px(2) + px(Gap)), slot = narrow ? button + px(Gap) : button, end = width - px(Edge);
        int room = end - x - (view ? button + px(Gap) : 0);
        bool fits = room - slot >= px(ForwardUnder + (before.Forward ? 0 : Margin));
        if (fits) x += (int)Math.Round(slot * forwardIn);
        return new(narrow, fits, x, Math.Max(x + button, end - (int)Math.Round((button + px(Gap)) * viewIn)));
    }
}
