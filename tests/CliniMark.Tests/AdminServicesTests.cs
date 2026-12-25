using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CliniMark.Core.Models;
using CliniMark.Core.Services;
using CliniMark.Infrastructure.Data;
using CliniMark.Infrastructure.Repositories;
using CliniMark.Infrastructure.Services;
using CliniMark.Infrastructure.Services.Admin;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace CliniMark.Tests;

public sealed class AdminServicesTests
{
    private const string Coordinates = """
        {"version":1,"coordinateSystem":"image-pixels","imageWidth":1000,"imageHeight":500,"annotations":[{"type":"rectangle","points":[[10,20],[100,20],[100,80],[10,80]]}]}
        """;

    [Fact]
    public async Task ReleasingPartialWorkKeepsTheAnswersAndTheNextSpecialistStartsAFullSet()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);

        var result = await db.Assignments.ReleaseAsync(1, false, db.First.Id, db.Admin.Id);

        Assert.True(result.Released);
        Assert.Equal(1, result.KeptResponses);
        var image = await db.Context.MedDatas.AsNoTracking().SingleAsync(item => item.Id == 1);
        Assert.Null(image.LockedByUserId);
        Assert.Null(image.LockedAt);
        Assert.Null(image.KeywordStates);
        var audit = await db.Context.AdminActions.SingleAsync();
        Assert.Equal("release-specialist-lock", audit.Action);
        Assert.Equal(db.Admin.Id, audit.AdminUserId);
        Assert.Equal(db.First.Id, audit.TargetUserId);
        Assert.DoesNotContain("@", audit.Details);

        Assert.Equal(1, (await db.AssignAsync(db.Second)).MedData?.Id);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.Second, Answer("lesion"))).Success);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.Second, Answer("margin"))).Success);
        Assert.True((await db.Repository.SaveMetadataChecksAsync(db.Second, 1, LabelChecks.Answered)).Success);
        Assert.True((await db.Repository.CompleteProfessionalAsync(1, db.Second)).Success);
        // The first specialist's next save is refused with a message that tells them to reload.
        var late = await db.Repository.SaveProfessionalAsync(db.First, Answer("margin"));
        Assert.False(late.Success);
        Assert.Contains("Reload the page", late.Message);

        var complete = await db.Queries.GetResponsesAsync(new ResponseQuery { Completeness = Completeness.CompleteOnly });
        var incomplete = await db.Queries.GetResponsesAsync(new ResponseQuery { Completeness = Completeness.IncompleteOnly });
        var all = await db.Queries.GetResponsesAsync(new ResponseQuery());
        Assert.Equal(2, complete.Total);
        Assert.All(complete.Items, row => Assert.Equal(db.Second.Id, row.AnnotatorId));
        Assert.Equal(db.First.Id, Assert.Single(incomplete.Items).AnnotatorId);
        Assert.Equal(3, all.Total);
    }

    [Fact]
    public async Task ReleaseIsRefusedWhenTheLockChangedHands()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);

        var result = await db.Assignments.ReleaseAsync(1, false, db.Second.Id, db.Admin.Id);

        Assert.False(result.Released);
        Assert.Equal(db.First.Id, (await db.Context.MedDatas.AsNoTracking().SingleAsync(item => item.Id == 1)).LockedByUserId);
        Assert.Empty(await db.Context.AdminActions.ToListAsync());
    }

    [Fact]
    public async Task SweeperReleasesOnlyIdleEmptyLocks()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);               // image 1, will hold partial work
        await db.AssignAsync(db.Second);              // image 2, empty
        await db.AssignAsync(db.Student, true);       // image 1, student
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);
        var now = DateTime.UtcNow;

        Assert.Equal(0, await db.Assignments.ReleaseIdleEmptyLocksAsync(TimeSpan.FromHours(12), now));

        foreach (var image in await db.Context.MedDatas.ToListAsync())
        {
            if (image.LockedAt != null) image.LockedAt = now.AddHours(-13);
            if (image.StudentLockedAt != null) image.StudentLockedAt = now.AddHours(-13);
        }
        foreach (var answer in await db.Context.AnnotatedMedDatas.ToListAsync())
            answer.CreatedAt = now.AddHours(-13);
        await db.Context.SaveChangesAsync();
        db.Context.ChangeTracker.Clear();

        Assert.Equal(2, await db.Assignments.ReleaseIdleEmptyLocksAsync(TimeSpan.FromHours(12), now));
        var images = await db.Context.MedDatas.AsNoTracking().OrderBy(item => item.Id).ToListAsync();
        Assert.Equal(db.First.Id, images[0].LockedByUserId);
        Assert.Null(images[0].LockedByStudentUserId);
        Assert.Null(images[1].LockedByUserId);
        Assert.Equal(1, await db.Context.AnnotatedMedDatas.CountAsync());
        Assert.All(await db.Context.AdminActions.ToListAsync(), action => Assert.Null(action.AdminUserId));

        var locks = await db.Queries.GetLocksAsync();
        var partial = Assert.Single(locks);
        Assert.True(partial.HasPartialWork);
        Assert.Equal(LockState.Stale, partial.State);
        Assert.Equal((1, 2), (partial.TermsSaved, partial.TermsTotal));
    }

    [Fact]
    public async Task OverviewCountsProgressPeopleAndGaps()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, new AnnotatedMedData
        {
            MedDataId = 1, ExtractedKeyword = "margin", PressedButton = "Uncertain/Skip", Timestamps = "(0,0)"
        })).Success);
        Assert.True((await db.Repository.SaveMetadataChecksAsync(db.First, 1, LabelChecks.Answered)).Success);
        Assert.True((await db.Repository.CompleteProfessionalAsync(1, db.First)).Success);
        await db.AssignAsync(db.Student, true);

        var overview = await db.Queries.GetOverviewAsync();

        Assert.Equal(3, overview.TotalImages);
        Assert.Equal(new RoleProgress(2, 1, 0, 1), overview.Specialist);
        Assert.Equal(new RoleProgress(3, 0, 1, 2), overview.Student);
        Assert.Equal((2, 1), (overview.Specialists, overview.Students));
        Assert.Equal(2, overview.SpecialistResponses);
        Assert.Equal((1, 1), (overview.ActiveNow, overview.ActiveStudents));
        Assert.Contains(overview.ResponseMix, bin => bin.Label == "Uncertain/Skip" && bin.Count == 1);
        Assert.Equal(1, overview.FirstDrawSeconds.Sum(bin => bin.Count));
        // Image 3 is dermatology: no specialist or student selected it.
        Assert.Equal(1, overview.UnreachableStudentImages);
        Assert.Equal(1, overview.ImagesMissingKeywords);
        Assert.Contains(overview.Categories["Speciality"], item => item.Value == "cardiology" && item.Images == 2);
        Assert.Equal(2, overview.Activity.Sum(bucket => bucket.Specialist));
    }

    [Fact]
    public async Task ParticipantsShowCompletedPartialAndRemainingWork()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);

        var participants = await db.Queries.GetParticipantsAsync();
        var first = participants.Single(row => row.Person.Id == db.First.Id);
        var detail = await db.Queries.GetParticipantAsync(db.First.Id);

        Assert.Equal(3, participants.Count);
        Assert.DoesNotContain(participants, row => row.Person.Id == db.Admin.Id);
        Assert.Equal((0, 1, 1), (first.ImagesCompleted, first.PartialImages, first.Responses));
        Assert.Equal([1], first.LockedImages);
        Assert.Equal(2, first.OpenImagesLeft);
        Assert.Equal("SPEC-001", first.Person.Code);
        var work = Assert.Single(detail!.Work);
        Assert.Equal((1, 2, true), (work.Answered, work.Total, work.Locked));
    }

    [Fact]
    public async Task ImageStepsFollowTheParticipantPageOrder()
    {
        await using var db = await AdminDatabase.CreateAsync();
        var now = DateTime.UtcNow;
        // Saved work on images 1 and 3 (3 most recently), a lock on image 2 with nothing saved yet, and another
        // specialist's newer answer on image 1, which isn't part of the first specialist's work.
        db.Context.AnnotatedMedDatas.AddRange(
            new AnnotatedMedData { MedDataId = 1, Email = db.First.Email, ExtractedKeyword = "lesion", CreatedAt = now.AddHours(-3) },
            new AnnotatedMedData { MedDataId = 1, Email = db.First.Email, ExtractedKeyword = "margin", CreatedAt = now.AddHours(-2) },
            new AnnotatedMedData { MedDataId = 3, Email = db.First.Email, ExtractedKeyword = "lesion", CreatedAt = now.AddHours(-1) },
            new AnnotatedMedData { MedDataId = 1, Email = db.Second.Email, ExtractedKeyword = "lesion", CreatedAt = now });
        db.Context.AnnotatedByStudentsMedDatas.Add(new AnnotatedByStudentsMedData { MedDataId = 2, Email = db.Student.Email, CreatedAt = now });
        var locked = await db.Context.MedDatas.SingleAsync(image => image.Id == 2);
        locked.LockedByUserId = db.First.Id;
        locked.LockedAt = now;
        await db.Context.SaveChangesAsync();

        // Current lock first, then the most recent saves: the participant page's list.
        Assert.Equal([2, 3, 1], (await db.Queries.GetParticipantAsync(db.First.Id))!.Work.Select(item => item.ImageId));
        var first = await db.Queries.GetParticipantImageStepsAsync(db.First.Id, 2);
        var middle = await db.Queries.GetParticipantImageStepsAsync(db.First.Id, 3);
        var last = await db.Queries.GetParticipantImageStepsAsync(db.First.Id, 1);
        Assert.Equal((1, 3, (int?)null, (int?)3), (first!.Position, first.Count, first.PreviousId, first.NextId));
        Assert.Equal((2, 3, (int?)2, (int?)1), (middle!.Position, middle.Count, middle.PreviousId, middle.NextId));
        Assert.Equal((3, 3, (int?)3, (int?)null), (last!.Position, last.Count, last.PreviousId, last.NextId));
        Assert.Equal("first", middle.Person.FullName);

        // An image outside their list, and links naming someone who isn't a participant.
        var outside = await db.Queries.GetParticipantImageStepsAsync(db.Second.Id, 3);
        Assert.Equal((false, 1, (int?)null, (int?)null), (outside!.InList, outside.Count, outside.PreviousId, outside.NextId));
        Assert.Null(await db.Queries.GetParticipantImageStepsAsync("nobody", 1));
        Assert.Null(await db.Queries.GetParticipantImageStepsAsync(db.Admin.Id, 1));

        // Students step through the images their groups were saved on.
        var student = await db.Queries.GetParticipantImageStepsAsync(db.Student.Id, 2);
        Assert.Equal((1, 1), (student!.Position, student.Count));

        // A removed image no longer counts as locked, as on the participant page.
        locked.ExcludedAt = now;
        await db.Context.SaveChangesAsync();
        Assert.Equal(2, (await db.Queries.GetParticipantImageStepsAsync(db.First.Id, 3))!.Count);
    }

    [Fact]
    public async Task ImagesFilterByStatusAndSearch()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);

        var inProgress = await db.Queries.GetImagesAsync(new ImageQuery { SpecialistStatus = ["in-progress"] });
        var dermatology = await db.Queries.GetImagesAsync(new ImageQuery { Speciality = ["dermatology"] });
        var byTerm = await db.Queries.GetImagesAsync(new ImageQuery { Search = "margin" });

        Assert.Equal(db.First.Id, Assert.Single(inProgress.Items).SpecialistHolder?.Id);
        Assert.Equal(3, Assert.Single(dermatology.Items).Id);
        Assert.Equal(1, Assert.Single(byTerm.Items).Id);
        var detail = await db.Queries.GetImageAsync(1);
        Assert.Equal(["lesion", "margin"], detail!.Keywords);
        Assert.Equal(db.First.Id, detail.SpecialistLock?.UserId);
    }

    [Theory]
    [InlineData(IdentityMode.Pseudonymous)]
    [InlineData(IdentityMode.Full)]
    [InlineData(IdentityMode.None)]
    public async Task ArchiveHoldsEveryTableAndOnlyFullIdentityHasEmails(IdentityMode identity)
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion", "=SUM(A1)"))).Success);
        await db.AssignAsync(db.Student, true);
        Assert.True((await db.Repository.SaveStudentAsync(db.Student,
            [new AnnotatedByStudentsMedData { MedDataId = 1, Coordinates = Coordinates, TextualAnnotation = "lesion, \"left\"" }])).Success);

        var files = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions { Identity = identity }));

        var expected = new List<string> { "README.txt", "answer_revisions.csv", "custom_annotations.csv", "image_comments.csv", "full_data.csv", "image_skips.csv", "images.csv", "metadata_checks.csv", "pixel_masks.csv", "problem_reports.csv", "progress.csv", "specialist_responses.csv", "student_annotations.csv" };
        if (identity != IdentityMode.None) expected.Add("participants.csv");
        Assert.Equal(expected.Order(), files.Keys.Order());
        Assert.Equal(identity == IdentityMode.Full, files.Values.Any(text => text.Contains("first@example.test")));
        var specialist = files["specialist_responses.csv"].Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, specialist.Length);
        Assert.Contains("'=SUM(A1)", specialist[1]);
        Assert.Contains("\"lesion, \"\"left\"\"\"", files["student_annotations.csv"]);
        Assert.Equal(identity != IdentityMode.None, specialist[0].Contains("AnnotatorCode"));
    }

    [Fact]
    public async Task IncompleteOnlyArchiveAndJsonFormat()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);

        var files = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions
        {
            Completeness = Completeness.IncompleteOnly, Format = ExportFormat.Json
        }));

        using var answers = JsonDocument.Parse(files["specialist_responses.json"]);
        var row = Assert.Single(answers.RootElement.EnumerateArray());
        Assert.False(row.GetProperty("SetComplete").GetBoolean());
        Assert.Equal("SPEC-001", row.GetProperty("AnnotatorCode").GetString());
        Assert.Equal(1200, row.GetProperty("MsUntilFirstDraw").GetInt64());
        using var groups = JsonDocument.Parse(files["student_annotations.json"]);
        Assert.Empty(groups.RootElement.EnumerateArray());
        using var images = JsonDocument.Parse(files["images.json"]);
        Assert.Equal(3, images.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task ImageExportCarriesSourceLicenceAndAttribution()
    {
        await using var db = await AdminDatabase.CreateAsync();
        var image = db.Context.MedDatas.Find(1)!;
        image.SourceLicense = "CC BY-NC 4.0";
        image.Attribution = "A. Author et al. \"Case report\". Journal (2024). Licensed under CC BY-NC 4.0.";
        await db.Context.SaveChangesAsync();

        var files = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions { Format = ExportFormat.Json }));

        using var images = JsonDocument.Parse(files["images.json"]);
        var first = images.RootElement.EnumerateArray().First(row => row.GetProperty("ImageId").GetInt32() == 1);
        Assert.Equal("CC BY-NC 4.0", first.GetProperty("SourceLicense").GetString());
        Assert.Equal(image.Attribution, first.GetProperty("Attribution").GetString());
    }

    [Theory]
    [InlineData(ExportFormat.Csv, ".csv")]
    [InlineData(ExportFormat.Json, ".json")]
    public async Task ImageArchiveHoldsResultsAndTheExactBytesOfEveryImage(ExportFormat format, string extension)
    {
        await using var db = await AdminDatabase.CreateAsync();
        db.Context.MedDatas.Find(3)!.ExcludedAt = DateTime.UtcNow;
        await db.Context.SaveChangesAsync();
        var files = new Dictionary<int, byte[]> { [1] = Jpeg(1), [2] = Png(2), [3] = Jpeg(3) };

        var archive = await WriteImageArchiveAsync(db, new ImageServer(request => files[IdOf(request)]), new ExportOptions { Format = format, IncludeImages = true });

        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        Assert.Equal(["README.txt", "answer_revisions" + extension, "custom_annotations" + extension, "full_data" + extension, "image_comments" + extension, "image_skips" + extension, "images" + extension, "images/1.jpg", "images/2.png", "images/3.jpg", "images_manifest" + extension,
            "metadata_checks" + extension, "participants" + extension, "pixel_masks" + extension, "problem_reports" + extension, "progress" + extension, "specialist_responses" + extension, "student_annotations" + extension],
            zip.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal));
        Assert.Equal(files[1], EntryBytes(zip, "images/1.jpg"));
        Assert.Equal(files[2], EntryBytes(zip, "images/2.png"));
        Assert.Equal(files[3], EntryBytes(zip, "images/3.jpg"));
        var manifest = Encoding.UTF8.GetString(EntryBytes(zip, "images_manifest" + extension));
        Assert.Contains(Convert.ToHexStringLower(SHA256.HashData(files[2])), manifest);
        Assert.Contains("images/", Encoding.UTF8.GetString(EntryBytes(zip, "README.txt")));
    }

    [Fact]
    public async Task ImageArchiveRetriesAndNamesEveryImageItCouldNotFetch()
    {
        await using var db = await AdminDatabase.CreateAsync();
        var calls = new Dictionary<int, int>();
        var server = new ImageServer(request =>
        {
            var id = IdOf(request);
            calls[id] = calls.GetValueOrDefault(id) + 1;
            return id switch
            {
                1 when calls[id] == 1 => throw new HttpRequestException("connection reset"),
                1 => Jpeg(1),
                2 => HttpStatusCode.NotFound,
                _ => Encoding.UTF8.GetBytes("<html>sign in</html>")
            };
        });

        var archive = await WriteImageArchiveAsync(db, server, new ExportOptions { IncludeImages = true });

        using var zip = new ZipArchive(new MemoryStream(archive), ZipArchiveMode.Read);
        Assert.Equal(2, calls[1]);
        Assert.Equal(1, calls[2]);
        Assert.Equal(Jpeg(1), EntryBytes(zip, "images/1.jpg"));
        Assert.Single(zip.Entries, entry => entry.FullName.StartsWith("images/"));
        var missing = Encoding.UTF8.GetString(EntryBytes(zip, "MISSING_IMAGES.txt"));
        Assert.Contains("2\thttp-404\thttps://images.example.test/2.png", missing);
        Assert.Contains("3\tnot-an-image\thttps://images.example.test/3.png", missing);
        var manifest = Encoding.UTF8.GetString(EntryBytes(zip, "images_manifest.csv"));
        Assert.Contains("2,,,,http-404,", manifest);
    }

    [Fact]
    public async Task OnlyOneImageArchiveRunsAtATime()
    {
        await using var db = await AdminDatabase.CreateAsync();
        var service = new ImageArchiveService(db.Context, db.Export, new HttpClient(new ImageServer(_ => Jpeg(1))));
        var first = await service.PrepareAsync(new ExportOptions { IncludeImages = true });
        await Assert.ThrowsAsync<ExportBusyException>(() => service.PrepareAsync(new ExportOptions { IncludeImages = true }));
        await first.DisposeAsync();
        await using var next = await service.PrepareAsync(new ExportOptions { IncludeImages = true });
    }

    [Fact]
    public async Task InterruptedImageArchiveNeverLooksComplete()
    {
        await using var db = await AdminDatabase.CreateAsync();
        using var cancel = new CancellationTokenSource();
        var server = new ImageServer(request =>
        {
            if (IdOf(request) == 2) cancel.Cancel();
            return Jpeg(1);
        });
        var service = new ImageArchiveService(db.Context, db.Export, new HttpClient(server));
        await using var archive = await service.PrepareAsync(new ExportOptions { IncludeImages = true });
        using var output = new MemoryStream();
        var stream = new ForwardOnlyStream(output);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => archive.WriteToAsync(stream, cancel.Token));

        Assert.ThrowsAny<InvalidDataException>(() => new ZipArchive(new MemoryStream(output.ToArray()), ZipArchiveMode.Read));
    }

    private static async Task<byte[]> WriteImageArchiveAsync(AdminDatabase db, ImageServer server, ExportOptions options)
    {
        var service = new ImageArchiveService(db.Context, db.Export, new HttpClient(server));
        await using var archive = await service.PrepareAsync(options);
        using var output = new MemoryStream();
        await archive.WriteToAsync(new ForwardOnlyStream(output));
        return output.ToArray();
    }

    private static int IdOf(HttpRequestMessage request) => int.Parse(Path.GetFileNameWithoutExtension(request.RequestUri!.AbsolutePath));

    private static byte[] Jpeg(byte seed) => [0xFF, 0xD8, 0xFF, 0xE0, seed, .. Enumerable.Repeat(seed, 2000)];

    private static byte[] Png(byte seed) => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, seed];

    private static byte[] EntryBytes(ZipArchive zip, string name)
    {
        using var source = zip.GetEntry(name)!.Open();
        using var memory = new MemoryStream();
        source.CopyTo(memory);
        return memory.ToArray();
    }

    private sealed class ImageServer(Func<HttpRequestMessage, object> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request) switch
            {
                HttpStatusCode status => new HttpResponseMessage(status),
                byte[] body => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) },
                var other => throw new InvalidOperationException(other.ToString())
            });
    }

    /// <summary>Like the real response body, it can only be written forwards.</summary>
    private sealed class ForwardOnlyStream(MemoryStream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.WriteAsync(buffer, offset, count, cancellationToken);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => inner.WriteAsync(buffer, cancellationToken);
    }

    [Fact]
    public async Task ResponsesCsvFollowsTheFilter()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("margin"))).Success);

        await using var stream = await db.Export.CreateResponsesCsvAsync(new ResponseQuery { Term = "marg" }, IdentityMode.Pseudonymous);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var lines = (await reader.ReadToEndAsync()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, lines.Length);
        Assert.Contains(",margin,", lines[1]);
    }

    [Theory]
    [InlineData("=SUM(A1)")]
    [InlineData("+1+1")]
    [InlineData("-1+1")]
    [InlineData("@SUM(A1)")]
    [InlineData("\tcell")]
    public async Task CsvNeutralizesFormulasInEveryTextCellButJsonKeepsThem(string dangerous)
    {
        await using var db = await AdminDatabase.CreateAsync();
        db.First.FullName = dangerous;
        db.First.University = dangerous;
        await db.Context.SaveChangesAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion", dangerous))).Success);

        var csv = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions { Identity = IdentityMode.Full }));
        var json = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions { Identity = IdentityMode.Full, Format = ExportFormat.Json }));

        Assert.Contains("'" + dangerous, csv["specialist_responses.csv"]);
        Assert.Contains("'" + dangerous, csv["participants.csv"]);
        Assert.DoesNotContain("," + dangerous, csv["participants.csv"]);
        using var answers = JsonDocument.Parse(json["specialist_responses.json"]);
        Assert.Equal(dangerous, answers.RootElement[0].GetProperty("Comment").GetString());
    }

    [Fact]
    public async Task OpenPageHeartbeatKeepsALongIdleEmptyLockFromTheSweeper()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.Second);
        var now = DateTime.UtcNow;
        var image = await db.Context.MedDatas.SingleAsync(item => item.LockedByUserId == db.Second.Id);
        image.LockedAt = now.AddHours(-13);
        await db.Context.SaveChangesAsync();
        db.Context.ChangeTracker.Clear();

        // The open page checks in: the lock time is refreshed, so the sweeper leaves it alone however long the clinician takes.
        Assert.True(await db.Repository.RefreshAssignmentAsync(image.Id, db.Second.Id, false));
        Assert.False(await db.Repository.RefreshAssignmentAsync(image.Id, db.First.Id, false));
        Assert.Equal(0, await db.Assignments.ReleaseIdleEmptyLocksAsync(TimeSpan.FromHours(12), now));
        var refreshed = await db.Context.MedDatas.AsNoTracking().SingleAsync(item => item.Id == image.Id);
        Assert.Equal(db.Second.Id, refreshed.LockedByUserId);
        Assert.True(refreshed.LockedAt > now.AddMinutes(-1));
    }

    [Fact]
    public async Task ProblemReportsAreListedResolvedWithAuditCountedAndExported()
    {
        await using var db = await AdminDatabase.CreateAsync();
        var problems = new ProblemAdminService(db.Context);
        await db.Repository.AddProblemReportAsync(new ProblemReport
            { CreatedAt = DateTime.UtcNow, UserId = db.First.Id, MedDataId = 1, Kind = ProblemReport.UserReport, Term = "lesion", Message = "Image is blurred" });
        await db.Repository.AddProblemReportAsync(new ProblemReport
            { CreatedAt = DateTime.UtcNow.AddDays(-2), UserId = db.Student.Id, MedDataId = 2, Kind = ProblemReport.ImageLoadError, Message = "The study image did not load." });

        var open = await db.Queries.GetProblemsAsync(false, 1);
        Assert.Equal(2, open.Total);
        Assert.Equal(ProblemReport.ImageLoadError, open.Items[0].Kind);
        var typed = Assert.Single(open.Items, item => item.Kind == ProblemReport.UserReport);
        Assert.Equal("Image is blurred", typed.Message);
        Assert.Equal("lesion", typed.Term);
        Assert.Equal(db.First.Id, typed.Reporter!.Id);
        Assert.Equal(new ProblemSummary(2, 1), await db.Queries.GetProblemSummaryAsync());

        var resolved = await problems.SetResolvedAsync(typed.Id, true, db.Admin.Id);
        Assert.True(resolved.Released);
        Assert.False((await problems.SetResolvedAsync(typed.Id, true, db.Admin.Id)).Released);
        Assert.Equal(1, (await db.Queries.GetProblemsAsync(false, 1)).Total);
        var all = await db.Queries.GetProblemsAsync(true, 1);
        Assert.Equal(2, all.Total);
        Assert.Equal(db.Admin.Email, all.Items.Single(item => item.Id == typed.Id).ResolvedBy);
        Assert.Equal("resolve-problem", (await db.Context.AdminActions.SingleAsync()).Action);

        var csv = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions { Identity = IdentityMode.None }));
        Assert.Contains("Image is blurred", csv["problem_reports.csv"]);
        Assert.Contains("image-load-error", csv["problem_reports.csv"]);
        Assert.DoesNotContain(db.First.Email!, csv["problem_reports.csv"]);
    }

    [Fact]
    public async Task LabelChecksReachTheExportTheImagePageAndTheSummary()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveMetadataChecksAsync(db.First, 1,
        [
            new MetadataAnswer(MetadataCheck.Modality, MetadataCheck.Correct, null, false),
            new MetadataAnswer(MetadataCheck.Speciality, MetadataCheck.Corrected, "Rheumatology", true),
            new MetadataAnswer(MetadataCheck.BodyRegion, MetadataCheck.CannotTell, null, false)
        ])).Success);

        var files = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions { Identity = IdentityMode.Pseudonymous }));
        var rows = files["metadata_checks.csv"].Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, rows.Length);
        Assert.Contains("MetadataCheckId", rows[0]);
        Assert.Contains("Rheumatology", files["metadata_checks.csv"]);
        Assert.DoesNotContain(db.First.Email!, files["metadata_checks.csv"]);
        Assert.Contains("metadata_checks", files["README.txt"]);

        var detail = await db.Queries.GetImageAsync(1);
        Assert.Equal(3, detail!.MetadataChecks.Count);

        var summary = await db.Queries.GetMetadataCheckSummaryAsync();
        Assert.Equal(1, summary.Fields.Single(field => field.Field == MetadataCheck.Modality).Confirmed);
        Assert.Equal(1, summary.Fields.Single(field => field.Field == MetadataCheck.Speciality).Corrected);
        Assert.Equal(1, summary.Fields.Single(field => field.Field == MetadataCheck.BodyRegion).CannotTell);
        Assert.Equal(new AddedMetadataValue(MetadataCheck.Speciality, "Rheumatology", 1), Assert.Single(summary.AddedValues));
        Assert.Equal(0, summary.PhotoImages);
    }

    [Fact]
    public async Task TheSummaryCountsImagesMarkedAsPhoto()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveMetadataChecksAsync(db.First, 1,
            [new MetadataAnswer(MetadataCheck.Modality, MetadataCheck.Corrected, MetadataCheck.Photo, false)])).Success);
        Assert.Equal(1, (await db.Queries.GetMetadataCheckSummaryAsync()).PhotoImages);

        // Changing the answer takes the image out of the count.
        Assert.True((await db.Repository.SaveMetadataChecksAsync(db.First, 1,
            [new MetadataAnswer(MetadataCheck.Modality, MetadataCheck.CannotTell, null, false)])).Success);
        Assert.Equal(0, (await db.Queries.GetMetadataCheckSummaryAsync()).PhotoImages);
    }

    [Fact]
    public async Task ExportsKeepCoordinatesByteForByte()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);

        var csv = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions()));
        var json = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions { Format = ExportFormat.Json }));

        Assert.Contains("\"" + Coordinates.Replace("\"", "\"\"") + "\"", csv["specialist_responses.csv"]);
        using var answers = JsonDocument.Parse(json["specialist_responses.json"]);
        Assert.Equal(Coordinates, answers.RootElement[0].GetProperty("Coordinates").GetString());
    }

    [Fact]
    public async Task RemovedImageIsNeverAssignedAndKeepsItsAnswers()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        await db.AssignAsync(db.Student, true);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);

        var removed = await db.Assignments.SetRemovedAsync(1, true, db.Admin.Id);

        Assert.True(removed.Released);
        Assert.False((await db.Assignments.SetRemovedAsync(1, true, db.Admin.Id)).Released);
        var image = await db.Context.MedDatas.AsNoTracking().SingleAsync(item => item.Id == 1);
        Assert.NotNull(image.ExcludedAt);
        Assert.Null(image.LockedByUserId);
        Assert.Null(image.LockedByStudentUserId);
        Assert.Equal(1, await db.Context.AnnotatedMedDatas.CountAsync());
        Assert.False(await db.Repository.RefreshAssignmentAsync(1, db.First.Id, false));
        var late = await db.Repository.SaveProfessionalAsync(db.First, Answer("margin"));
        Assert.False(late.Success);
        Assert.True(late.Conflict);

        // The lowest open image is skipped for everyone, and it no longer counts in progress.
        var (next, counter) = await db.AssignAsync(db.First);
        Assert.Equal(2, next?.Id);
        Assert.Equal("0/1", counter);
        Assert.Equal(2, (await db.AssignAsync(db.Student, true)).MedData?.Id);
        var overview = await db.Queries.GetOverviewAsync(true);
        Assert.Equal(2, overview.TotalImages);
        var row = Assert.Single((await db.Queries.GetImagesAsync(new ImageQuery { SpecialistStatus = ["removed"] })).Items);
        Assert.True(row.Removed);
        var audit = await db.Context.AdminActions.AsNoTracking().SingleAsync();
        Assert.Equal("remove-image", audit.Action);
        Assert.Equal(1, audit.MedDataId);

        var archive = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions()));
        Assert.Contains(",true", archive["images.csv"].Split("\r\n")[1]);

        Assert.True((await db.Assignments.SetRemovedAsync(1, false, db.Admin.Id)).Released);
        db.Context.ChangeTracker.Clear();
        // The first specialist's other assignment is empty, so the restored image with their partial work can come back.
        Assert.Null((await db.Context.MedDatas.AsNoTracking().SingleAsync(item => item.Id == 1)).ExcludedAt);
        Assert.Equal("restore-image", (await db.Context.AdminActions.AsNoTracking().OrderBy(item => item.Id).LastAsync()).Action);
    }

    [Theory]
    [InlineData("name@gmail")]
    [InlineData("name")]
    [InlineData("name@example..org")]
    [InlineData("na me@example.org")]
    [InlineData("")]
    public void EmailFormatRefusesIncompleteAddresses(string email) => Assert.False(EmailFormat.IsValid(email));

    [Theory]
    [InlineData("name@gmail.com")]
    [InlineData("first.last+tag@med.example.edu.tr")]
    public void EmailFormatAcceptsCompleteAddresses(string email) => Assert.True(EmailFormat.IsValid(email));

    [Theory]
    [InlineData("(1200,3400)", 1200L, 3400L)]
    [InlineData("( 5 , 6 )", 5L, 6L)]
    [InlineData("(0,0)", null, null)]
    [InlineData("garbage", null, null)]
    [InlineData(null, null, null)]
    public void TimingsParseTheBrowserFormat(string? value, long? first, long? drawing) =>
        Assert.Equal((first, drawing), ResponseTimings.Parse(value));

    [Fact]
    public async Task TimeCountsOnlyOnTheAssignedImageAndRepeatedReportsCountOnce()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        var view = Guid.NewGuid();
        var start = DateTime.UtcNow;
        async Task<int?> Seconds(Guid id) => (await db.Context.ImageTimes.AsNoTracking().SingleOrDefaultAsync(item => item.ViewId == id))?.Seconds;

        Assert.True(await db.Times.RecordAsync(db.First.Id, false, 1, view, 20, start));
        Assert.True(await db.Times.RecordAsync(db.First.Id, false, 1, view, 20, start.AddSeconds(1)));
        Assert.Equal(20, await Seconds(view));
        Assert.True(await db.Times.RecordAsync(db.First.Id, false, 1, view, 50, start.AddSeconds(30)));
        // A late report of an older total never lowers it.
        Assert.True(await db.Times.RecordAsync(db.First.Id, false, 1, view, 40, start.AddSeconds(31)));
        Assert.Equal(50, await Seconds(view));
        // A total can't run faster than the clock: 20 s before the first report, 60 s since, and a minute of slack.
        Assert.True(await db.Times.RecordAsync(db.First.Id, false, 1, view, 5000, start.AddSeconds(60)));
        Assert.Equal(140, await Seconds(view));

        // Nobody else can count time on it, or add to this page's row.
        var other = Guid.NewGuid();
        Assert.False(await db.Times.RecordAsync(db.Second.Id, false, 1, other, 30, start.AddSeconds(61)));
        Assert.False(await db.Times.RecordAsync(db.Second.Id, false, 1, view, 300, start.AddSeconds(62)));
        Assert.False(await db.Times.RecordAsync(db.First.Id, false, 2, view, 300, start.AddSeconds(62)));
        Assert.Null(await Seconds(other));
        Assert.Equal(140, await Seconds(view));

        // Once the image is released, the page's last report still counts for a while, but nothing new starts.
        Assert.True((await db.Assignments.ReleaseAsync(1, false, db.First.Id, db.Admin.Id)).Released);
        Assert.True(await db.Times.RecordAsync(db.First.Id, false, 1, view, 150, start.AddMinutes(5)));
        Assert.Equal(150, await Seconds(view));
        Assert.False(await db.Times.RecordAsync(db.First.Id, false, 1, Guid.NewGuid(), 10, start.AddMinutes(5)));
        Assert.False(await db.Times.RecordAsync(db.First.Id, false, 1, view, 200, start.AddMinutes(30)));
        Assert.Equal(150, await Seconds(view));

        // Students count time on the image they hold as students.
        await db.AssignAsync(db.Student, student: true);
        var studentImage = (await db.Context.MedDatas.AsNoTracking().SingleAsync(item => item.LockedByStudentUserId == db.Student.Id)).Id;
        Assert.False(await db.Times.RecordAsync(db.Student.Id, false, studentImage, Guid.NewGuid(), 10, start));
        Assert.True(await db.Times.RecordAsync(db.Student.Id, true, studentImage, Guid.NewGuid(), 10, start));
    }

    [Fact]
    public async Task ParticipantTimeIsTheSumOfMeasuredAndEstimatedTimeOnEachImage()
    {
        await using var db = await AdminDatabase.CreateAsync();
        var now = DateTime.UtcNow;
        await db.AssignAsync(db.First);
        // Image 1: two answers. The first was saved before the page began measuring, so its timing is the estimate
        // (30 s to the first draw plus 90 s of drawing); the second is already inside the measured time.
        var early = Answer("lesion");
        early.Timestamps = "(30000,90000)";
        var later = Answer("margin");
        later.Timestamps = "(40000,50000)";
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, early)).Success);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, later)).Success);
        await db.Context.AnnotatedMedDatas.Where(item => item.ExtractedKeyword == "lesion")
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.CreatedAt, now.AddHours(-2)));
        await db.Context.AnnotatedMedDatas.Where(item => item.ExtractedKeyword == "margin")
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.CreatedAt, now.AddHours(-1)));
        Assert.True(await db.Times.RecordAsync(db.First.Id, false, 1, Guid.NewGuid(), 300, now.AddMinutes(-90)));
        Assert.True(await db.Times.RecordAsync(db.First.Id, false, 1, Guid.NewGuid(), 200, now.AddMinutes(-10)));
        // Image 2: finished before timing began; one term's estimate is capped at 10 minutes.
        db.Context.AnnotatedMedDatas.Add(new AnnotatedMedData
        {
            MedDataId = 2, Email = db.First.Email, ExtractedKeyword = "lesion", PressedButton = "Save and Next Term",
            BoxCoordinates = Coordinates, Timestamps = "(700000,0)", CreatedAt = now.AddDays(-1)
        });
        // Image 3: opened, timed and then skipped. A term answered without drawing has no timing to estimate.
        db.Context.ImageTimes.Add(new ImageTime
        {
            ViewId = Guid.NewGuid(), UserId = db.First.Id, MedDataId = 3, Seconds = 45, StartedAt = now.AddHours(-3), LastAt = now.AddHours(-3)
        });
        db.Context.ImageSkips.Add(new ImageSkip { MedDataId = 3, UserId = db.First.Id, CreatedAt = now.AddHours(-3) });
        db.Context.AnnotatedMedDatas.Add(new AnnotatedMedData
        {
            MedDataId = 3, Email = db.Second.Email, ExtractedKeyword = "lesion", PressedButton = "Not Visible/Abstract",
            Timestamps = "(0,0)", CreatedAt = now.AddHours(-4)
        });
        await db.Context.SaveChangesAsync();

        var time = await db.Queries.GetParticipantTimeAsync(db.First.Id);

        Assert.NotNull(time);
        var rows = time.Images.ToDictionary(row => row.ImageId);
        Assert.Equal(new TimeSpent(500, 120), rows[1].Time);
        Assert.Equal(2, rows[1].Openings);
        Assert.Equal(ImageTimeState.InProgress, rows[1].State);
        Assert.Equal(new TimeSpent(0, 600), rows[2].Time);
        Assert.Equal(0, rows[2].Openings);
        Assert.Equal(ImageTimeState.Complete, rows[2].State);
        Assert.Equal(new TimeSpent(45, 0), rows[3].Time);
        Assert.Equal(ImageTimeState.Skipped, rows[3].State);
        Assert.Equal(new TimeSpent(545, 720), time.Total);
        // The participants list shows the same total, and nothing for people without time.
        var participants = (await db.Queries.GetParticipantsAsync()).ToDictionary(row => row.Person.Id);
        Assert.Equal(time.Total, participants[db.First.Id].Time);
        Assert.Equal(TimeSpent.None, participants[db.Second.Id].Time);
        Assert.Equal(TimeSpent.None, participants[db.Student.Id].Time);
        Assert.Equal(new[] { 1, 3, 2 }, time.Images.Select(row => row.ImageId));
    }

    [Fact]
    public async Task OneOutlineIsSavedForSeveralTickedTermsInOneGo()
    {
        await using var db = await AdminDatabase.CreateAsync();
        db.Context.MedDataKeywords.Add(new MedDataKeyword { MedDataId = 1, Keyword = "mass" });
        await db.Context.SaveChangesAsync();
        await db.AssignAsync(db.First);

        var main = Answer("lesion");
        main.TechnicalProblem = "slow image";
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, main, ["margin", " mass "])).Success);

        var rows = await db.Context.AnnotatedMedDatas.AsNoTracking().Where(row => row.MedDataId == 1).OrderBy(row => row.Id).ToListAsync();
        Assert.Equal(["lesion", "margin", "mass"], rows.Select(row => row.ExtractedKeyword));
        Assert.Null(rows[0].OutlineCopiedFrom);
        Assert.Equal("(1200,3400)", rows[0].Timestamps);
        Assert.Equal("slow image", rows[0].TechnicalProblem);
        foreach (var copy in rows.Skip(1))
        {
            Assert.Equal("lesion", copy.OutlineCopiedFrom);
            Assert.Equal("Save and Next Term", copy.PressedButton);
            Assert.Equal(Coordinates, copy.BoxCoordinates);
            Assert.Equal(rows[0].PixelMask, copy.PixelMask);
            Assert.False(string.IsNullOrEmpty(copy.PixelMask));
            Assert.Equal("(0,0)", copy.Timestamps);
            Assert.Equal("", copy.Comment);
            Assert.Equal("", copy.TechnicalProblem);
            Assert.Equal(db.First.Email, copy.Email);
            Assert.Equal(rows[0].Speciality, copy.Speciality);
        }

        // A retry of the same request changes nothing.
        var retry = Answer("lesion");
        retry.TechnicalProblem = "slow image";
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, retry, ["margin", "mass"])).Success);
        Assert.Equal(3, await db.Context.AnnotatedMedDatas.CountAsync(row => row.MedDataId == 1));

        // The copies carry no timings, so the drawing-time figures count the outline once.
        var answers = (await db.Queries.GetImageAsync(1))!.Answers;
        Assert.Equal([null, "lesion", "lesion"], answers.OrderBy(answer => answer.Id).Select(answer => answer.OutlineCopiedFrom));
        Assert.Equal([1200L], answers.Where(answer => answer.FirstDrawMs != null).Select(answer => answer.FirstDrawMs!.Value));

        var files = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions()));
        var csv = files["specialist_responses.csv"].Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.EndsWith(",OutlineCopiedFrom", csv[0]);
        Assert.Equal(2, csv.Count(line => line.EndsWith(",lesion")));
        Assert.Contains("OutlineCopiedFrom", files["README.txt"]);
    }

    [Fact]
    public async Task SavingSeveralTermsIsAllOrNothing()
    {
        await using var db = await AdminDatabase.CreateAsync();
        db.Context.MedDataKeywords.Add(new MedDataKeyword { MedDataId = 1, Keyword = "mass" });
        await db.Context.SaveChangesAsync();
        await db.AssignAsync(db.First);
        async Task<int> Saved() => await db.Context.AnnotatedMedDatas.CountAsync(row => row.MedDataId == 1);

        // Unknown, repeated or the term itself, or not an outline: refused, nothing saved.
        Assert.False((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"), ["tumour"])).Success);
        Assert.False((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"), ["margin", "margin"])).Success);
        Assert.False((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"), ["lesion"])).Success);
        Assert.False((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"), [" "])).Success);
        var absent = new AnnotatedMedData { MedDataId = 1, ExtractedKeyword = "lesion", PressedButton = "Not Visible/Abstract", Timestamps = "(0,0)" };
        Assert.False((await db.Repository.SaveProfessionalAsync(db.First, absent, ["margin"])).Success);
        Assert.Equal(0, await Saved());

        // A ticked term that already has an answer stops the whole save, and that answer stays as it was.
        var margin = new AnnotatedMedData { MedDataId = 1, ExtractedKeyword = "margin", PressedButton = "Uncertain/Skip", Timestamps = "(0,0)" };
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, margin)).Success);
        var refused = await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"), ["mass", "margin"]);
        Assert.False(refused.Success);
        Assert.True(refused.Conflict);
        Assert.Contains("margin", refused.Message);
        Assert.Equal(1, await Saved());
        Assert.Equal("Uncertain/Skip", (await db.Context.AnnotatedMedDatas.AsNoTracking().SingleAsync()).PressedButton);

        // Another specialist's image can't be written through the list.
        var other = await db.Repository.SaveProfessionalAsync(db.Second, Answer("lesion"), ["mass"]);
        Assert.False(other.Success);
        Assert.Equal(1, await Saved());
    }

    [Fact]
    public async Task AnOutlineTakenFromASavedTermIsRecordedAndKeptThroughChanges()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);

        // "Select from existing": margin starts from lesion's outline.
        var copied = Answer("margin");
        copied.OutlineCopiedFrom = "lesion";
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, copied)).Success);
        AnnotatedMedData Row(string term) => db.Context.AnnotatedMedDatas.AsNoTracking().Single(row => row.MedDataId == 1 && row.ExtractedKeyword == term);
        Assert.Equal("lesion", Row("margin").OutlineCopiedFrom);

        // A source that isn't a term of the image is refused; the term itself as source is ignored.
        var wrong = Answer("margin");
        wrong.OutlineCopiedFrom = "tumour";
        Assert.False((await db.Repository.CorrectProfessionalAsync(db.First, wrong)).Success);
        var self = Answer("lesion");
        self.BoxCoordinates = Coordinates.Replace("[100,80],[10,80]", "[100,90],[10,90]");
        self.OutlineCopiedFrom = "lesion";
        Assert.True((await db.Repository.CorrectProfessionalAsync(db.First, self)).Success);
        Assert.Null(Row("lesion").OutlineCopiedFrom);

        // Redrawn by hand: the source goes, and the replaced version keeps it.
        var redrawn = Answer("margin");
        redrawn.BoxCoordinates = Coordinates.Replace("[10,20],[100,20],[100,80],[10,80]", "[12,22],[100,22],[100,80],[12,80]");
        Assert.True((await db.Repository.CorrectProfessionalAsync(db.First, redrawn)).Success);
        Assert.Null(Row("margin").OutlineCopiedFrom);
        var revision = await db.Context.AnswerRevisions.AsNoTracking().SingleAsync(item => item.ExtractedKeyword == "margin");
        Assert.Equal("lesion", revision.OutlineCopiedFrom);

        // Only an outline can come from another term's outline.
        var absent = new AnnotatedMedData { MedDataId = 1, ExtractedKeyword = "margin", PressedButton = "Not Visible/Abstract", OutlineCopiedFrom = "lesion" };
        Assert.True((await db.Repository.CorrectProfessionalAsync(db.First, absent)).Success);
        Assert.Null(Row("margin").OutlineCopiedFrom);

        var files = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions()));
        Assert.EndsWith(",OutlineCopiedFrom", files["answer_revisions.csv"].Split("\r\n")[0]);
    }

    [Fact]
    public async Task ASavedOutlineOpenToChangeCanBeAppliedToUnansweredTerms()
    {
        await using var db = await AdminDatabase.CreateAsync();
        db.Context.MedDataKeywords.AddRange(new MedDataKeyword { MedDataId = 1, Keyword = "mass" }, new MedDataKeyword { MedDataId = 1, Keyword = "cyst" });
        await db.Context.SaveChangesAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);
        AnnotatedMedData? Row(string term) => db.Context.AnnotatedMedDatas.AsNoTracking().SingleOrDefault(row => row.MedDataId == 1 && row.ExtractedKeyword == term);
        async Task<int> Revisions() => await db.Context.AnswerRevisions.CountAsync();

        // lesion left as it was: mass takes its outline, and lesion gets no new version.
        Assert.True((await db.Repository.CorrectProfessionalAsync(db.First, Answer("lesion"), ["mass"])).Success);
        Assert.Equal("lesion", Row("mass")!.OutlineCopiedFrom);
        Assert.Equal(Coordinates, Row("mass")!.BoxCoordinates);
        Assert.Equal("(0,0)", Row("mass")!.Timestamps);
        Assert.Equal(0, await Revisions());
        // A retry of the same request changes nothing.
        Assert.True((await db.Repository.CorrectProfessionalAsync(db.First, Answer("lesion"), ["mass"])).Success);
        Assert.Equal(2, await db.Context.AnnotatedMedDatas.CountAsync(row => row.MedDataId == 1));

        // lesion redrawn and applied to cyst: both take the new outline in one go, and lesion's old version is kept.
        var redrawn = Answer("lesion");
        redrawn.BoxCoordinates = Coordinates.Replace("[100,80],[10,80]", "[100,90],[10,90]");
        Assert.True((await db.Repository.CorrectProfessionalAsync(db.First, redrawn, ["cyst"])).Success);
        Assert.Equal(redrawn.BoxCoordinates, Row("lesion")!.BoxCoordinates);
        Assert.Equal(redrawn.BoxCoordinates, Row("cyst")!.BoxCoordinates);
        Assert.Equal("lesion", Row("cyst")!.OutlineCopiedFrom);
        Assert.Equal(1, await Revisions());

        // A term that already has an answer stops the whole change, and lesion stays as it was.
        var again = Answer("lesion");
        again.BoxCoordinates = Coordinates;
        var refused = await db.Repository.CorrectProfessionalAsync(db.First, again, ["margin", "mass"]);
        Assert.False(refused.Success);
        Assert.True(refused.Conflict);
        Assert.Contains("mass", refused.Message);
        Assert.Equal(redrawn.BoxCoordinates, Row("lesion")!.BoxCoordinates);
        Assert.Null(Row("margin"));
        Assert.Equal(1, await Revisions());

        // Only an outline goes to other terms, never to the term itself.
        var absent = new AnnotatedMedData { MedDataId = 1, ExtractedKeyword = "lesion", PressedButton = "Not Visible/Abstract" };
        Assert.False((await db.Repository.CorrectProfessionalAsync(db.First, absent, ["margin"])).Success);
        Assert.False((await db.Repository.CorrectProfessionalAsync(db.First, Answer("lesion"), ["lesion"])).Success);
        Assert.False((await db.Repository.CorrectProfessionalAsync(db.First, Answer("lesion"), ["tumour"])).Success);
        Assert.Null(Row("margin"));

        // Another specialist can't write to this image through the list.
        Assert.False((await db.Repository.CorrectProfessionalAsync(db.Second, Answer("lesion"), ["margin"])).Success);
        Assert.Null(Row("margin"));
    }

    private static AnnotatedMedData Answer(string keyword, string? comment = null, int imageId = 1) => new()
    {
        MedDataId = imageId, ExtractedKeyword = keyword, PressedButton = "Save and Next Term", BoxCoordinates = Coordinates,
        Timestamps = "(1200,3400)", Comment = comment
    };

    private static async Task<Dictionary<string, string>> ReadArchiveAsync(Stream stream)
    {
        await using (stream)
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            var files = new Dictionary<string, string>();
            foreach (var entry in zip.Entries)
            {
                using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                files[entry.FullName] = await reader.ReadToEndAsync();
            }
            return files;
        }
    }

    private async Task<int> FinishImageAsync(AdminDatabase db, User user, int imageId, params string[] terms)
    {
        foreach (var term in terms)
            Assert.True((await db.Repository.SaveProfessionalAsync(user, Answer(term, imageId: imageId))).Success);
        Assert.True((await db.Repository.SaveMetadataChecksAsync(user, imageId, [
            new MetadataAnswer(MetadataCheck.Modality, MetadataCheck.Correct, null, false),
            new MetadataAnswer(MetadataCheck.Speciality, MetadataCheck.Corrected, "Rheumatology", true),
            new MetadataAnswer(MetadataCheck.BodyRegion, MetadataCheck.CannotTell, null, false)])).Success);
        Assert.True((await db.Repository.CompleteProfessionalAsync(imageId, user)).Success);
        return imageId;
    }

    [Fact]
    public async Task SkippingOpensTheImageForOthersAndMovesTheSpecialistToTheNextOne()
    {
        await using var db = await AdminDatabase.CreateAsync();
        var (first, _) = await db.AssignAsync(db.First);
        Assert.Equal(1, first!.Id);

        Assert.True((await db.Repository.SkipImageAsync(1, db.First)).Success);

        var image = await db.Context.MedDatas.AsNoTracking().SingleAsync(item => item.Id == 1);
        Assert.Null(image.LockedByUserId);
        Assert.False(image.IsAnnotated);
        Assert.Equal(2, (await db.AssignAsync(db.First)).MedData!.Id);
        Assert.Equal(1, (await db.AssignAsync(db.Second)).MedData!.Id);
    }

    [Fact]
    public async Task ASkippedImageIsNeverOfferedToThatSpecialistAgain()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SkipImageAsync(1, db.First)).Success);
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SkipImageAsync(2, db.First)).Success);

        Assert.Null((await db.AssignAsync(db.First)).MedData);
        var filters = ImageSelectionFilters.Parse("cardiology", "chest", "ct");
        Assert.Equal(0, await db.Repository.CountAvailableAsync(filters, false, db.First.Id));
        Assert.Equal(2, await db.Repository.CountAvailableAsync(filters, false, db.Second.Id));
    }

    [Fact]
    public async Task ASkippedImageStartsFreshAndTheNextSpecialistsSetIsTheOnlyOne()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion", "my comment"))).Success);
        Assert.True((await db.Repository.SaveMetadataChecksAsync(db.First, 1, [new MetadataAnswer(MetadataCheck.Modality, MetadataCheck.Correct, null, false)])).Success);
        Assert.True((await db.Repository.SaveCustomAnnotationAsync(db.First, 1, "my finding", Coordinates)).Result.Success);

        Assert.True((await db.Repository.SkipImageAsync(1, db.First)).Success);

        Assert.Empty(db.Context.AnnotatedMedDatas);
        Assert.Empty(db.Context.CustomAnnotations);
        Assert.Empty(db.Context.MetadataChecks);
        var skip = await db.Context.ImageSkips.AsNoTracking().SingleAsync();
        // Nothing is destroyed, and the copy carries no names, so exports can include it under every identity setting.
        Assert.Contains("my comment", skip.DiscardedWork);
        Assert.Contains("my finding", skip.DiscardedWork);
        Assert.DoesNotContain(db.First.Email!, skip.DiscardedWork);
        Assert.DoesNotContain("\"revisions\"", skip.DiscardedWork);

        Assert.Equal(1, (await db.AssignAsync(db.Second)).MedData!.Id);
        await FinishImageAsync(db, db.Second, 1, "lesion", "margin");
        Assert.Equal([db.Second.Email], await db.Context.AnnotatedMedDatas.Select(item => item.Email).Distinct().ToListAsync());
    }

    [Fact]
    public async Task AChangedAnswerShowsItsEarlierVersionOnTheImagePageInTheExportAndInASkipCopy()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion", "first note"))).Success);
        Assert.True((await db.Repository.CorrectProfessionalAsync(db.First, new AnnotatedMedData
            { MedDataId = 1, ExtractedKeyword = "lesion", PressedButton = "Not Visible/Abstract", BoxCoordinates = "", Comment = "not there" })).Success);

        var answer = Assert.Single((await db.Queries.GetImageAsync(1))!.Answers);
        Assert.Equal(("Not Visible/Abstract", "not there"), (answer.Button, answer.Comment));
        var earlier = Assert.Single(answer.Earlier);
        Assert.Equal(("Save and Next Term", true, "first note"), (earlier.Button, earlier.HadShapes, earlier.Comment));

        var files = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions()));
        var rows = files["answer_revisions.csv"].Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, rows.Length);
        Assert.StartsWith("RevisionId,ResponseId,ImageId,Term,Response,Coordinates,Comment,SavedAtUtc,ReplacedAtUtc,AnnotatorCode", rows[0]);
        Assert.Contains("lesion,Save and Next Term,", rows[1]);
        Assert.Contains("first note", rows[1]);
        Assert.Contains("SPEC-001", rows[1]);
        Assert.Contains("answer_revisions", files["README.txt"]);

        Assert.True((await db.Repository.SkipImageAsync(1, db.First)).Success);
        Assert.Empty(db.Context.AnswerRevisions);
        var skip = await db.Context.ImageSkips.AsNoTracking().SingleAsync();
        using var copy = JsonDocument.Parse(skip.DiscardedWork!);
        Assert.Equal("not there", copy.RootElement.GetProperty("answers")[0].GetProperty("Comment").GetString());
        Assert.Equal("first note", copy.RootElement.GetProperty("revisions")[0].GetProperty("Comment").GetString());
    }

    [Fact]
    public async Task ACommentOnTheWholeImageShowsOnTheImagePageInTheExportAndInASkipCopy()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);
        Assert.True((await db.Repository.SaveImageCommentAsync(db.First, 1, "Poor image quality overall")).Success);

        var comment = Assert.Single((await db.Queries.GetImageAsync(1))!.ImageComments);
        Assert.Equal(("Poor image quality overall", db.First.Id), (comment.Text, comment.AnnotatorId));
        var files = await ReadArchiveAsync(await db.Export.CreateArchiveAsync(new ExportOptions()));
        var rows = files["image_comments.csv"].Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, rows.Length);
        Assert.StartsWith("CommentId,ImageId,Comment,SavedAtUtc,UpdatedAtUtc,AnnotatorCode", rows[0]);
        Assert.Contains("Poor image quality overall", rows[1]);
        Assert.Contains("SPEC-001", rows[1]);
        Assert.Contains("image_comments", files["README.txt"]);

        Assert.True((await db.Repository.SkipImageAsync(1, db.First)).Success);
        Assert.Empty(db.Context.ImageComments);
        using var copy = JsonDocument.Parse((await db.Context.ImageSkips.AsNoTracking().SingleAsync()).DiscardedWork!);
        Assert.Equal("Poor image quality overall", copy.RootElement.GetProperty("imageComment").GetProperty("Text").GetString());
    }

    [Fact]
    public async Task RepeatedSkipIsHarmlessAndOnlyTheHolderCanSkip()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);

        var notHolder = await db.Repository.SkipImageAsync(1, db.Second);
        Assert.False(notHolder.Success);
        Assert.True(notHolder.Conflict);
        Assert.Equal(db.First.Id, (await db.Context.MedDatas.AsNoTracking().SingleAsync(item => item.Id == 1)).LockedByUserId);

        Assert.True((await db.Repository.SkipImageAsync(1, db.First)).Success);
        Assert.True((await db.Repository.SkipImageAsync(1, db.First)).Success); // A retry after a lost answer.
        Assert.Single(db.Context.ImageSkips);
    }

    [Fact]
    public async Task ACompletedImageCannotBeSkipped()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        await FinishImageAsync(db, db.First, 1, "lesion", "margin");

        var result = await db.Repository.SkipImageAsync(1, db.First);

        Assert.False(result.Success);
        Assert.Equal(2, await db.Context.AnnotatedMedDatas.CountAsync());
    }

    [Fact]
    public async Task EveryDrawnAnnotationIsStoredAsAPixelMaskToo()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        await db.AssignAsync(db.Student, true);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, new AnnotatedMedData
        {
            MedDataId = 1, ExtractedKeyword = "margin", PressedButton = "Not Visible/Abstract", Timestamps = "(0,0)"
        })).Success);
        Assert.True((await db.Repository.SaveCustomAnnotationAsync(db.First, 1, "finding", Coordinates)).Result.Success);
        Assert.True((await db.Repository.SaveStudentAsync(db.Student, [new AnnotatedByStudentsMedData { MedDataId = 1, Coordinates = Coordinates, TextualAnnotation = "group" }])).Success);

        var answers = await db.Context.AnnotatedMedDatas.AsNoTracking().OrderBy(item => item.Id).ToListAsync();
        Assert.Equal(90 * 60, AnnotationMask.Parse(answers[0].PixelMask!).Pixels);
        Assert.Equal(Coordinates, answers[0].BoxCoordinates); // The coordinates stay as they were.
        Assert.Null(answers[1].PixelMask);                    // Nothing was drawn for Not Visible.
        Assert.Equal(answers[0].PixelMask, (await db.Context.CustomAnnotations.AsNoTracking().SingleAsync()).PixelMask);
        Assert.Equal(answers[0].PixelMask, (await db.Context.AnnotatedByStudentsMedDatas.AsNoTracking().SingleAsync()).PixelMask);
    }

    [Fact]
    public async Task BackfillGivesOlderAnnotationsMasksAndLeavesTheRestAlone()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);
        var saved = await db.Context.AnnotatedMedDatas.SingleAsync();
        saved.PixelMask = null;
        db.Context.AnnotatedMedDatas.Add(new AnnotatedMedData { MedDataId = 1, ExtractedKeyword = "old", BoxCoordinates = "[[1,2],[3,4]]" });
        await db.Context.SaveChangesAsync();

        Assert.Equal(1, await MaskBackfill.RunAsync(db.Context));
        Assert.Equal(0, await MaskBackfill.RunAsync(db.Context));

        Assert.Equal(90 * 60, AnnotationMask.Parse(saved.PixelMask!).Pixels);
        Assert.Null((await db.Context.AnnotatedMedDatas.SingleAsync(item => item.ExtractedKeyword == "old")).PixelMask);
    }

    [Fact]
    public async Task MaskArchiveHoldsOnePngPerAnnotationAndAnIndex()
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveProfessionalAsync(db.First, Answer("lesion"))).Success);
        Assert.True((await db.Repository.SaveCustomAnnotationAsync(db.First, 1, "finding", Coordinates)).Result.Success);

        await using var archive = await db.Export.CreateMasksArchiveAsync(IdentityMode.Pseudonymous);
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read);

        Assert.Equal(["README.txt", "masks/1_custom_1.png", "masks/1_term_1.png", "pixel_masks.csv"], zip.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal));
        using var index = new StreamReader(zip.GetEntry("pixel_masks.csv")!.Open());
        var text = await index.ReadToEndAsync();
        Assert.Contains("masks/1_term_1.png,1,term,1,lesion,1000,500,5400", text);
        Assert.DoesNotContain(db.First.Email!, text);
        using var png = zip.GetEntry("masks/1_term_1.png")!.Open();
        var signature = new byte[4];
        await png.ReadExactlyAsync(signature);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], signature);
    }

    [Fact]
    public async Task FullDataShowsOneRowPerCaseWithEverythingKnownAndCollected()
    {
        await using var db = await AdminDatabase.CreateAsync();
        var seed = await db.Context.MedDatas.SingleAsync(item => item.Id == 1);
        (seed.ImageDescription, seed.Diagnosis, seed.SourceLicense) = ("Lesion with a clear margin.", "Melanoma", "CC BY 4.0");
        await db.Context.SaveChangesAsync();
        await db.AssignAsync(db.First);
        Assert.True((await db.Repository.SaveCustomAnnotationAsync(db.First, 1, "finding", Coordinates)).Result.Success);
        await FinishImageAsync(db, db.First, 1, "lesion", "margin");
        await db.AssignAsync(db.Student, true);
        Assert.True((await db.Repository.SaveStudentAsync(db.Student, [new AnnotatedByStudentsMedData { MedDataId = 1, Coordinates = Coordinates, TextualAnnotation = "group" }])).Success);
        await db.AssignAsync(db.Second);
        Assert.True((await db.Repository.SkipImageAsync(2, db.Second)).Success);

        var page = await db.Queries.GetFullDataAsync(new FullDataQuery());

        Assert.Equal([1, 2], page.Items.Select(item => item.Image.Id));
        var full = page.Items[0];
        Assert.Equal("Lesion with a clear margin.", full.Image.ImageDescription);
        Assert.Equal(["lesion", "margin"], full.Terms);
        Assert.Equal(db.First.Id, full.Specialist!.Id);
        Assert.Equal(2, full.Answers.Count);
        Assert.All(full.Answers, answer => Assert.Equal(90 * 60, answer.MaskPixels));
        Assert.Equal("ct", full.Check(MetadataCheck.Modality)!.Submitted);
        Assert.Equal("Rheumatology", full.Check(MetadataCheck.Speciality)!.Submitted);
        Assert.True(full.Check(MetadataCheck.Speciality)!.IsNewValue);
        Assert.Null(full.Check(MetadataCheck.BodyRegion)!.Submitted);
        Assert.Equal("finding", Assert.Single(full.Customs).Term);
        Assert.Equal("group", Assert.Single(full.Groups).Label);
        Assert.Equal(db.Student.Id, full.Student!.Id);
        Assert.NotNull(full.FirstSavedAt);
        Assert.Equal(db.Second.Id, Assert.Single(page.Items[1].Skips).Annotator!.Id);

        Assert.Equal([1], (await db.Queries.GetFullDataAsync(new FullDataQuery { Status = FullDataQuery.Complete })).Items.Select(item => item.Image.Id));
        Assert.Equal([2], (await db.Queries.GetFullDataAsync(new FullDataQuery { Status = FullDataQuery.InProgress })).Items.Select(item => item.Image.Id));
        Assert.Equal([2], (await db.Queries.GetFullDataAsync(new FullDataQuery { ImageId = 2 })).Items.Select(item => item.Image.Id));
    }

    [Theory]
    [InlineData(IdentityMode.Pseudonymous, false)]
    [InlineData(IdentityMode.None, false)]
    [InlineData(IdentityMode.Full, true)]
    public async Task FullDataDownloadHoldsEachLabelSeparatelyAndRespectsIdentity(IdentityMode identity, bool showsEmail)
    {
        await using var db = await AdminDatabase.CreateAsync();
        await db.AssignAsync(db.First);
        await FinishImageAsync(db, db.First, 1, "lesion", "margin");

        await using var stream = await db.Export.CreateFullDataAsync(new FullDataQuery(), identity, ExportFormat.Csv);
        using var reader = new StreamReader(stream);
        var text = await reader.ReadToEndAsync();

        var header = text.Split("\r\n")[0];
        foreach (var column in new[] { "ImageDescription", "Terms", "OriginalModality", "ModalityVerdict", "ModalitySubmitted", "SpecialityVerdict", "SpecialitySubmitted",
                     "BodyRegionVerdict", "BodyRegionSubmitted", "TermAnswers", "CustomAnnotations", "StudentGroups", "FirstSaveAtUtc", "TotalMsDrawingToSave", "ProblemReports", "Skips" })
            Assert.Contains(column, header);
        Assert.Contains("Rheumatology", text);
        Assert.Contains("rectangle", text);
        Assert.Equal(showsEmail, text.Contains(db.First.Email!));
        Assert.Equal(identity != IdentityMode.None, text.Contains("SPEC-001"));
    }

    private sealed class AdminDatabase : IAsyncDisposable
    {
        private readonly SqliteConnection connection;
        public MedDataDbContext Context { get; }
        public MedDataRepository Repository { get; }
        public AdminQueryService Queries { get; }
        public AssignmentAdminService Assignments { get; }
        public ResultsExportService Export { get; }
        public ImageTimeLog Times { get; }
        public User First { get; } = Person("first", "specialist", "cardiology");
        public User Second { get; } = Person("second", "specialist", "cardiology");
        public User Student { get; } = Person("student", "medical student", "cardiology");
        public User Admin { get; } = new() { Id = "admin", Email = "admin@example.test", UserName = "admin@example.test" };

        private AdminDatabase(SqliteConnection connection)
        {
            this.connection = connection;
            Context = new MedDataDbContext(new DbContextOptionsBuilder<MedDataDbContext>().UseSqlite(connection).Options);
            Repository = new MedDataRepository(Context);
            Queries = new AdminQueryService(Context, new MemoryCache(new MemoryCacheOptions()), Options.Create(new AdminOptions()));
            Assignments = new AssignmentAdminService(Context);
            Export = new ResultsExportService(Context);
            Times = new ImageTimeLog(Context);
        }

        public static async Task<AdminDatabase> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var db = new AdminDatabase(connection);
            await db.Context.Database.EnsureCreatedAsync();
            var roles = new[] { "Professional", "Medical_Student", "Admin" }
                .Select(name => new IdentityRole(name) { Id = name, NormalizedName = name.ToUpperInvariant() }).ToList();
            db.Context.Roles.AddRange(roles);
            var created = DateTime.UtcNow.AddDays(-1);
            foreach (var (user, role) in new[] { (db.First, "Professional"), (db.Second, "Professional"), (db.Student, "Medical_Student"), (db.Admin, "Admin") })
            {
                user.CreatedAt = created = created.AddMinutes(1);
                db.Context.Users.Add(user);
                db.Context.UserRoles.Add(new IdentityUserRole<string> { UserId = user.Id, RoleId = role });
            }
            for (var id = 1; id <= 3; id++)
            {
                db.Context.MedDatas.Add(new()
                {
                    Id = id, ImageUrl = $"https://images.example.test/{id}.png", Pmcid = $"PMC{id}",
                    Speciality = id <= 2 ? "Cardiology" : "dermatology", BodyRegion = "chest", Modality = "ct"
                });
            }
            db.Context.MedDataKeywords.AddRange(
                new MedDataKeyword { MedDataId = 1, Keyword = "lesion" }, new MedDataKeyword { MedDataId = 1, Keyword = "margin" },
                new MedDataKeyword { MedDataId = 2, Keyword = "lesion" });
            await db.Context.SaveChangesAsync();
            return db;
        }

        public Task<(MedData? MedData, string Counter)> AssignAsync(User user, bool student = false) =>
            Repository.GetNthMedDataBySpecialityAndPositionAsync(user.Speciality,
                student ? "medical student" : "professional", user.BodyRegion, user.ImageModality, user.Id);

        // Participants who already work in the study: approved.
        private static User Person(string id, string position, string speciality) => new()
        {
            Id = id, Email = id + "@example.test", UserName = id + "@example.test", FullName = id, Position = position,
            Speciality = speciality, BodyRegion = "chest", ImageModality = "ct", AccessStatus = ParticipantAccess.Approved
        };

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
