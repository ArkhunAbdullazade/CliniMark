using CliniMark.Presentation.Models;

namespace CliniMark.Tests;

/// <summary>The "full credit" under the image names no MedAnnotate and keeps a short note that the text was shortened (2027-01-02).</summary>
public sealed class CreditTextTests
{
    private const string Credit = "Figure 2 from Example A, Example B. Example case. Example Journal. 2020. (CC BY 4.0); distributed in MultiCaRe v3.0.1 (compilation CC BY-NC-SA 4.0)";

    [Fact]
    public void TheMedAnnotateNoteBecomesAShortNeutralOne()
    {
        var stored = Credit + "; text shortened by MedAnnotate (figure references, panel labels and near-duplicate sentences removed, paragraphs joined); image not modified by MedAnnotate.";
        Assert.Equal(Credit + ". Text shortened; image unchanged.", CreditText.ForDisplay(stored));
        Assert.DoesNotContain("MedAnnotate", CreditText.ForDisplay(stored));
    }

    [Theory]
    [InlineData("; no modification by MedAnnotate.")]
    [InlineData("; no further modification by MedAnnotate.")]
    public void AnOlderNothingChangedNoteIsSimplyDropped(string tail) =>
        Assert.Equal(Credit + ".", CreditText.ForDisplay(Credit + tail));

    [Fact]
    public void OtherCreditLinesAreShownAsTheyAre() =>
        Assert.Equal("Photo: Example Hospital (CC BY 4.0).", CreditText.ForDisplay("  Photo: Example Hospital (CC BY 4.0).  "));
}
