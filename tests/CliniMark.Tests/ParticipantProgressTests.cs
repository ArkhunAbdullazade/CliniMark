using CliniMark.Core.Models;
using CliniMark.Infrastructure.Data;
using CliniMark.Infrastructure.Repositories;
using CliniMark.Infrastructure.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CliniMark.Tests;

/// <summary>
/// The "Your progress" panel (2026-12-30): a specialist's own work counted as on the study team's participant page,
/// the whole study's progress, and the parts of their filters that most need help. Made-up people and images only.
/// </summary>
public sealed class ParticipantProgressTests
{
    // A Wednesday; its week starts on Monday 28 December.
    private static readonly DateTime Now = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ASpecialistSeesTheirOwnWorkByWeekAndTheStudysProgress()
    {
        await using var db = await Fixture.CreateAsync();
        // First: image 1 outlined this week, image 5's two terms this week (not visible, uncertain), image 4 two weeks ago.
        await db.AnswerAsync(db.First, 1, "finding", "Save and Next Term", new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc));
        await db.AnswerAsync(db.First, 5, "finding", "Not Visible/Abstract", new DateTime(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc));
        await db.AnswerAsync(db.First, 5, "margin", "Uncertain/Skip", new DateTime(2026, 12, 28, 9, 5, 0, DateTimeKind.Utc));
        await db.AnswerAsync(db.First, 4, "finding", "Save and Next Term", new DateTime(2026, 12, 19, 9, 0, 0, DateTimeKind.Utc));
        // Second completed image 2; nobody completed image 6 or 7.
        await db.AnswerAsync(db.Second, 2, "finding", "Save and Next Term", new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc));
        await db.DoneAsync(1, 2, 4, 5);
        db.Context.ImageTimes.Add(new ImageTime { ViewId = Guid.NewGuid(), UserId = db.First.Id, MedDataId = 1, Seconds = 125,
            StartedAt = Now.AddDays(-1), LastAt = Now.AddDays(-1).AddSeconds(125) });
        await db.Context.SaveChangesAsync();

        var progress = await db.Service.GetAsync(db.First.Id, Now);

        Assert.NotNull(progress);
        Assert.Equal((3, 2), (progress.ImagesCompleted, progress.CompletedThisWeek));
        Assert.Equal((2, 1, 1, 4), (progress.TermsOutlined, progress.TermsNotVisible, progress.TermsUncertain, progress.TermsAnswered));
        Assert.Equal(125, progress.SecondsSpent);
        // Their filters (CT and MRI in cardiology and neurology) still hold images 3 and 6.
        Assert.Equal(2, progress.LeftInSelection);
        Assert.Equal([0, 0, 0, 0, 0, 1, 0, 2], progress.Weeks.Select(week => week.Images));
        Assert.Equal(new DateOnly(2026, 11, 9), progress.Weeks[0].Start);
        Assert.Equal(new DateOnly(2026, 12, 28), progress.Weeks[^1].Start);

        // The study: images 1 to 7 (image 9 is out of the study), four complete. Two clinicians is too few to show.
        Assert.Equal((7, 4, (int?)null), (progress.Study.Images, progress.Study.Done, progress.Study.Clinicians));
        Assert.Equal(["ct 3/2", "mri 3/2", "x-ray 1/0"], progress.Study.Modalities.Select(item => $"{item.Value} {item.Images}/{item.Done}"));

        // Most needed: the spine combination has nothing complete, the chest one two of three.
        Assert.Equal(["mri/neurology/spine 0/1 open 1", "ct/cardiology/chest 2/3 open 1"],
            progress.MostNeeded.Select(item => $"{item.Modality}/{item.Speciality}/{item.BodyRegion} {item.Done}/{item.Images} open {item.AvailableToYou}"));
    }

    [Fact]
    public async Task TheNumberOfCliniciansShowsFromThreeAndASingleCombinationListsNothingAsMostNeeded()
    {
        await using var db = await Fixture.CreateAsync();
        await db.AnswerAsync(db.First, 1, "finding", "Save and Next Term", Now.AddHours(-2));
        await db.AnswerAsync(db.Second, 2, "finding", "Save and Next Term", Now.AddHours(-2));
        Assert.Null((await db.Service.GetAsync(db.Second.Id, Now))!.Study.Clinicians);

        await db.AnswerAsync(db.Third, 6, "finding", "Uncertain/Skip", Now.AddHours(-1));
        var second = await db.Service.GetAsync(db.Second.Id, Now);
        Assert.Equal(3, second!.Study.Clinicians);
        // Second chose only CT in cardiology: one combination, so there is nothing to choose between.
        Assert.Empty(second.MostNeeded);
        // Image 2 has one term, so their one answer completed it.
        Assert.Equal((1, 1), (second.ImagesCompleted, second.TermsAnswered));
    }

    [Fact]
    public async Task ImagesTheySkippedAreNotLeftForThemAndUnknownPeopleGetNothing()
    {
        await using var db = await Fixture.CreateAsync();
        db.Context.ImageSkips.Add(new ImageSkip { MedDataId = 3, UserId = db.Second.Id, CreatedAt = Now });
        await db.Context.SaveChangesAsync();

        Assert.Equal(2, (await db.Service.GetAsync(db.Second.Id, Now))!.LeftInSelection);
        Assert.Null(await db.Service.GetAsync("nobody", Now));
    }

    [Theory]
    [InlineData("2026-12-30T12:00:00Z", "2026-12-28")]
    [InlineData("2026-12-28T00:00:00Z", "2026-12-28")]
    [InlineData("2027-01-03T23:59:00Z", "2026-12-28")]
    [InlineData("2027-01-04T00:00:00Z", "2027-01-04")]
    public void WeeksStartOnMonday(string now, string monday) =>
        Assert.Equal(DateTime.Parse(monday + "T00:00:00Z").ToUniversalTime(),
            ParticipantProgressService.WeekStart(DateTime.Parse(now).ToUniversalTime()));

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection connection;
        private readonly ServiceProvider provider;
        private readonly IServiceScope scope;
        public MedDataDbContext Context { get; }
        public ParticipantProgressService Service { get; }
        public User First { get; } = Person("first", "ct,mri", "cardiology,neurology");
        public User Second { get; } = Person("second", "ct", "cardiology");
        public User Third { get; } = Person("third", "mri", "neurology");

        private Fixture(SqliteConnection connection, ServiceProvider provider)
        {
            this.connection = connection;
            this.provider = provider;
            scope = provider.CreateScope();
            Context = scope.ServiceProvider.GetRequiredService<MedDataDbContext>();
            Service = new ParticipantProgressService(Context, new MedDataRepository(Context));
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
