using CliniMark.Core.Models;
using CliniMark.Infrastructure.Data;
using CliniMark.Infrastructure.Repositories;
using CliniMark.Infrastructure.Services;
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
/// The Progress window on the annotation page (2027-01-02): a specialist's answers per hour, their own annotated and
/// remaining images, terms and unique terms, and the whole study's figures as the Overview and Medical terms page count
/// them. Made-up people and images only.
/// </summary>
public sealed class AnnotatorProgressTests
{
    private static readonly DateTime Now = new(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ASpecialistSeesTheirOwnAnnotationsAndWhatRemainsInTheirFilters()
    {
        await using var db = await Fixture.CreateAsync();
        await db.AnswerAsync(db.First, 1, "finding", "Save and Next Term", new DateTime(2026, 12, 29, 10, 15, 0, DateTimeKind.Utc));
        await db.AnswerAsync(db.First, 5, "finding", "Not Visible/Abstract", new DateTime(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc));
        await db.AnswerAsync(db.First, 5, "margin ", "Uncertain/Skip", new DateTime(2026, 12, 28, 9, 40, 0, DateTimeKind.Utc));
        await db.AnswerAsync(db.First, 4, "finding", "Save and Next Term", new DateTime(2026, 12, 19, 9, 0, 0, DateTimeKind.Utc));
        await db.AnswerAsync(db.Second, 2, "finding", "Save and Next Term", new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc));
        await db.DoneAsync(1, 2, 4, 5);

        var progress = await db.Service.GetAsync(db.First.Id);

        Assert.NotNull(progress);
        // Their answers per hour (UTC): the two on image 5 share one hour.
        Assert.Equal(["2026-12-19T09 1", "2026-12-28T09 2", "2026-12-29T10 1"],
            progress.Activity.Select(bucket => $"{bucket.HourUtc:yyyy-MM-ddTHH} {bucket.Specialist}"));
        Assert.All(progress.Activity, bucket => Assert.Equal(DateTimeKind.Utc, bucket.HourUtc.Kind));
        // Done: images 1, 4 and 5; four image-and-term pairs; two unique terms ("finding", "margin").
        // Left in their filters (CT and MRI in cardiology and neurology): images 3 and 6, with 3's two terms and 6's one.
        Assert.Equal(new ProgressFigures(3, 2, 4, 3, 2, 2), progress.You);
        // The header's Progress: M/N is the window's images: done, and done plus remaining.
        Assert.Equal((3, 5), await db.Service.CountsAsync(db.First));
        // The study: images 1 to 7 (9 is out of the study), four done; nine terms, five answered; both unique terms answered.
        Assert.Equal(new ProgressFigures(4, 3, 5, 4, 2, 0), progress.Study);
        Assert.Equal(["Speciality", "Modality", "Body region"], progress.Categories.Keys);
        var ct = progress.Categories["Modality"].Single(item => item.Value == "ct");
        Assert.Equal((2, 0, 1), (ct.Specialist.Done, ct.Specialist.InProgress, ct.Specialist.Open));
    }

    [Fact]
    public async Task TermsAlreadyAnsweredOnTheirOpenImageAndImagesHeldOrSkippedAreNotLeft()
    {
        await using var db = await Fixture.CreateAsync();
        await db.DoneAsync(1, 2, 4, 5);
        // Second (CT in cardiology) holds image 3 and has answered "finding" on it; First holds image 6.
        await db.HoldAsync(3, db.Second);
        await db.HoldAsync(6, db.First);
        await db.AnswerAsync(db.Second, 3, "finding", "Save and Next Term", Now.AddMinutes(-5));

        var second = (await db.Service.GetAsync(db.Second.Id))!;
        Assert.Equal((0, 1, 1, 1, 1, 1), (second.You.ImagesDone, second.You.ImagesLeft, second.You.TermsDone, second.You.TermsLeft,
            second.You.UniqueTermsDone, second.You.UniqueTermsLeft));
        // Third (MRI in neurology): 4 and 5 are done, and First holds 6.
        Assert.Equal((0, 0, 0), ((await db.Service.GetAsync(db.Third.Id))!.You.ImagesLeft, 0, 0));

        db.Context.ImageSkips.Add(new ImageSkip { MedDataId = 3, UserId = db.Second.Id, CreatedAt = Now });
        await db.Context.SaveChangesAsync();
        var skipped = (await db.Service.GetAsync(db.Second.Id))!;
        Assert.Equal((0, 0, 0), (skipped.You.ImagesLeft, skipped.You.TermsLeft, skipped.You.UniqueTermsLeft));
        Assert.Empty((await db.Service.GetAsync(db.Third.Id))!.Activity);
    }

