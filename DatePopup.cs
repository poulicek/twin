using System.Runtime.InteropServices;

namespace Twin;

// Windows' month calendar in a popup: a click on a day or Enter picks it, the arrows walk the days, Esc or a click elsewhere closes it.
internal static class DatePopup
{
    public static void Show(Control keys, Point screen, DateTime day, Action<DateTime> pick)
    {
        var calendar = new Days();
        calendar.SetDate(day);
        var drop = new ToolStripDropDown { Padding = Padding.Empty, AutoSize = false, BackColor = Theme.P.Back };
        var host = new ToolStripControlHost(calendar) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false };
        drop.Items.Add(host);
        calendar.Picked += picked => { drop.Close(); pick(picked); };
        calendar.Cancelled += () => { drop.Close(); keys.Focus(); };
        drop.Closed += (_, _) => { if (!keys.IsDisposed) keys.BeginInvoke(drop.Dispose); };
        calendar.CreateControl();
        calendar.Size = calendar.Wanted();
        host.Size = drop.Size = calendar.Size;      // (the calendar rounds what it is given)
        drop.Show(screen);
        calendar.Focus();
    }

    internal sealed class Days : MonthCalendar
    {
        public event Action<DateTime>? Picked;
        public event Action? Cancelled;

        public Days() { MaxSelectionCount = 1; }

        // Windows draws a themed calendar in its own light colours only: in the dark it is drawn unthemed, in ours.
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!Theme.Dark) return;
            SetWindowTheme(Handle, "", "");
            var p = Theme.P;
            BackColor = p.Back; ForeColor = p.Text; TitleBackColor = p.Accent; TitleForeColor = Color.White;      // (the names of the days are written in the title's back colour) TrailingForeColor = p.Dim;
        }

        // the size of one month as it is drawn now
        public Size Wanted()
        {
            var r = new Rect();
            SendMessage(Handle, 0x1009 /* MCM_GETMINREQRECT */, 0, ref r);
            return r.Right > r.Left ? new Size(r.Right - r.Left, r.Bottom - r.Top) : Size;
        }

        protected override bool IsInputKey(Keys keyData) => true;      // (the popup would take the arrows)

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => Key(keyData) || base.ProcessCmdKey(ref msg, keyData);

        internal bool Key(Keys key)
        {
            if (key == Keys.Enter) { Picked?.Invoke(SelectionStart); return true; }
            if (key == Keys.Escape) { Cancelled?.Invoke(); return true; }
            return false;
        }

        // A click on a day picks it (the arrows at the top only turn the months).
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x202 /* WM_LBUTTONUP */) return;
            var hit = HitTest((short)(long)m.LParam, (short)((long)m.LParam >> 16));
            if (hit.HitArea is HitArea.Date or HitArea.PrevMonthDate or HitArea.NextMonthDate) Picked?.Invoke(SelectionStart);
        }

        [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessage(IntPtr h, int msg, nint w, ref Rect r);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(IntPtr h, string app, string ids);
    }
}
