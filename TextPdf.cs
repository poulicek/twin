using System.Diagnostics;
using System.Globalization;
using System.Net;
using Microsoft.Win32;

namespace Twin;

// A shown text as a PDF: the formatted text as a page (Page, pure), printed by the browser that comes with Windows (Edge, else Chrome) without a window, so
// that links, emoji in colour and selectable text come out. Tests: tests/TextPdfTests.cs.
internal static class TextPdf
{
    // text: Markdown with "\n" line ends
    public static string Page(string text, string title, bool a4)
    {
        // black on white whatever the theme; spaces and tabs stay
        var look = $$"""
            @page { size: {{(a4 ? "A4" : "Letter")}}; margin: 20mm }
            body { margin: 0; font: 11pt/1.35 'Segoe UI', 'Segoe UI Emoji', sans-serif; color: #000; white-space: pre-wrap; tab-size: 4; overflow-wrap: anywhere }
            h1 { font-size: 18pt } h2 { font-size: 15pt } h3 { font-size: 12.5pt } h1, h2, h3 { line-height: 1.35; break-after: avoid }
            ul, ol { padding-left: 1.8em } li.sign { list-style: none; text-indent: -1.45em }
            pre, code { font-family: Consolas, monospace; font-size: 10pt } pre { white-space: pre-wrap; background: #f4f4f4; padding: 4pt 6pt }
            blockquote { color: #555 } hr { border: 0; border-top: 1px solid #bbb; margin: 6pt 0 } a { color: #0b57d0 }
            td { border: 1px solid #bbb; padding: 2pt 6pt; vertical-align: top } tr { break-inside: avoid }
            """;
        return $"<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>{WebUtility.HtmlEncode(title)}</title><style>{look}</style></head><body>{MarkdownHtml.Of(text, 0, text.Length, signs: true).Html}</body></html>";
    }

    // Writes the PDF, over a file that is there. Blocks for some seconds. Throws IOException / UnauthorizedAccessException with what to tell.
    public static void Save(string text, string title, string to)
    {
        var browser = Browser() ?? throw new IOException("Microsoft Edge is needed to make a PDF");
        var dir = TempCopies.Default.NewFolder("pdf");
        try
        {
            string page = Path.Combine(dir, "page.html"), made = Path.Combine(dir, "page.pdf");
            File.WriteAllText(page, Page(text, title, RegionInfo.CurrentRegion.IsMetric));
            var psi = new ProcessStartInfo(browser) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir };
            // (a profile of its own: with the user's, a browser that is open would take the call over)
            foreach (var a in new[] { "--headless", "--disable-gpu", "--no-first-run", "--disable-extensions", "--user-data-dir=" + Path.Combine(dir, "profile"),
                                      "--no-pdf-header-footer", "--print-to-pdf=" + made, new Uri(page).AbsoluteUri }) psi.ArgumentList.Add(a);
            using (var p = Process.Start(psi) ?? throw new IOException("The browser did not start"))
                if (!p.WaitForExit(60000)) { try { p.Kill(true); } catch { } throw new IOException("The browser did not answer in time"); }
            if (!File.Exists(made)) throw new IOException("The browser made no PDF");
            File.Copy(made, to, true);
        }
        catch (System.ComponentModel.Win32Exception ex) { throw new IOException(ex.Message, ex); }
        finally { Remove(dir); }
    }

    private static string? Browser()
    {
        foreach (var exe in new[] { "msedge.exe", "chrome.exe" })
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                if (key?.GetValue(null) is string path && File.Exists(path = path.Trim('"'))) return path;
            }
        return null;
    }

    // The browser's helpers may hold their files a moment longer; what stays is deleted by TempCopies.CleanUp.
    private static void Remove(string dir)
    {
        for (int i = 0; i < 5; i++)
            try { Directory.Delete(dir, true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(200); }
    }
}
