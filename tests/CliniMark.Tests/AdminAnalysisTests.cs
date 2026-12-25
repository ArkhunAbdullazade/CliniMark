using CliniMark.Core.Models;
using CliniMark.Infrastructure.Data;
using CliniMark.Infrastructure.Repositories;
using CliniMark.Infrastructure.Services.Admin;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CliniMark.Tests;

/// <summary>
/// The admin tools added on 2026-12-25: several values per filter on the Images page with the count at the top, the
/// Analysis page, a participant's images by category, the order of their images, and removing a participant.
/// </summary>
public sealed class AdminAnalysisTests
{
    [Fact]
    public async Task ImagesFilterBySeveralValuesInEachListAndCountTheMatchesForTheTop()
    {
        await using var db = await Fixture.CreateAsync();
        await db.SetAsync(1, image => image.IsAnnotated = true);
        await db.SetAsync(2, image => { image.LockedByUserId = db.First.Id; image.LockedAt = DateTime.UtcNow; });

        var everything = await db.Queries.GetImageSummaryAsync(new ImageQuery());
        Assert.Equal(new ImageSummary(9, 1, 1, 1), everything);

        // Several specialities and several statuses: any listed value matches within a list, and every list must match.
        var query = new ImageQuery { Speciality = ["Cardiology", "neurology", ""], SpecialistStatus = ["open", "done"] };
        var page = await db.Queries.GetImagesAsync(query);
        Assert.Equal([1, 3, 4, 5, 6, 8], page.Items.Select(row => row.Id));
        Assert.Equal(new ImageSummary(6, 1, 0, 0), await db.Queries.GetImageSummaryAsync(query));
        Assert.Equal(2, query.ActiveFilters);

        var modalities = await db.Queries.GetImagesAsync(new ImageQuery { Modality = ["mri", "x-ray"] });
        Assert.Equal([4, 5, 6, 7, 9], modalities.Items.Select(row => row.Id));
        var removedOrInProgress = await db.Queries.GetImagesAsync(new ImageQuery { SpecialistStatus = ["removed", "in-progress"] });
        Assert.Equal([2, 9], removedOrInProgress.Items.Select(row => row.Id));
    }

    [Fact]
    public async Task AnalysisPutsTheCombinationsFurthestFromTheGoalFirstAndShowsWhoCanHelp()
    {
        await using var db = await Fixture.CreateAsync();
        await db.SetAsync(1, image => image.IsAnnotated = true);

        var result = await db.Queries.GetAnalysisAsync(new AnalysisQuery { Goal = 2 });

        // Image 8 has no term and image 9 is out of the study, so specialists can't be given them.
        Assert.Equal((7, 1, 4, 3, 4, 5), (result.Images, result.Done, result.Combinations, result.CombinationsWithNone, result.CombinationsBehind, result.ImagesNeeded));
        Assert.Equal(["mri/neurology/brain", "mri/neurology/spine", "x-ray/orthopedics/spine", "ct/cardiology/chest"],
            result.Gaps.Select(gap => $"{gap.Modality}/{gap.Speciality}/{gap.BodyRegion}"));
        var chest = result.Gaps[3];
        Assert.Equal((3, 1, 2, 1, 2), (chest.Images, chest.Done, chest.Goal, chest.Shortfall, chest.Open));
        Assert.Equal(["first", "second"], chest.Specialists.Select(person => person.Name));
        Assert.Equal(["first"], result.Gaps[0].Specialists.Select(person => person.Name));
        // Nobody selected orthopedics: a clinician to find.
        Assert.Empty(result.Gaps[2].Specialists);
        Assert.Equal(1, result.CombinationsNobodyCovers);

        var modality = result.Balance["Modality"];
        Assert.Equal(["mri", "x-ray", "ct"], modality.Select(item => item.Value));
        Assert.Equal((3, 3, true), (modality[0].Goal, modality[0].Shortfall, modality[0].FarBehind));
        Assert.False(modality[2].FarBehind);

        // A goal of one: the chest combination has reached it, so it is listed only when asked for.
        var low = await db.Queries.GetAnalysisAsync(new AnalysisQuery { Goal = 1 });
        Assert.DoesNotContain(low.Gaps, gap => gap.Speciality == "cardiology");
        Assert.Contains((await db.Queries.GetAnalysisAsync(new AnalysisQuery { Goal = 1, All = true })).Gaps, gap => gap.Speciality == "cardiology");

        // Small combinations and other modalities can be left out.
        var large = await db.Queries.GetAnalysisAsync(new AnalysisQuery { Goal = 2, MinImages = 2 });
        Assert.Equal(["brain", "chest"], large.Gaps.Select(gap => gap.BodyRegion));
        var mri = await db.Queries.GetAnalysisAsync(new AnalysisQuery { Goal = 2, Modality = ["MRI"] });
        Assert.Equal(2, mri.Combinations);
    }

