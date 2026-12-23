using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Twin;

// Pictures of emoji in full colour, drawn by Windows (Direct2D / DirectWrite with Segoe UI Emoji): GDI, and so the rich edit box, knows only their outlines.
// Remembered by text and size; null when Windows cannot draw one. Which text is an emoji: EmojiText. UI thread only.
internal static unsafe class ColorEmoji
{
    internal sealed record Glyph(Bitmap Picture, int Baseline);      // Baseline: from the picture's top

    private const int Side = 2;      // room at both sides, for what reaches out of its width
    private static readonly Dictionary<(string, int, int), Glyph?> Known = new();
    private static readonly Dictionary<string, float> Widths = new();      // of a size of 100
    private static void* _write, _target;
    private static bool _tried;

    // As wide as `width` pixels, but no larger than a font of `most` pixels.
    public static Glyph? Get(string text, int width, int most, Color ink)
    {
        if (width <= 0 || most <= 0 || !Ready()) return null;
        if (Known.Count > 1000 || Widths.Count > 5000) Clear();
        if (!Widths.TryGetValue(text, out var wide)) Widths[text] = wide = Measure(text);
        if (wide <= 0) return null;
        int size = (int)Math.Min(most * 10, width * 1000 / wide);      // (in tenths of a pixel)
        var key = (text, size, ink.ToArgb());
        if (Known.TryGetValue(key, out var known)) return known;
        try { return Known[key] = Draw(text, size / 10f, ink); }
        catch (ExternalException) { return Known[key] = null; }
    }

    private static void Clear()
    {
        foreach (var g in Known.Values) g?.Picture.Dispose();
        Known.Clear(); Widths.Clear();
    }

    private static bool Ready()
    {
        if (_tried) return _target != null;
        _tried = true;
        try
        {
            void* factory, write, target;
            var d2d = new Guid("06152247-6f50-465a-9245-118bfd3b6007"); var dwrite = new Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
            if (D2D1CreateFactory(0, &d2d, null, &factory) < 0) return false;
            // drawn by the processor: small pictures, once each
            var how = new TargetHow { Type = 1, Format = 87 /* BGRA */, Alpha = 1 /* premultiplied */, DpiX = 96, DpiY = 96 };
            int made = ((delegate* unmanaged[Stdcall]<void*, TargetHow*, void**, int>)Slot(factory, 16))(factory, &how, &target);
            Release(factory);
            if (made < 0) return false;
            if (DWriteCreateFactory(0, &dwrite, &write) < 0) { Release(target); return false; }
            _write = write; _target = target;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        return _target != null;
    }

    private static float Measure(string text)
    {
        var layout = Layout(text, 100);
        if (layout == null) return 0;
        TextSize size;
        int hr = ((delegate* unmanaged[Stdcall]<void*, TextSize*, int>)Slot(layout, 60))(layout, &size);
        Release(layout);
        return hr < 0 ? 0 : size.WidthWithSpaces;
    }

    private static Glyph? Draw(string text, float px, Color ink)
    {
        var layout = Layout(text, px);
        if (layout == null) return null;
        void* brush = null;
        try
        {
            TextSize size; LineSize line; uint lines;
            if (((delegate* unmanaged[Stdcall]<void*, TextSize*, int>)Slot(layout, 60))(layout, &size) < 0) return null;
            if (((delegate* unmanaged[Stdcall]<void*, LineSize*, uint, uint*, int>)Slot(layout, 59))(layout, &line, 1, &lines) < 0) return null;
            int w = (int)Math.Ceiling(size.WidthWithSpaces) + 2 * Side, h = (int)Math.Ceiling(size.Height) + 1, baseline = (int)Math.Round(line.Baseline);
            var color = stackalloc float[] { ink.R / 255f, ink.G / 255f, ink.B / 255f, 1 };
            if (((delegate* unmanaged[Stdcall]<void*, float*, void*, void**, int>)Slot(_target, 8))(_target, color, null, &brush) < 0) return null;

            // Direct2D draws into a bitmap of GDI, whose pixels become the picture
            var head = new BitmapInfo { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 };
            void* bits;
            var dc = CreateCompatibleDC(0);
            var bitmap = CreateDIBSection(dc, &head, 0, &bits, 0, 0);
            var before = SelectObject(dc, bitmap);
            try
            {
                var all = stackalloc int[] { 0, 0, w, h };
                if (bitmap == 0 || ((delegate* unmanaged[Stdcall]<void*, nint, int*, int>)Slot(_target, 57))(_target, dc, all) < 0) return null;
                var none = stackalloc float[4];
                ((delegate* unmanaged[Stdcall]<void*, void>)Slot(_target, 48))(_target);
                ((delegate* unmanaged[Stdcall]<void*, float*, void>)Slot(_target, 47))(_target, none);
                ((delegate* unmanaged[Stdcall]<void*, uint, void>)Slot(_target, 34))(_target, 2 /* greys: the picture is laid over any colour */);
                ((delegate* unmanaged[Stdcall]<void*, PointF, void*, void*, uint, void>)Slot(_target, 28))(_target, new PointF(Side, baseline - line.Baseline), layout, brush, 4 /* in colour */);
                if (((delegate* unmanaged[Stdcall]<void*, ulong*, ulong*, int>)Slot(_target, 49))(_target, null, null) < 0) return null;
                GdiFlush();
                using var over = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, (nint)bits);
                var picture = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(picture)) g.DrawImageUnscaled(over, 0, 0);
                return new(picture, baseline);
            }
            finally { SelectObject(dc, before); DeleteObject(bitmap); DeleteDC(dc); }
        }
        finally { Release(brush); Release(layout); }
    }

    private static void* Layout(string text, float px)
    {
        void* format, layout;
        fixed (char* font = "Segoe UI Emoji", locale = "", t = text)
        {
            if (((delegate* unmanaged[Stdcall]<void*, char*, void*, int, int, int, float, char*, void**, int>)Slot(_write, 15))(_write, font, null, 400, 0, 5, px, locale, &format) < 0) return null;
            int hr = ((delegate* unmanaged[Stdcall]<void*, char*, uint, void*, float, float, void**, int>)Slot(_write, 18))(_write, t, (uint)text.Length, format, 10_000, 10_000, &layout);
            Release(format);
            return hr < 0 ? null : layout;
        }
    }

    private static void* Slot(void* o, int method) => (*(void***)o)[method];
    private static void Release(void* o) { if (o != null) ((delegate* unmanaged[Stdcall]<void*, uint>)Slot(o, 2))(o); }

    [StructLayout(LayoutKind.Sequential)] private struct TargetHow { public int Type, Format, Alpha; public float DpiX, DpiY; public int Usage, Level; }
    [StructLayout(LayoutKind.Sequential)] private struct TextSize { public float Left, Top, Width, WidthWithSpaces, Height, LayoutWidth, LayoutHeight; public uint Bidi, Lines; }
    [StructLayout(LayoutKind.Sequential)] private struct LineSize { public uint Length, Spaces, NewLine; public float Height, Baseline; public int Trimmed; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, X, Y, Used, Important; public int Color; }

    [DllImport("d2d1.dll")] private static extern int D2D1CreateFactory(int type, Guid* iid, void* options, void** factory);
    [DllImport("dwrite.dll")] private static extern int DWriteCreateFactory(int type, Guid* iid, void** factory);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, BitmapInfo* info, uint usage, void** bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint o);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
