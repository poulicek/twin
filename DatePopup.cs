using System.Globalization;
using System.Runtime.InteropServices;

namespace Twin;

// A month to pick a day from, drawn as Twin's other popups are, in a popup: a click on a day or Enter picks it, the arrows walk the days, PageUp /
// PageDown and the wheel the months, Esc or a click elsewhere closes it. Names and the first day of the week are those of the region.
internal static class DatePopup
{
    public static void Show(Control keys, Point screen, DateTime day, Action<DateTime> pick)
    {
        var calendar = new Days(keys.DeviceDpi);
        calendar.SetDate(day);
        var drop = new ToolStripDropDown { Padding = Padding.Empty, AutoSize = false, BackColor = Theme.P.Dialog, DropShadowEnabled = true };
        var host = new ToolStripControlHost(calendar) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false };
        drop.Items.Add(host);
        calendar.Picked += picked => { drop.Close(); pick(picked); };
        calendar.Cancelled += () => { drop.Close(); keys.Focus(); };
        drop.Closed += (_, _) => { if (!keys.IsDisposed) keys.BeginInvoke(drop.Dispose); };
        host.Size = drop.Size = calendar.Size;
        int round = 2;
        DwmSetWindowAttribute(drop.Handle, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref round, 4);      // rounded corners (Windows 11)
        drop.Show(screen);
        calendar.Focus();
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

    internal sealed class Days : Control
    {
        public event Action<DateTime>? Picked;
        public event Action? Cancelled;

        private readonly float _scale;
        private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
        private readonly Font _font, _bold, _small, _icons;
        private DateTime _day = DateTime.Today, _month = DateTime.Today;      // the day marked; the month shown
        private int _hover = Nothing;      // a cell, Back or On
        private const int Nothing = -1, Back = -2, On = -3;

        public Days(int dpi = 96)
        {
            _scale = dpi / 96f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            _font = Ui.Font(13f * _scale); _bold = Ui.Font(13f * _scale, FontStyle.Bold); _small = Ui.Font(11f * _scale);
            _icons = Ui.IconFont(11f * _scale);
            Size = new Size(2 * Edge + 7 * Cell, Edge + Head + Names + 6 * Cell + Edge);
        }

        private int Px(float v) => (int)Math.Round(v * _scale);
        private int Edge => Px(10);
        private int Cell => Px(34);
        private int Head => Px(34);
        private int Names => Px(24);
        private DayOfWeek FirstDay => _culture.DateTimeFormat.FirstDayOfWeek;

        public DateTime Day => _day;
        public void SetDate(DateTime day) { _day = _month = day.Date; Invalidate(); }

        private Rectangle CellAt(int i) => new(Edge + i % 7 * Cell, Edge + Head + Names + i / 7 * Cell, Cell, Cell);
        private Rectangle BackAt => new(Width - Edge - 2 * Px(30), Edge, Px(30), Px(28));
        private Rectangle OnAt => new(Width - Edge - Px(30), Edge, Px(30), Px(28));

        private int HitAt(Point p)
        {
            if (BackAt.Contains(p)) return Back;
            if (OnAt.Contains(p)) return On;
            for (int i = 0; i < MonthGrid.Cells; i++) if (CellAt(i).Contains(p)) return i;
            return Nothing;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var p = Theme.P;
            g.Clear(p.Dialog);
            const TextFormatFlags Middle = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

            var title = _month.ToString("Y", _culture);
            title = char.ToUpper(title[0], _culture) + title[1..];
            TextRenderer.DrawText(g, title, _bold, new Rectangle(Edge + Px(8), Edge, Width - 2 * Edge - Px(68), Px(28)), p.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            foreach (var (at, sign, hit) in new[] { (BackAt, "\uE70E", Back), (OnAt, "\uE70D", On) })      // chevrons up, down
            {
                if (_hover == hit) Gfx.FillRound(g, p.Hover, at, Px(4));
                TextRenderer.DrawText(g, sign, _icons, at, p.Text, Middle);
            }

            var start = MonthGrid.Start(_month, FirstDay);
            for (int c = 0; c < 7; c++)
                TextRenderer.DrawText(g, _culture.DateTimeFormat.ShortestDayNames[((int)FirstDay + c) % 7], _small, new Rectangle(Edge + c * Cell, Edge + Head, Cell, Names), p.Dim, Middle);
            for (int i = 0; i < MonthGrid.Cells; i++)
            {
                var day = start.AddDays(i);
                var round = Rectangle.Inflate(CellAt(i), -Px(2), -Px(2));
                bool picked = day == _day, today = day == DateTime.Today;
                if (picked) Gfx.FillRound(g, p.Accent, round, round.Width / 2);
                else if (_hover == i) Gfx.FillRound(g, p.Hover, round, round.Width / 2);
                if (today && !picked) Gfx.StrokeRound(g, p.Accent, round, round.Width / 2, Math.Max(1f, 1.5f * _scale));
                var ink = picked ? Color.White : day.Month == _month.Month ? p.Text : p.Dim;
                TextRenderer.DrawText(g, day.Day.ToString(_culture), today ? _bold : _font, CellAt(i), ink, Middle);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int hit = HitAt(e.Location);
            Cursor = hit == Nothing ? Cursors.Default : Cursors.Hand;
            if (hit != _hover) { _hover = hit; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { _hover = Nothing; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) Click(e.Location);
        }

        internal void Click(Point p)
        {
            int hit = HitAt(p);
            if (hit is Back or On) Turn(hit == Back ? -1 : 1);
            else if (hit >= 0) Picked?.Invoke(MonthGrid.Start(_month, FirstDay).AddDays(hit));
        }

        // Where a day of the month shown stands (for tests).
        internal Point PlaceOf(DateTime day) { var at = CellAt((day - MonthGrid.Start(_month, FirstDay)).Days); return new(at.X + at.Width / 2, at.Y + at.Height / 2); }

        private void Turn(int months) { _month = MonthGrid.Months(_month, months); Invalidate(); }

        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if (e.Delta != 0) Turn(e.Delta > 0 ? -1 : 1); }

        protected override bool IsInputKey(Keys keyData) => true;      // (the popup would take the arrows)

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => Key(keyData) || base.ProcessCmdKey(ref msg, keyData);

        internal bool Key(Keys key)
        {
            if (key == Keys.Enter) { Picked?.Invoke(_day); return true; }
            if (key == Keys.Escape) { Cancelled?.Invoke(); return true; }
            if (MonthGrid.Move(_day, key, FirstDay) is not { } to) return false;
            SetDate(to);
            return true;
        }

        protected override void Dispose(bool disposing) { if (disposing) { _font.Dispose(); _bold.Dispose(); _small.Dispose(); _icons.Dispose(); } base.Dispose(disposing); }
    }
}