    [Fact]
    public async Task AParticipantsPageCountsTheirWorkAndWhatIsLeftForThemByCombination()
    {
        await using var db = await Fixture.CreateAsync();
        // First completed image 4 and started image 5 (one of its two terms); second completed image 1.
        await db.AnswerAsync(db.First, 4, "finding");
        await db.AnswerAsync(db.First, 5, "finding");
        await db.AnswerAsync(db.Second, 1, "finding");
        await db.SetAsync(4, image => image.IsAnnotated = true);
        await db.SetAsync(1, image => image.IsAnnotated = true);
        await db.SetAsync(5, image => { image.LockedByUserId = db.First.Id; image.LockedAt = DateTime.UtcNow; });
        var detail = (await db.Queries.GetParticipantAsync(db.First.Id))!;

        var theirs = await db.Queries.GetParticipantBreakdownAsync(detail, null, null, null);
        Assert.True(theirs.TheirSelection);
        Assert.Equal(["ct/cardiology/chest", "mri/neurology/brain", "mri/neurology/spine"], theirs.Rows.Select(row => $"{row.Modality}/{row.Speciality}/{row.BodyRegion}"));
        Assert.Equal(new ParticipantCombination("ct", "cardiology", "chest", 3, 0, 0, 1, 2, 2, true), theirs.Rows[0]);
        // Image 5 is theirs to finish, so it is still waiting for them but not open to anyone else.
        Assert.Equal(new ParticipantCombination("mri", "neurology", "brain", 2, 1, 1, 0, 1, 0, true), theirs.Rows[1]);
        Assert.Equal((1, 4, 1), (theirs.DoneByThem, theirs.RemainingForThem, theirs.DoneByOthers));

        // The study team's own choice of categories, here one outside the participant's selection.
        var xray = await db.Queries.GetParticipantBreakdownAsync(detail, ["X-ray"], null, null);
        Assert.False(xray.TheirSelection);
        Assert.Equal(new ParticipantCombination("x-ray", "orthopedics", "spine", 1, 0, 0, 0, 0, 1, false), Assert.Single(xray.Rows));
    }

    [Fact]
    public async Task NewImagesFollowTheOrderTheStudyTeamSetWithinTheParticipantsSelection()
    {
        await using var db = await Fixture.CreateAsync();
        Assert.True((await db.Service.AddPriorityAsync(db.First.Id, "MRI", "Neurology", "Spine", "admin-id")).Released);
        Assert.True((await db.Service.AddPriorityAsync(db.First.Id, "mri", null, "", "admin-id")).Released);
        // X-ray is outside their selection, so this step never gives them anything.
        Assert.True((await db.Service.AddPriorityAsync(db.First.Id, "x-ray", null, null, "admin-id")).Released);

        var steps = await db.Queries.GetPrioritiesAsync(await db.PersonAsync(db.First));
        Assert.Equal([(1, 1, true), (2, 3, true), (3, 0, false)], steps.Select(step => (step.Position, step.LeftForThem, step.InTheirSelection)));

        var given = new List<int>();
        for (var turn = 0; turn < 5; turn++)
        {
            var (image, _) = await db.AssignAsync(db.First);
            given.Add(image!.Id);
            await db.SetAsync(image.Id, done => { done.IsAnnotated = true; done.LockedByUserId = null; done.LockedAt = null; });
        }
        // Spine first, then the other MRIs; the X-ray step is skipped and the rest of their selection follows as usual.
        Assert.Equal([6, 4, 5, 1, 2], given);

        // Someone without an order still gets the lowest open image.
        Assert.Equal(3, (await db.AssignAsync(db.Second)).MedData!.Id);
    }

