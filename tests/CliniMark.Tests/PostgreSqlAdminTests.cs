using System.IO.Compression;
using CliniMark.Core.Models;
using CliniMark.Infrastructure.Data;
using CliniMark.Infrastructure.Repositories;
using CliniMark.Infrastructure.Services;
using CliniMark.Infrastructure.Services.Admin;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CliniMark.Tests;

public sealed class PostgreSqlAdminTests
{
    private const string Coordinates = """
        {"version":1,"coordinateSystem":"image-pixels","imageWidth":1000,"imageHeight":500,"annotations":[{"type":"rectangle","points":[[10,20],[100,20],[100,80],[10,80]]}]}
        """;

    [PostgreSqlFact]
    [Trait("Category", "PostgreSQL")]
    public async Task AdminQueriesReleasesSweepAndExportsRunOnPostgreSql()
    {
        var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CLINIMARK_TEST_POSTGRES_CONNECTION")!);
        Assert.StartsWith("clinimark_audit_", builder.Database);
        Assert.Contains(builder.Host, new[] { "localhost", "127.0.0.1", "::1" });
        var schema = "audit_admin_" + Guid.NewGuid().ToString("N");
        await using var setup = new NpgsqlConnection(builder.ConnectionString);
        await setup.OpenAsync();
        await using (var command = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", setup)) await command.ExecuteNonQueryAsync();
        builder.SearchPath = schema;
        var options = new DbContextOptionsBuilder<MedDataDbContext>().UseNpgsql(builder.ConnectionString).Options;
        try
        {
            var specialist = Person("spec", "specialist");
            var student = Person("stud", "medical student");
            await using (var seed = new MedDataDbContext(options))
            {
                await seed.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
                seed.Roles.AddRange(new IdentityRole("Professional") { Id = "p" }, new IdentityRole("Medical_Student") { Id = "s" });
                seed.Users.AddRange(specialist, student);
                seed.UserRoles.AddRange(new IdentityUserRole<string> { UserId = specialist.Id, RoleId = "p" },
                    new IdentityUserRole<string> { UserId = student.Id, RoleId = "s" });
                for (var id = 1; id <= 3; id++)
                    seed.MedDatas.Add(new() { Id = id, ImageUrl = $"https://example.test/{id}.png", Speciality = " Cardiology ", BodyRegion = "thorax", Modality = "ct" });
                seed.MedDataKeywords.AddRange(new MedDataKeyword { MedDataId = 1, Keyword = "lesion" }, new MedDataKeyword { MedDataId = 1, Keyword = "margin" },
                    new MedDataKeyword { MedDataId = 2, Keyword = "lesion" });
                await seed.SaveChangesAsync();
            }

            await using var context = new MedDataDbContext(options);
            var repository = new MedDataRepository(context);
            await repository.GetNthMedDataBySpecialityAndPositionAsync(specialist.Speciality, "professional", specialist.BodyRegion, specialist.ImageModality, specialist.Id);
            await repository.GetNthMedDataBySpecialityAndPositionAsync(student.Speciality, "medical student", student.BodyRegion, student.ImageModality, student.Id);
            Assert.True((await repository.SaveProfessionalAsync(specialist, new AnnotatedMedData
            {
                MedDataId = 1, ExtractedKeyword = "lesion", PressedButton = "Save and Next Term", BoxCoordinates = Coordinates, Timestamps = "(900,2100)"
            })).Success);

            var queries = new AdminQueryService(context, new MemoryCache(new MemoryCacheOptions()), Options.Create(new AdminOptions()));
            var overview = await queries.GetOverviewAsync();
            Assert.Equal(3, overview.TotalImages);
            Assert.Equal(1, overview.PartialLocks);
            Assert.Equal((1, 1), (overview.ActiveNow, overview.ActiveStudents));
            Assert.Equal(2, (await queries.GetLocksAsync()).Count);
            Assert.Equal(3, (await queries.GetImagesAsync(new ImageQuery { Speciality = ["cardiology"] })).Total);
            Assert.Single((await queries.GetImagesAsync(new ImageQuery { SpecialistStatus = ["partial"] })).Items);
            Assert.Single((await queries.GetImagesAsync(new ImageQuery { Search = "marg" })).Items);
            Assert.Equal(2, (await queries.GetParticipantsAsync()).Count);
            Assert.NotNull(await queries.GetParticipantAsync(specialist.Id));

            // Time on images: repeated and racing reports from the same page count once, and only the image's holder counts.
            var times = new ImageTimeLog(context);
            var view = Guid.NewGuid();
            var reported = DateTime.UtcNow.AddMinutes(1);
            Assert.True(await times.RecordAsync(specialist.Id, false, 1, view, 30, reported));
            Assert.True(await times.RecordAsync(specialist.Id, false, 1, view, 30, reported));
            Assert.True(await times.RecordAsync(specialist.Id, false, 1, view, 60, reported.AddSeconds(30)));
            Assert.False(await times.RecordAsync(student.Id, false, 1, Guid.NewGuid(), 60, reported));
            var raced = Guid.NewGuid();
            Assert.All(await Task.WhenAll(Enumerable.Range(0, 4).Select(async extra =>
            {
                await using var racing = new MedDataDbContext(options);
                return await new ImageTimeLog(racing).RecordAsync(specialist.Id, false, 1, raced, 10 + extra, reported);
            })), Assert.True);
            Assert.Equal(13, (await context.ImageTimes.AsNoTracking().SingleAsync(item => item.ViewId == raced)).Seconds);
            // The answer saved before the page began measuring adds its saved timing (0.9 s + 2.1 s) as an estimate.
            var time = await queries.GetParticipantTimeAsync(specialist.Id);
            var imageTime = Assert.Single(time!.Images);
            Assert.Equal(new TimeSpent(73, 3), imageTime.Time);
            Assert.Equal(2, imageTime.Openings);
            Assert.Equal(ImageTimeState.InProgress, imageTime.State);
            Assert.Equal(time.Total, (await queries.GetParticipantsAsync()).Single(row => row.Person.Id == specialist.Id).Time);
            Assert.NotNull(await queries.GetImageAsync(1));
            Assert.Single((await queries.GetResponsesAsync(new ResponseQuery
            {
                Completeness = Completeness.IncompleteOnly, From = DateTime.Today.AddDays(-1), To = DateTime.Today, Speciality = "cardiology"
            })).Items);
            Assert.Empty((await queries.GetResponsesAsync(new ResponseQuery { Completeness = Completeness.CompleteOnly })).Items);
            Assert.Equal(["cardiology"], (await queries.GetCategoryOptionsAsync()).Specialities);

            var assignments = new AssignmentAdminService(context);
            Assert.Equal(0, await assignments.ReleaseIdleEmptyLocksAsync(TimeSpan.FromHours(12), DateTime.UtcNow));
            Assert.Equal(1, await assignments.ReleaseIdleEmptyLocksAsync(TimeSpan.FromHours(12), DateTime.UtcNow.AddHours(13)));
            var released = await assignments.ReleaseManyAsync([(1, false, specialist.Id)], "admin");
            Assert.Equal(1, released[0].KeptResponses);
            Assert.Equal(2, (await queries.GetActionsAsync(1)).Total);

            var export = new ResultsExportService(context);
            await using var archive = await export.CreateArchiveAsync(new ExportOptions { Identity = IdentityMode.Full });
            using var zip = new ZipArchive(archive, ZipArchiveMode.Read);
            Assert.Equal(14, zip.Entries.Count); // Includes custom_annotations, metadata_checks, problem_reports, image_skips, answer_revisions, image_comments, pixel_masks and full_data.
            await using var csv = await export.CreateResponsesCsvAsync(new ResponseQuery { AnnotatorId = specialist.Id }, IdentityMode.None);
            Assert.True(csv.Length > 0);
            Assert.NotEmpty((await queries.GetFullDataAsync(new FullDataQuery())).Items);
            await using var full = await export.CreateFullDataAsync(new FullDataQuery(), IdentityMode.Pseudonymous, ExportFormat.Json);
            Assert.True(full.Length > 0);
            await using var masks = await export.CreateMasksArchiveAsync(IdentityMode.Pseudonymous);
            Assert.True(masks.Length > 0);
        }
        finally
        {
            // Delete only this test's newly created GUID schema in the explicitly isolated test database.
            await using var cleanup = new NpgsqlCommand($"DROP SCHEMA \"{schema}\" CASCADE", setup);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    // The 2026-12-25 tools on PostgreSQL: several values per filter, the image count, the analysis, a participant's
    // images by category, the order of their images, and removing a participant with their work moved to another.
    [PostgreSqlFact]
    [Trait("Category", "PostgreSQL")]
    public async Task AnalysisImageOrderAndRemovalRunOnPostgreSql()
    {
        var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CLINIMARK_TEST_POSTGRES_CONNECTION")!);
        Assert.StartsWith("clinimark_audit_", builder.Database);
        Assert.Contains(builder.Host, new[] { "localhost", "127.0.0.1", "::1" });
        var schema = "audit_analysis_" + Guid.NewGuid().ToString("N");
        await using var setup = new NpgsqlConnection(builder.ConnectionString);
        await setup.OpenAsync();
        await using (var command = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", setup)) await command.ExecuteNonQueryAsync();
        builder.SearchPath = schema;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddDbContext<MedDataDbContext>(options => options.UseNpgsql(builder.ConnectionString));
        services.AddIdentity<User, IdentityRole>().AddEntityFrameworkStores<MedDataDbContext>().AddDefaultTokenProviders();
        await using var provider = services.BuildServiceProvider();
        try
        {
            using var scope = provider.CreateScope();
            T Get<T>() where T : notnull => scope.ServiceProvider.GetRequiredService<T>();
            var context = Get<MedDataDbContext>();
            await context.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
            var users = Get<UserManager<User>>();
            foreach (var role in new[] { "Professional", "Medical_Student" }) await Get<RoleManager<IdentityRole>>().CreateAsync(new IdentityRole(role));
            var first = Person("first", "specialist");
            var second = Person("second", "specialist");
            first.ImageModality = "ct,mri";
            first.Speciality = "cardiology,neurology";
            first.BodyRegion = "";
            second.CreatedAt = first.CreatedAt!.Value.AddMinutes(1);
            foreach (var user in new[] { first, second })
            {
                user.AccessStatus = ParticipantAccess.Approved;
                Assert.True((await users.CreateAsync(user, "PersonalPassword1!")).Succeeded);
                await users.AddToRoleAsync(user, "Professional");
            }
            var labels = new[] { ("CT", "Cardiology", "Thorax"), ("CT", " cardiology ", "thorax"), ("MRI", "Neurology", "Brain"), ("MRI", "Neurology", "Brain"), ("X-ray", "Orthopedics", "Spine") };
            for (var id = 1; id <= labels.Length; id++)
            {
                context.MedDatas.Add(new() { Id = id, ImageUrl = $"https://example.test/{id}.png", Modality = labels[id - 1].Item1, Speciality = labels[id - 1].Item2, BodyRegion = labels[id - 1].Item3 });
                context.MedDataKeywords.Add(new MedDataKeyword { MedDataId = id, Keyword = "finding" });
            }
            await context.SaveChangesAsync();

            var queries = new AdminQueryService(context, new MemoryCache(new MemoryCacheOptions()), Options.Create(new AdminOptions()));
            Assert.Equal(4, (await queries.GetImagesAsync(new ImageQuery { Modality = ["ct", "MRI"], SpecialistStatus = ["open", "done"] })).Total);
            Assert.Equal(new ImageSummary(5, 0, 0, 0), await queries.GetImageSummaryAsync(new ImageQuery()));

            // First's order puts brain MRIs first, although the CT images have lower ids.
            var participants = new ParticipantAdminService(context, users);
            Assert.True((await participants.AddPriorityAsync(first.Id, ["mri"], ["neurology", "orthopedics"], ["brain"], 1, "admin")).Released);
            var repository = new MedDataRepository(context);
            var (given, _) = await repository.GetNthMedDataBySpecialityAndPositionAsync(first.Speciality, "professional", first.BodyRegion, first.ImageModality, first.Id);
            Assert.Equal(3, given!.Id);
            Assert.True((await repository.SaveProfessionalAsync(first, new AnnotatedMedData
            {
                MedDataId = 3, ExtractedKeyword = "finding", PressedButton = "Save and Next Term", BoxCoordinates = Coordinates, Timestamps = "(900,2100)"
            })).Success);

            var analysis = await queries.GetAnalysisAsync(new AnalysisQuery { Goal = 2 });
            Assert.Equal((3, 5), (analysis.Combinations, analysis.ImagesNeeded));
            // Nothing is complete yet: the two combinations needing two images come first, the one with more open images ahead.
            Assert.Equal(["cardiology", "neurology", "orthopedics"], analysis.Gaps.Select(gap => gap.Speciality));
            var (terms, termSummary) = await queries.GetTermsAsync(new TermQuery { Modality = ["ct", "mri"] });
            Assert.Equal(new TermSummary(1, 1, 0, 4, 1, 1, 0, 0), termSummary);
            Assert.Equal([3], (await queries.GetImagesAsync(new ImageQuery { Term = "Finding ", Answer = [Answers.Outlined] })).Items.Select(row => row.Id));
            Assert.Equal(new ImageListSteps(2, 2, 1, null, 1), await queries.GetImageListStepsAsync(new ImageQuery { Speciality = ["cardiology"] }, 2));
            Assert.Equal((4, 1, 1), (terms.Items.Single().Images, terms.Items.Single().AnsweredImages, terms.Items.Single().Outlined));
            var detail = (await queries.GetParticipantAsync(first.Id))!;
            var breakdown = await queries.GetParticipantBreakdownAsync(detail, null, null, null);
            // Every term of image 3 is answered, so it counts as completed by them and no longer as waiting.
            Assert.Equal((2, 1, 3), (breakdown.Rows.Count, breakdown.DoneByThem, breakdown.RemainingForThem));
            // Image 3 completes the step's count of one, counted on PostgreSQL exactly as the claim counts it.
            var step = Assert.Single(await queries.GetPrioritiesAsync(detail.Row.Person));
            Assert.Equal(((int?)1, 1, true, false), (step.Count, step.Done, step.Reached, step.Current));

            // Removing first moves their answer and their unfinished image to second.
            Assert.True((await participants.RemoveAsync(first.Id, second.Id, "admin")).Released);
            context.ChangeTracker.Clear();
            Assert.Equal(second.Email, (await context.AnnotatedMedDatas.SingleAsync()).Email);
            Assert.Equal(second.Id, (await context.MedDatas.SingleAsync(image => image.Id == 3)).LockedByUserId);
            Assert.Equal(["second"], (await queries.GetParticipantsAsync()).Select(row => row.Person.Id));
            Assert.Empty(await context.ParticipantPriorities.ToListAsync());
        }
        finally
        {
            // Delete only this test's newly created GUID schema in the explicitly isolated test database.
            await using var cleanup = new NpgsqlCommand($"DROP SCHEMA \"{schema}\" CASCADE", setup);
            await cleanup.ExecuteNonQueryAsync();
        }
    }

    private static User Person(string id, string position) => new()
    {
        Id = id, Email = $"{id}@example.test", UserName = $"{id}@example.test", FullName = id, Position = position,
        Speciality = "cardiology", BodyRegion = "thorax", ImageModality = "ct", CreatedAt = DateTime.UtcNow
    };
}
