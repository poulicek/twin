namespace Twin;

// Children of a control that are drawn over it (the thumbnails, marks and lines of the text view): made as they are needed, used again, hidden when there are
// fewer. Disabled, so that the control below gets the mouse. Each kind has its own pool and knows nothing of the others.
internal sealed class MarkPool<T>(Control on) where T : Control, new()
{
    private readonly List<T> _made = new();

    public IReadOnlyList<T> All => _made;

    // The next one is made hidden: the caller places it, then shows it.
    public T At(int i)
    {
        if (i == _made.Count)
        {
            var mark = new T { Enabled = false, Visible = false };
            _made.Add(mark);
            on.Controls.Add(mark);
        }
        return _made[i];
    }

    // Those from here on are not used now.
    public void HideFrom(int used)
    {
        for (int i = used; i < _made.Count; i++) if (_made[i].Visible) _made[i].Visible = false;
    }
}
