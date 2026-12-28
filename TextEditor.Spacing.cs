namespace Twin;

// TextEditor: the room below paragraphs and lists (MarkdownSpacing says which), a look like any other (TextEditor.Look). Whether a line wraps is known
// only once the box has laid it out, so a line that begins or ends to wrap is styled once more.
internal sealed partial class TextEditor
{
    private bool[] _spaced = [];
    private bool _respacing;

    private int Space(int line) => line < _spaced.Length && _spaced[line] ? MarkdownSpacing.Space : 0;

    private bool[] Spacing(List<MdLine> lines) => MarkdownSpacing.Below(lines, _folds.Hidden,
        n => _box.GetLineFromCharIndex(lines[n].Start) != _box.GetLineFromCharIndex(lines[n].Start + lines[n].Text.Length));
}