    [Fact]
    public async Task AnImageAlreadyOpenStaysWithTheParticipantWhenAnOrderIsSet()
    {
        await using var db = await Fixture.CreateAsync();
        Assert.Equal(1, (await db.AssignAsync(db.First)).MedData!.Id);
        Assert.True((await db.Service.AddPriorityAsync(db.First.Id, "mri", "neurology", "brain", "admin-id")).Released);
        Assert.Equal(1, (await db.AssignAsync(db.First)).MedData!.Id);
        await db.SetAsync(1, done => { done.IsAnnotated = true; done.LockedByUserId = null; done.LockedAt = null; });
        Assert.Equal(4, (await db.AssignAsync(db.First)).MedData!.Id);
    }

    [Fact]
    public async Task OrderStepsCanBeAddedMovedAndRemovedAndEveryChangeIsLogged()
    {
        await using var db = await Fixture.CreateAsync();
        foreach (var modality in new[] { "ct", "mri", "x-ray" })
            Assert.True((await db.Service.AddPriorityAsync(db.First.Id, modality, null, null, "admin-id")).Released);
        Assert.False((await db.Service.AddPriorityAsync(db.First.Id, "CT", "", null, "admin-id")).Released);
        Assert.False((await db.Service.AddPriorityAsync(db.First.Id, null, " ", null, "admin-id")).Released);

        async Task<List<string?>> Order() => (await db.Queries.GetPrioritiesAsync(await db.PersonAsync(db.First))).Select(step => step.Modality).ToList();
        var ids = (await db.Queries.GetPrioritiesAsync(await db.PersonAsync(db.First))).ToDictionary(step => step.Modality!, step => step.Id);

        Assert.True((await db.Service.ChangePriorityAsync(db.First.Id, ids["x-ray"], "up", "admin-id")).Released);
        Assert.Equal(["ct", "x-ray", "mri"], await Order());
        Assert.False((await db.Service.ChangePriorityAsync(db.First.Id, ids["ct"], "up", "admin-id")).Released);
        Assert.True((await db.Service.ChangePriorityAsync(db.First.Id, ids["ct"], "down", "admin-id")).Released);
        Assert.Equal(["x-ray", "ct", "mri"], await Order());
        Assert.True((await db.Service.ChangePriorityAsync(db.First.Id, ids["x-ray"], "remove", "admin-id")).Released);
        Assert.Equal(["ct", "mri"], await Order());
        Assert.Equal([1, 2], (await db.Queries.GetPrioritiesAsync(await db.PersonAsync(db.First))).Select(step => step.Position));
        // Another participant's step can't be changed from this page.
        Assert.False((await db.Service.ChangePriorityAsync(db.Second.Id, ids["ct"], "remove", "admin-id")).Released);

        var actions = await db.Context.AdminActions.AsNoTracking().Select(action => action.Action).ToListAsync();
        Assert.Equal(3, actions.Count(action => action == "add-image-order-step"));
        Assert.Equal(2, actions.Count(action => action == "move-image-order-step"));
        Assert.Equal(1, actions.Count(action => action == "remove-image-order-step"));
    }

