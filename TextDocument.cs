using System.Text;

namespace Twin;

// Where a text that is edited is read from and saved to (TextStores). Blocking: pool threads.
internal interface ITextStore
{
    bool ReadOnly { get; }
    byte[] Read(int limit);      // at most limit + 1 bytes: more than limit says "too large"
    void Write(byte[] bytes);
}

internal enum SaveResult { Saved, Unchanged, ChangedElsewhere, Failed }
internal readonly record struct Saved(SaveResult Result, string Problem = "");

// One file while it is edited: its text (line ends as "\n"), saving it back the way it was written, and what it was when it was opened, to go back to.
// It never writes over a change somebody else made meanwhile, and never loses the text: what cannot be saved is kept as a copy (Finish).
// No UI; TextEditor shows it. Tests: tests/TextDocumentTests.cs.
internal sealed class TextDocument
{
    public const int MaxBytes = 2 << 20;

    private ITextStore _store;
    private volatile Start _start;          // what there is to go back to
    private byte[] _stored;                 // what the store has, as far as this document knows
    private readonly Encoding _encoding;
    private readonly string _newline;
    private volatile string _text;
    private readonly object _saving = new();

    public string OriginalText => _start.Text;
    public string Text => _text;
    public bool Changed => _text != OriginalText;                 // since it was opened
    public bool CanDiscard => Changed && OriginalText.Length > 0; // (a text that began empty would only be emptied)
    public bool Unsaved => !Encode(_text).AsSpan().SequenceEqual(_stored);

    private TextDocument(ITextStore store, byte[] bytes, TextFile file)
    {
        _store = store; _stored = bytes; _encoding = file.Encoding;
        _newline = file.Text.Contains("\r\n") ? "\r\n" : file.Text.Contains('\r') ? "\r" : file.Text.Contains('\n') ? "\n" : "\r\n";
        _text = Normal(file.Text);
        _start = new(_text, bytes);
    }

    private sealed record Start(string Text, byte[] Bytes);

    // The text as it is now is what "changed" and discarding are measured from.
    public void Accept() => _start = new(_text, Encode(_text));

    private static string Normal(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    // No document, and why: what could not be written back as it is, is not edited. Blocks.
    public static (TextDocument? Doc, string Why) Open(ITextStore store)
    {
        try
        {
            if (store.ReadOnly) return (null, "Read-only file");
            var bytes = store.Read(MaxBytes);
            if (bytes.Length > MaxBytes) return (null, "Too large to edit here");
            var file = TextFile.Read(new MemoryStream(bytes), bytes.Length);
            if (file.Note.Length > 0) return (null, file.Note);
            if (!file.Encoding.GetPreamble().Concat(file.Encoding.GetBytes(file.Text)).SequenceEqual(bytes)) return (null, "Its encoding cannot be kept: not edited");
            return (new(store, bytes, file), "");
        }
        catch (Exception ex) { return (null, ex.Message); }
    }

    public void Edit(string text) => _text = Normal(text);

    // Has somebody else changed the file? Blocks.
    public bool Stale()
    {
        try { return !_store.Read(MaxBytes).AsSpan().SequenceEqual(_stored); }
        catch (Exception) { return false; }      // (cannot be read just now: keep what is shown)
    }

    // The text as the file would have it: untouched text is the very bytes that were opened or accepted (mixed line ends too).
    private byte[] Encode(string text)
    {
        var start = _start;
        if (text == start.Text) return start.Bytes;
        var full = _newline == "\n" ? text : text.Replace("\n", _newline);
        full = Encoding.Unicode.GetString(Encoding.Unicode.GetBytes(full));      // (half a character becomes U+FFFD: no encoding takes it, and the rest of the text must be saved)
        var enc = _encoding;
        if (enc.GetString(enc.GetBytes(full)) != full) enc = new UTF8Encoding(true);      // (a character the ANSI code page does not have)
        return enc.GetPreamble().Concat(enc.GetBytes(full)).ToArray();
    }

    // Blocks. The store is read first (changed by somebody else: left alone) and after writing (it must have taken the text).
    public Saved Save()
    {
        lock (_saving)
        {
            var bytes = Encode(_text);
            if (bytes.AsSpan().SequenceEqual(_stored)) return new(SaveResult.Unchanged);
            try
            {
                var now = _store.Read(MaxBytes);
                if (!now.AsSpan().SequenceEqual(_stored) && !now.AsSpan().SequenceEqual(bytes)) return new(SaveResult.ChangedElsewhere, "Changed elsewhere");
                _store.Write(bytes);
                if (!_store.Read(MaxBytes).AsSpan().SequenceEqual(bytes)) return new(SaveResult.Failed, "The file did not take the text");
                _stored = bytes;
                return new(SaveResult.Saved);
            }
            catch (Exception ex) { return new(SaveResult.Failed, ex.Message); }
        }
    }

    // The file gets another name (`move` does it): never during a save, and what is typed goes to `store` from then on. Blocks.
    public void Move(ITextStore store, Action move) { lock (_saving) { move(); _store = store; } }

    // The text goes to another place (`put` writes it there) and is saved to that one from then on; what was changed before is accepted. Blocks. Throws what `put` throws.
    public void SaveTo(Func<byte[], ITextStore> put)
    {
        lock (_saving)
        {
            var text = _text; var bytes = Encode(text);
            _store = put(bytes);
            _stored = bytes; _start = new(text, bytes);
        }
    }

    // The last save. "" = the file has the text; else what is to be told, with where the copy of the text went.
    public string Finish(string name, string keepIn)
    {
        var s = Save();
        return s.Result is SaveResult.Saved or SaveResult.Unchanged ? "" : $"{name} not saved ({s.Problem}). Your text is in {KeepCopy(name, keepIn)}";
    }

    public string KeepCopy(string name, string dir)
    {
        Directory.CreateDirectory(dir);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var path = Path.Combine(dir, $"{stamp} {name}");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(dir, $"{stamp} ({i}) {name}");      // (a copy never replaces one)
        File.WriteAllBytes(path, Encode(_text));
        return path;
    }
}
