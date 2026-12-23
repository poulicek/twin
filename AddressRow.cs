namespace Twin;

// How much of the place the address bar can show: the whole path, only the folder's own name, or only its icon (a button).
internal enum AddressForm { Full, Name, Icon }

// The row above a list as numbers: Back, Forward, the address bar from X to Right, the view button. PaneView.PlaceAddress places the buttons by it. Tests: tests/AddressRowTests.cs.
// Forward = there is room for the forward button.
internal readonly record struct AddressRow(AddressForm Form, bool Forward, int X, int Right)
{
    public static readonly AddressRow Start = new(AddressForm.Full, true, 0, 0);
    public const int Button = 30, Edge = 8, Gap = 6;
    private const int NameUnder = 180, IconUnder = 90, Margin = 10;      // (what became narrower gets wider again only this much later: no flicker while the splitter is dragged)

    // px: 96-dpi pixels to real ones. forward / view = the button is wanted (decides), forwardIn / viewIn = how far it has slid in (0..1, places).
    // The forward button goes before the name does.
    public static AddressRow Place(int width, Func<int, int> px, bool forward, double forwardIn, bool view, double viewIn, AddressRow before)
    {
        int button = px(Button), x = px(Edge) + button + px(2) + px(Gap), end = width - px(Edge);
        int room = end - x - (view ? button + px(Gap) : 0);
        int Least(int limit, bool wasNarrower) => px(limit + (wasNarrower ? Margin : 0));
        bool fits = room - button >= Least(IconUnder, !before.Forward);
        if (forward && fits) room -= button;
        var form = room < Least(IconUnder, before.Form == AddressForm.Icon) ? AddressForm.Icon
            : room < Least(NameUnder, before.Form != AddressForm.Full) ? AddressForm.Name : AddressForm.Full;
        if (fits) x += (int)Math.Round(button * forwardIn);
        int right = form == AddressForm.Icon ? x + button : Math.Max(x + button, end - (int)Math.Round((button + px(Gap)) * viewIn));
        return new(form, fits, x, right);
    }
}
