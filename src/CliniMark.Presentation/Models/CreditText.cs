using System.Text.RegularExpressions;

namespace CliniMark.Presentation.Models;

/// <summary>
/// The image credit line as the annotation pages show it ("full credit" under the image). The dataset's credit lines
/// end with a note naming MedAnnotate; at the study lead's request (2027-01-02) the pages show a short neutral note
/// instead, which still says the text was shortened, as the Creative Commons licences require. The stored credit line
/// (and the export) is unchanged.
/// </summary>
public static partial class CreditText
{
    public const string ShortenedNote = "Text shortened; image unchanged.";

    // "...; text shortened by MedAnnotate (figure references, ...); image not modified by MedAnnotate." (since 0.2.0)
    [GeneratedRegex(@"\s*;\s*text shortened by MedAnnotate\b.*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ShortenedTail();

    // "...; no modification by MedAnnotate." / "...; no further modification by MedAnnotate." (before 0.2.0: nothing changed)
    [GeneratedRegex(@"\s*;\s*no (?:further )?modification by MedAnnotate\.?\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex UnchangedTail();

    public static string ForDisplay(string attribution)
    {
        var text = attribution.Trim();
        if (ShortenedTail().IsMatch(text)) return Sentence(ShortenedTail().Replace(text, "")) + " " + ShortenedNote;
        if (UnchangedTail().IsMatch(text)) return Sentence(UnchangedTail().Replace(text, ""));
        return text;
    }

    private static string Sentence(string text)
    {
        var trimmed = text.TrimEnd();
        return trimmed.Length == 0 || trimmed.EndsWith('.') ? trimmed : trimmed + ".";
    }
}