    [Fact]
    public async Task RemovingAParticipantMovesEverythingTheySavedToTheChosenParticipantAndHidesThem()
    {
        await using var db = await Fixture.CreateAsync();
        var now = DateTime.UtcNow;
        var complete = await db.AnswerAsync(db.First, 4, "finding");
        await db.AnswerAsync(db.First, 5, "finding");
        await db.SetAsync(4, image => image.IsAnnotated = true);
        await db.SetAsync(5, image => { image.LockedByUserId = db.First.Id; image.LockedAt = now; });
        await db.SetAsync(6, image => { image.LockedByUserId = db.First.Id; image.LockedAt = now; });
        db.Context.AnswerRevisions.Add(new AnswerRevision { AnswerId = complete, MedDataId = 4, UserId = db.First.Id, ExtractedKeyword = "finding", RevisedAt = now });
        db.Context.CustomAnnotations.Add(new CustomAnnotation { MedDataId = 4, UserId = db.First.Id, Term = "cyst", Coordinates = "{}", CreatedAt = now });
        db.Context.MetadataChecks.Add(new MetadataCheck { MedDataId = 4, UserId = db.First.Id, Field = MetadataCheck.Modality, Verdict = MetadataCheck.Correct, UpdatedAt = now });
        db.Context.ImageComments.Add(new ImageComment { MedDataId = 4, UserId = db.First.Id, Text = "clear", CreatedAt = now, UpdatedAt = now });
        db.Context.ImageTimes.Add(new ImageTime { ViewId = Guid.NewGuid(), UserId = db.First.Id, MedDataId = 4, Seconds = 90, StartedAt = now, LastAt = now });
        await db.Context.SaveChangesAsync();
        Assert.True((await db.Service.AddPriorityAsync(db.First.Id, "mri", null, null, "admin-id")).Released);
        var secondCode = (await db.PersonAsync(db.Second)).Code;

        var result = await db.Service.RemoveAsync(db.First.Id, db.Second.Id, "admin-id");

        Assert.True(result.Released, result.Message);
        Assert.Contains("2 saved answers moved to second", result.Message);
        db.Context.ChangeTracker.Clear();
        Assert.All(await db.Context.AnnotatedMedDatas.ToListAsync(), answer => Assert.Equal((db.Second.Email, "second"), (answer.Email, answer.FullName)));
        Assert.Equal(db.Second.Id, (await db.Context.AnswerRevisions.SingleAsync()).UserId);
        Assert.Equal(db.Second.Id, (await db.Context.CustomAnnotations.SingleAsync()).UserId);
        Assert.Equal(db.Second.Id, (await db.Context.MetadataChecks.SingleAsync()).UserId);
        Assert.Equal(db.Second.Id, (await db.Context.ImageComments.SingleAsync()).UserId);
        Assert.Equal(db.Second.Id, (await db.Context.ImageTimes.SingleAsync()).UserId);
        // The unfinished image stays reserved, now for the one who owns its work; the empty lock goes back to the pool.
        Assert.Equal(db.Second.Id, (await db.Context.MedDatas.SingleAsync(image => image.Id == 5)).LockedByUserId);
        Assert.Null((await db.Context.MedDatas.SingleAsync(image => image.Id == 6)).LockedByUserId);
        Assert.Empty(await db.Context.ParticipantPriorities.ToListAsync());
        Assert.Equal(ParticipantAccess.Removed, (await db.Context.Users.SingleAsync(user => user.Id == db.First.Id)).AccessStatus);

        var participants = await db.Queries.GetParticipantsAsync();
        Assert.DoesNotContain(participants, row => row.Person.Id == db.First.Id);
        var second = participants.Single(row => row.Person.Id == db.Second.Id);
        Assert.Equal((1, 1), (second.ImagesCompleted, second.PartialImages));
        // Nobody else's export code changes.
        Assert.Equal(secondCode, second.Person.Code);
        Assert.Null(await db.Queries.GetParticipantAsync(db.First.Id));
        var log = await db.Context.AdminActions.AsNoTracking().SingleAsync(action => action.Action == "remove-participant");
        Assert.Equal(db.First.Id, log.TargetUserId);
        Assert.Contains("\"name\":\"first\"", log.Details);
        Assert.DoesNotContain("@", log.Details);
        Assert.False((await db.Service.RemoveAsync(db.First.Id, null, "admin-id")).Released);
    }

    [Fact]
    public async Task RemovingIsRefusedWithoutAnyChangeWhenBothSavedWorkOnTheSameImage()
    {
        await using var db = await Fixture.CreateAsync();
        await db.AnswerAsync(db.First, 4, "finding");
        await db.AnswerAsync(db.First, 6, "finding");
        db.Context.MetadataChecks.Add(new MetadataCheck { MedDataId = 6, UserId = db.Second.Id, Field = MetadataCheck.Modality, Verdict = MetadataCheck.Correct, UpdatedAt = DateTime.UtcNow });
        await db.Context.SaveChangesAsync();

        var result = await db.Service.RemoveAsync(db.First.Id, db.Second.Id, "admin-id");

        Assert.False(result.Released);
        Assert.Contains("#6", result.Message);
        db.Context.ChangeTracker.Clear();
        Assert.Equal(ParticipantAccess.Approved, (await db.Context.Users.SingleAsync(user => user.Id == db.First.Id)).AccessStatus);
        Assert.Equal(2, await db.Context.AnnotatedMedDatas.CountAsync(answer => answer.Email == db.First.Email));
        // Only someone of the same role can receive the work, and admins can't be removed here.
        Assert.False((await db.Service.RemoveAsync(db.First.Id, db.Student.Id, "admin-id")).Released);
        Assert.False((await db.Service.RemoveAsync("admin-id", null, "admin-id")).Released);
    }