    [Fact]
    public async Task TheySeeTheImageOrderTheStudyTeamSetForThemAsOnTheirParticipantPage()
    {
        await using var db = await Fixture.CreateAsync();
        Assert.Empty((await db.Service.GetAsync(db.First.Id))!.ImageOrder);

        var added = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        db.Context.ParticipantPriorities.AddRange(
            new ParticipantPriority { UserId = db.First.Id, Position = 1, Modality = "mri", Speciality = "neurology", BodyRegion = "brain", Count = 1, CreatedAt = added },
            new ParticipantPriority { UserId = db.First.Id, Position = 2, Modality = "ct", Speciality = "cardiology", CreatedAt = added },
            new ParticipantPriority { UserId = db.First.Id, Position = 3, Modality = "x-ray", Speciality = "orthopedics", Count = 5, CreatedAt = added },
            new ParticipantPriority { UserId = db.Second.Id, Position = 1, Modality = "ct", CreatedAt = added });
        await db.Context.SaveChangesAsync();
        await db.AnswerAsync(db.First, 4, "finding", "Save and Next Term", new DateTime(2026, 12, 19, 9, 0, 0, DateTimeKind.Utc));
        await db.AnswerAsync(db.First, 1, "finding", "Save and Next Term", new DateTime(2026, 12, 29, 9, 0, 0, DateTimeKind.Utc));
        await db.DoneAsync(1, 4);

        var order = (await db.Service.GetAsync(db.First.Id))!.ImageOrder;
        // Brain MRIs: count of 1 reached by image 4 (image 5 is still open, but the step has moved on). Cardiology CTs
        // (no count): image 1 done, images 2 and 3 open, so their next image comes from here. Orthopedic X-rays are
        // outside their filters.
        Assert.Equal(["1 count 1 done 1 left 1 in", "2 count - done 1 left 2 in next", "3 count 5 done 0 left 0 out"],
            order.Select(step => $"{step.Position} count {step.Count?.ToString() ?? "-"} done {step.Done} left {step.LeftForThem} {(step.InTheirSelection ? "in" : "out")}{(step.Current ? " next" : "")}"));
        // Exactly what the study team sees on the participant page.
        var person = (await db.Queries.GetPeopleAsync()).Single(item => item.Id == db.First.Id);
        static string Describe(PriorityRow step) => $"{step.Id} {step.Position} {string.Join(",", step.Modalities)}/{string.Join(",", step.Specialities)}/"
            + $"{string.Join(",", step.BodyRegions)} {step.Count} {step.Done} {step.LeftForThem} {step.InTheirSelection} {step.Current}";
        Assert.Equal((await db.Queries.GetPrioritiesAsync(person)).Select(Describe), order.Select(Describe));
        Assert.Equal("1 1 mri/neurology/brain 1 1 1 True False", Describe(order[0]));
    }

    [Fact]
    public async Task ThePreviewShowsTheImageTheyHoldOrWouldGetNextAndWritesNothing()
    {
        await using var db = await Fixture.CreateAsync();
        var repository = new MedDataRepository(db.Context);
        await db.DoneAsync(1);
        // First's image order starts with spine MRIs in neurology. With nothing held, the preview shows image 6 (the only
        // one) without locking it, rather than the lowest free image (2).
        db.Context.ParticipantPriorities.Add(new ParticipantPriority { UserId = db.First.Id, Position = 1, Modality = "mri", Speciality = "neurology", BodyRegion = "spine", CreatedAt = Now });
        await db.Context.SaveChangesAsync();
        var (next, held) = await repository.PeekProfessionalImageAsync(db.First);
        Assert.Equal((6, false), (next?.Id, held));
        Assert.False(string.IsNullOrEmpty(next!.KeywordStates));
        db.Context.ChangeTracker.Clear();
        Assert.Null((await db.Context.MedDatas.AsNoTracking().SingleAsync(image => image.Id == 6)).LockedByUserId);
        Assert.Null((await db.Context.MedDatas.AsNoTracking().SingleAsync(image => image.Id == 6)).KeywordStates);

        // The real assignment gives them the same image.
        var (assigned, _) = await repository.GetNthMedDataBySpecialityAndPositionAsync(db.First.Speciality, "professional", db.First.BodyRegion, db.First.ImageModality, db.First.Id);
        Assert.Equal(6, assigned?.Id);

        // Once they hold it, the preview shows that image and leaves its lock time alone.
        db.Context.ChangeTracker.Clear();
        var lockedAt = (await db.Context.MedDatas.AsNoTracking().SingleAsync(image => image.Id == 6)).LockedAt;
        Assert.Equal((6, true), ((await repository.PeekProfessionalImageAsync(db.First)).Image?.Id, (await repository.PeekProfessionalImageAsync(db.First)).Held));
        db.Context.ChangeTracker.Clear();
        Assert.Equal(lockedAt, (await db.Context.MedDatas.AsNoTracking().SingleAsync(image => image.Id == 6)).LockedAt);

        // Without a selection there is nothing to show.
        db.Third.ImageModality = "";
        db.Third.Speciality = "";
        Assert.Equal((null, false), ((await repository.PeekProfessionalImageAsync(db.Third)).Image?.Id, (await repository.PeekProfessionalImageAsync(db.Third)).Held));
    }

