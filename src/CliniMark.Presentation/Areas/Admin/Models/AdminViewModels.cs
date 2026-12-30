using System.Globalization;
using CliniMark.Core.Models;
using CliniMark.Infrastructure.Services.Admin;
using CliniMark.Presentation.Dtos;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.WebUtilities;

namespace CliniMark.Presentation.Areas.Admin.Models;

public sealed record DashboardViewModel(OverviewStats Stats, TimeSpan StaleAfter, ProblemSummary Problems, MetadataCheckSummary MetadataChecks);

public sealed record ImagesViewModel(Paged<ImageRow> Images, ImageQuery Query, CategoryOptions Categories, ImageSummary Summary);

public sealed record AnalysisViewModel(AnalysisResult Result, CategoryOptions Categories);

public sealed record TermsViewModel(Paged<TermRow> Rows, TermSummary Summary, TermQuery Query, CategoryOptions Categories);

public sealed record StudentsViewModel(OverviewStats Stats, IReadOnlyList<ParticipantRow> Students, IReadOnlyList<LockRow> Locks,
    Paged<ResponseRow> Groups, TimeSpan StaleAfter);

/// <summary>
/// The participant page: their work (Shown = their Images worked on after the list's own filters), and the study team's
/// tools for their images.
/// </summary>
public sealed record ParticipantPageModel(ParticipantDetail Detail, ParticipantBreakdown Breakdown, IReadOnlyList<PriorityRow> Priorities,
    CategoryOptions Categories, IReadOnlyList<Person> MoveTargets, WorkQuery Work, IReadOnlyList<ParticipantWork> Shown);

/// <summary>
/// Previous and Next on the image page, for the list it was opened from: Lead names the list (with PersonName linking to
/// a participant), Carried is the query that keeps the list's filters on every step, BackUrl returns to the list.
/// </summary>
public sealed record ImageStepsModel(string Lead, string? PersonName, string? PersonUrl, bool Filtered, int Position, int Count, int? PreviousId, int? NextId,
    string Carried, string BackUrl, string BackText)
{
    public bool InList => Position > 0;
}

/// <summary>One multi-choice filter (Shared/_MultiSelect): values are lower case, labels as shown.</summary>
public sealed record MultiSelectModel(string Name, string Label, IReadOnlyList<(string Value, string Label)> Options, IReadOnlyCollection<string> Selected,
    string AllLabel = "All", string? Id = null)
{
    // Category values are listed A to Z by the name shown (the study team's rule for every admin list, 2026-12-30).
    public static MultiSelectModel For(string name, string label, IEnumerable<string> values, IEnumerable<string>? selected, string allLabel = "All", string? id = null) =>
        new(name, label, values.Select(value => (value, AdminUi.Label(value))).OrderBy(option => option.Item2, AdminUi.Alphabetical).ToList(),
            (selected ?? []).Select(value => value.Trim().ToLowerInvariant()).ToHashSet(), allLabel, id);
}

public sealed record LocksViewModel(IReadOnlyList<LockRow> Locks, TimeSpan StaleAfter)
{
    public static string Key(LockRow row) => $"{row.ImageId}:{(row.Student ? 1 : 0)}:{row.HolderId}";

    public static (int, bool, string)? ParseKey(string? key)
    {
        var parts = key?.Split(':', 3);
        return parts is [var id, "0" or "1", { Length: > 0 } holder] && int.TryParse(id, out var imageId)
            ? (imageId, parts[1] == "1", holder) : null;
    }
}

public sealed record ParticipantsViewModel(IReadOnlyList<ParticipantRow> Rows, int Total, string? Role, string? Search, string? Access = null);

public sealed record ParticipantTimeViewModel(ParticipantTime Data, bool LongestFirst)
{
    public IReadOnlyList<ImageTimeRow> Rows => LongestFirst
        ? Data.Images.OrderByDescending(row => row.Time.TotalSeconds).ThenByDescending(row => row.LastAt ?? DateTime.MinValue).ToList()
        : Data.Images;
}

public sealed record FullDataViewModel(Paged<FullCase> Cases, FullDataQuery Query);

public sealed record ResponsesViewModel(Paged<ResponseRow> Responses, ResponseQuery Query, CategoryOptions Categories, IReadOnlyList<Person> People);

public static class AdminUi
{
    public static readonly string[] Buttons = ["Save and Next Term", "Uncertain/Skip", "Not Visible/Abstract"];

    public static string RoleLabel(string role) => role switch
    {
        "Professional" => "Specialist",
        "Medical_Student" => "Student",
        _ => role
    };

    public static string MetadataFieldLabel(string field) => field switch
    {
        MetadataCheck.Modality => "Image modality",
        MetadataCheck.Speciality => "Speciality",
        MetadataCheck.BodyRegion => "Body region",
        _ => field
    };

    public static string MetadataVerdictLabel(string verdict) => verdict switch
    {
        MetadataCheck.Correct => "Confirmed",
        MetadataCheck.Corrected => "Corrected",
        MetadataCheck.CannotTell => "Can't tell",
        _ => verdict
    };