    [Fact]
    public async Task RemovingWithoutMovingKeepsTheirWorkAsARemovedAccountAndFreesTheirImages()
    {
        await using var db = await Fixture.CreateAsync();
        await db.AnswerAsync(db.First, 5, "finding");
        await db.SetAsync(5, image => { image.LockedByUserId = db.First.Id; image.LockedAt = DateTime.UtcNow; });

        Assert.True((await db.Service.RemoveAsync(db.First.Id, null, "admin-id")).Released);

        db.Context.ChangeTracker.Clear();
        Assert.Equal(db.First.Email, (await db.Context.AnnotatedMedDatas.SingleAsync()).Email);
        Assert.Null((await db.Context.MedDatas.SingleAsync(image => image.Id == 5)).LockedByUserId);
        Assert.Equal("Removed account", (await db.Queries.GetImageAsync(5))!.Answers.Single().AnnotatorName);
        Assert.DoesNotContain((await db.Queries.GetAnalysisAsync(new AnalysisQuery())).Gaps.SelectMany(gap => gap.Specialists), person => person.Id == db.First.Id);
    }

    [Fact]
    public async Task MedicalTermsCountEachDistinctTermOnceWithTheImagesItWasAnnotatedOn()
    {
        await using var db = await Fixture.CreateAsync();
        await db.AnswerAsync(db.First, 4, "finding");
        await db.AnswerAsync(db.Second, 4, "finding", "Uncertain/Skip");
        await db.AnswerAsync(db.First, 5, " Finding ", "Not Visible/Abstract");
        db.Context.MedDataKeywords.Add(new MedDataKeyword { MedDataId = 6, Keyword = "FINDING" });
        await db.Context.SaveChangesAsync();

        var (rows, summary) = await db.Queries.GetTermsAsync(new TermQuery());

        // Image 9 is out of the study; image 6 lists the term twice but counts once.
        Assert.Equal(new TermSummary(2, 1, 0, 8, 2), summary);
        var finding = rows.Items.First();
        Assert.Equal(new TermRow("finding", 7, 2, 1, 1, 0), finding);
        Assert.Equal((5, TermQuery.Some), (finding.Left, finding.Status));
        Assert.Equal(new TermRow("margin", 1, 0, 0, 0, 0), rows.Items[1]);

        var mri = await db.Queries.GetTermsAsync(new TermQuery { Modality = ["MRI"], Status = [TermQuery.NotYet] });
        Assert.Equal(new TermSummary(2, 1, 0, 4, 2), mri.Summary);
        Assert.Equal(["margin"], mri.Rows.Items.Select(row => row.Term));
        Assert.Equal(["margin"], (await db.Queries.GetTermsAsync(new TermQuery { Search = "MARG" })).Rows.Items.Select(row => row.Term));
        Assert.Equal(["finding", "margin"], (await db.Queries.GetTermsAsync(new TermQuery { Sort = "term", Status = [TermQuery.NotYet, TermQuery.Some] })).Rows.Items
            .Select(row => row.Term));
        Assert.Equal("finding", (await db.Queries.GetTermsAsync(new TermQuery { Sort = "left" })).Rows.Items[0].Term);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection connection;
        private readonly ServiceProvider provider;
        private readonly IServiceScope scope;
        public MedDataDbContext Context { get; }
        public UserManager<User> Users { get; }
        public ParticipantAdminService Service { get; }
        public MedDataRepository Repository { get; }
        public AdminQueryService Queries { get; }
        public User First { get; } = Person("first", "ct,mri", "cardiology,neurology");
        public User Second { get; } = Person("second", "ct", "cardiology");
        public User Student { get; } = Person("student", "ct", "cardiology");

        private Fixture(SqliteConnection connection, ServiceProvider provider)
        {
            this.connection = connection;
            this.provider = provider;
            scope = provider.CreateScope();
            Context = scope.ServiceProvider.GetRequiredService<MedDataDbContext>();
            Users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            Service = new ParticipantAdminService(Context, Users);
            Repository = new MedDataRepository(Context);
            Queries = new AdminQueryService(Context, new MemoryCache(new MemoryCacheOptions()), Options.Create(new AdminOptions()));
        }

        public static async Task<Fixture> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddHttpContextAccessor();
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
            services.AddDbContext<MedDataDbContext>(options => options.UseSqlite(connection));
            services.AddIdentity<User, IdentityRole>(options => options.Password.RequiredLength = 8)
                .AddEntityFrameworkStores<MedDataDbContext>().AddDefaultTokenProviders();
            var db = new Fixture(connection, services.BuildServiceProvider());
            await db.Context.Database.EnsureCreatedAsync();
            var roles = db.scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            foreach (var role in new[] { "Professional", "Medical_Student", "Admin" }) await roles.CreateAsync(new IdentityRole(role));
            var admin = new User { Id = "admin-id", Email = "admin@hospital.example", UserName = "admin@hospital.example", AccessStatus = ParticipantAccess.Approved };
            Assert.True((await db.Users.CreateAsync(admin, "AdminPassword1!")).Succeeded);
            await db.Users.AddToRoleAsync(admin, "Admin");
            var created = DateTime.UtcNow.AddDays(-1);
            foreach (var (user, role) in new[] { (db.First, "Professional"), (db.Second, "Professional"), (db.Student, "Medical_Student") })
            {
                user.CreatedAt = created = created.AddMinutes(1);
                Assert.True((await db.Users.CreateAsync(user, "PersonalPassword1!")).Succeeded);
                await db.Users.AddToRoleAsync(user, role);
            }
            db.Context.MedDatas.AddRange(
                Image(1, "CT", "Cardiology", "Chest"), Image(2, "CT", "Cardiology", "Chest"), Image(3, "CT", "Cardiology", "Chest"),
                Image(4, "MRI", "Neurology", "Brain"), Image(5, "MRI", "Neurology", "Brain"), Image(6, "MRI", "Neurology", "Spine"),
                Image(7, "X-ray", "Orthopedics", "Spine"), Image(8, "CT", "Cardiology", "Chest"),
                Image(9, "MRI", "Neurology", "Brain", excluded: true));
            // Image 8 has no term, so specialists can't be given it; image 5 has two terms.
            db.Context.MedDataKeywords.AddRange(new[] { 1, 2, 3, 4, 5, 6, 7, 9 }.Select(id => new MedDataKeyword { MedDataId = id, Keyword = "finding" }));
            db.Context.MedDataKeywords.Add(new MedDataKeyword { MedDataId = 5, Keyword = "margin" });
            await db.Context.SaveChangesAsync();
            return db;
        }