    [Fact]
    public async Task UnknownPeopleGetNothingAndNoSelectionLeavesNothing()
    {
        await using var db = await Fixture.CreateAsync();
        Assert.Null(await db.Service.GetAsync("nobody"));
        db.Second.ImageModality = "";
        db.Second.Speciality = "";
        await db.Context.SaveChangesAsync();
        var none = (await db.Service.GetAsync(db.Second.Id))!;
        Assert.Equal((0, 0, 0), (none.You.ImagesLeft, none.You.TermsLeft, none.You.UniqueTermsLeft));
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection connection;
        private readonly ServiceProvider provider;
        private readonly IServiceScope scope;
        public MedDataDbContext Context { get; }
        public AnnotatorProgressService Service { get; }
        public AdminQueryService Queries { get; }
        public User First { get; } = Person("first", "ct,mri", "cardiology,neurology");
        public User Second { get; } = Person("second", "ct", "cardiology");
        public User Third { get; } = Person("third", "mri", "neurology");

        private Fixture(SqliteConnection connection, ServiceProvider provider)
        {
            this.connection = connection;
            this.provider = provider;
            scope = provider.CreateScope();
            Context = scope.ServiceProvider.GetRequiredService<MedDataDbContext>();
            Queries = new AdminQueryService(Context, new MemoryCache(new MemoryCacheOptions()), Options.Create(new AdminOptions()));
            Service = new AnnotatorProgressService(Context, new MedDataRepository(Context), Queries);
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
            var users = db.scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var roles = db.scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            foreach (var role in new[] { "Professional", "Medical_Student", "Admin" }) await roles.CreateAsync(new IdentityRole(role));
            var created = Now.AddDays(-60);
            foreach (var user in new[] { db.First, db.Second, db.Third })
            {
                user.CreatedAt = created = created.AddMinutes(1);
                Assert.True((await users.CreateAsync(user, "PersonalPassword1!")).Succeeded);
                await users.AddToRoleAsync(user, "Professional");
            }
            db.Context.MedDatas.AddRange(
                Image(1, "CT", "Cardiology", "Chest"), Image(2, "CT", "Cardiology", "Chest"), Image(3, "CT", "Cardiology", "Chest"),
                Image(4, "MRI", "Neurology", "Brain"), Image(5, "MRI", "Neurology", "Brain"), Image(6, "MRI", "Neurology", "Spine"),
                Image(7, "X-ray", "Orthopedics", "Spine"), Image(9, "MRI", "Neurology", "Brain", excluded: true));
            db.Context.MedDataKeywords.AddRange(new[] { 1, 2, 3, 4, 5, 6, 7, 9 }.Select(id => new MedDataKeyword { MedDataId = id, Keyword = "finding" }));
            db.Context.MedDataKeywords.Add(new MedDataKeyword { MedDataId = 5, Keyword = "margin" });
            // The same term written differently: still one unique term.
            db.Context.MedDataKeywords.Add(new MedDataKeyword { MedDataId = 3, Keyword = " Margin" });
            await db.Context.SaveChangesAsync();
            return db;
        }

        private static MedData Image(int id, string modality, string speciality, string bodyRegion, bool excluded = false) => new()
        {
            Id = id, ImageUrl = $"https://images.example.test/{id}.png", Modality = modality, Speciality = speciality, BodyRegion = bodyRegion,
            ExcludedAt = excluded ? Now : null
        };

        private static User Person(string id, string modality, string speciality) => new()
        {
            Id = id, Email = id + "@hospital.example", UserName = id + "@hospital.example", FullName = id,
            Position = "specialist", Speciality = speciality, BodyRegion = "", ImageModality = modality,
            AccessStatus = ParticipantAccess.Approved
        };

        public async Task AnswerAsync(User user, int imageId, string term, string button, DateTime at)
        {
            Context.AnnotatedMedDatas.Add(new AnnotatedMedData
            {
                MedDataId = imageId, Email = user.Email, FullName = user.FullName, ExtractedKeyword = term, PressedButton = button,
                CreatedAt = at, Timestamps = "(0,0)"
            });
            await Context.SaveChangesAsync();
        }

        public async Task HoldAsync(int imageId, User user)
        {
            var image = await Context.MedDatas.SingleAsync(item => item.Id == imageId);
            image.LockedByUserId = user.Id;
            image.LockedAt = Now.AddMinutes(-10);
            await Context.SaveChangesAsync();
        }

        public async Task DoneAsync(params int[] ids)
        {
            foreach (var image in await Context.MedDatas.Where(image => ids.Contains(image.Id)).ToListAsync()) image.IsAnnotated = true;
            await Context.SaveChangesAsync();
        }

        public async ValueTask DisposeAsync()
        {
            scope.Dispose();
            await provider.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