    public static string ButtonLabel(string? button) => button switch
    {
        "Save and Next Term" => "Saved",
        "Uncertain/Skip" => "Uncertain",
        "Not Visible/Abstract" => "Not visible",
        null => "—",
        _ => button
    };

    // Same hues as the response chart on the overview.
    public static string ButtonClass(string? button) => button switch
    {
        "Save and Next Term" => "answer-saved",
        "Uncertain/Skip" => "answer-uncertain",
        "Not Visible/Abstract" => "answer-notvisible",
        _ => "answer-none"
    };

    public static string ButtonIcon(string? button) => button switch
    {
        "Save and Next Term" => "bi-check2",
        "Uncertain/Skip" => "bi-question-circle",
        "Not Visible/Abstract" => "bi-eye-slash",
        _ => "bi-dash"
    };

    public static string Seconds(long? milliseconds) => milliseconds switch
    {
        null => "—",
        < 60_000 => (milliseconds.Value / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s",
        _ => $"{milliseconds.Value / 60_000} min {milliseconds.Value % 60_000 / 1000} s"
    };

    public static string Percent(int part, int whole) =>
        whole == 0 ? "0%" : (part * 100.0 / whole).ToString("0.#", CultureInfo.InvariantCulture) + "%";

    public static double Share(int part, int whole) => whole == 0 ? 0 : Math.Round(part * 100.0 / whole, 2);

    public static string Iso(DateTime? value) =>
        value == null ? "" : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture);

    // Time spent: "45 s", "6 min 05 s", "2 h 07 min".
    public static string Duration(long seconds) => seconds switch
    {
        < 60 => $"{Math.Max(0, seconds)} s",
        < 3600 => $"{seconds / 60} min {(seconds % 60).ToString("00", CultureInfo.InvariantCulture)} s",
        _ => $"{seconds / 3600} h {(seconds % 3600 / 60).ToString("00", CultureInfo.InvariantCulture)} min"
    };

    // A total that includes estimated time is marked as approximate.
    public static string Duration(TimeSpent time) => (time.EstimatedSeconds > 0 ? "≈ " : "") + Duration(time.TotalSeconds);

    public static string Hours(TimeSpan span) => span.TotalHours.ToString("0.#", CultureInfo.InvariantCulture) + " h";

    // Selections are stored as "a,b,c"; show them as a readable list.
    // A participant's stored selection ("mri,ct") as the lists write it, A to Z: "CT, MRI".
    public static string List(string? value) =>
        string.Join(", ", AToZ((value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Select(Label));

    // Alphabetical by the name shown, ignoring case: how every admin page lists category values.
    public static readonly StringComparer Alphabetical = StringComparer.Create(System.Globalization.CultureInfo.InvariantCulture, System.Globalization.CompareOptions.IgnoreCase);

    public static IEnumerable<string> AToZ(IEnumerable<string> values) => values.OrderBy(Label, Alphabetical);

    public static string Title(string value) => value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];

    // A stored category value (lower case) as the study's lists write it, such as "mri" as MRI; a value no list knows
    // keeps its first letter capitalised, and an empty one reads "(missing)".
    public static string Label(string? value)
    {
        var text = value?.Trim() ?? "";
        if (text.Length == 0) return "(missing)";
        return ImageFilterOptions.ImageModalities.Concat(ImageFilterOptions.Specialities).Concat(ImageFilterOptions.BodyRegions)
            .FirstOrDefault(option => string.Equals(option, text, StringComparison.OrdinalIgnoreCase)) ?? Title(text);
    }

    /// <summary>The current URL with one query value replaced (paging, tabs), keeping every filter.</summary>
    // A filter that takes several values repeats its key (speciality=a&speciality=b); each value is kept as it came.
    public static string With(HttpRequest request, string key, string? value, string? path = null)
    {
        var pairs = QueryHelpers.ParseQuery(request.QueryString.Value)
            .Where(pair => !string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
            .SelectMany(pair => pair.Value.Where(item => !string.IsNullOrEmpty(item)).Select(item => new KeyValuePair<string, string>(pair.Key, item!)))
            .ToList();
        if (!string.IsNullOrEmpty(value)) pairs.Add(new KeyValuePair<string, string>(key, value));
        return (path ?? request.PathBase + request.Path) + new QueryBuilder(pairs).ToQueryString();
    }

    public static string CurrentUrl(HttpRequest request) => request.PathBase + request.Path + request.QueryString;

    /// <summary>The current URL without the given query keys (clearing one group of filters while keeping the others).</summary>
    public static string Without(HttpRequest request, params string[] keys)
    {
        var pairs = QueryHelpers.ParseQuery(request.QueryString.Value)
            .Where(pair => !keys.Contains(pair.Key, StringComparer.OrdinalIgnoreCase))
            .SelectMany(pair => pair.Value.Where(item => !string.IsNullOrEmpty(item)).Select(item => new KeyValuePair<string, string>(pair.Key, item!)));
        return request.PathBase + request.Path + new QueryBuilder(pairs).ToQueryString();
    }
}