        private static MedData Image(int id, string modality, string speciality, string bodyRegion, bool excluded = false) => new()
        {
            Id = id, ImageUrl = $"https://images.example.test/{id}.png", Modality = modality, Speciality = speciality, BodyRegion = bodyRegion,
            ExcludedAt = excluded ? DateTime.UtcNow : null
        };

        private static User Person(string id, string modality, string speciality) => new()
        {
            Id = id, Email = id + "@hospital.example", UserName = id + "@hospital.example", FullName = id,
            Position = id == "student" ? "medical student" : "specialist", Speciality = speciality, BodyRegion = "", ImageModality = modality,
            AccessStatus = ParticipantAccess.Approved
        };

        public Task<(MedData? MedData, string Counter)> AssignAsync(User user) =>
            Repository.GetNthMedDataBySpecialityAndPositionAsync(user.Speciality, "professional", user.BodyRegion, user.ImageModality, user.Id);

        public async Task SetAsync(int imageId, Action<MedData> change)
        {
            change(await Context.MedDatas.SingleAsync(image => image.Id == imageId));
            await Context.SaveChangesAsync();
        }

        public async Task<int> AnswerAsync(User user, int imageId, string term, string button = "Save and Next Term")
        {
            var answer = new AnnotatedMedData
            {
                MedDataId = imageId, Email = user.Email, FullName = user.FullName, ExtractedKeyword = term, PressedButton = button,
                CreatedAt = DateTime.UtcNow, Timestamps = "(0,0)"
            };
            Context.AnnotatedMedDatas.Add(answer);
            await Context.SaveChangesAsync();
            return answer.Id;
        }

        public async Task<Person> PersonAsync(User user) => (await Queries.GetPeopleAsync()).Single(person => person.Id == user.Id);

        public async ValueTask DisposeAsync()
        {
            scope.Dispose();
            await provider.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
