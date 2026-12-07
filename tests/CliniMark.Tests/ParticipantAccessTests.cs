using System.Security.Claims;
using CliniMark.Core.Models;
using CliniMark.Infrastructure.Data;
using CliniMark.Infrastructure.Repositories;
using CliniMark.Infrastructure.Services;
using CliniMark.Infrastructure.Services.Admin;
using CliniMark.Infrastructure.Services.Notifications;
using CliniMark.Presentation.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CliniMark.Tests;

/// <summary>
/// New registrations wait until the study team approves them and chooses their images (ParticipantAccess); the chosen
/// images become a limit the participant can narrow but never widen.
/// </summary>
public sealed class ParticipantAccessTests
{
    [Fact]
    public void TheLimitKeepsChoicesWithinTheStudyTeamsSelection()
    {
        var none = ImageAccessLimit.Parse(null, "", null);
        Assert.True(none.IsNone);
        Assert.Equal(("dermatology", "", "x-ray"), none.Narrow("dermatology", null, "x-ray"));

        var limit = ImageAccessLimit.Parse("orthopedics,surgery", "", "ct");
        Assert.False(limit.IsNone);
        Assert.Equal(("orthopedics", "", "ct"), limit.Narrow("Orthopedics", null, "CT"));
        // An empty list would mean "everything", so it takes the whole limit instead; body region has no limit here.
        Assert.Equal(("orthopedics,surgery", "spine", "ct"), limit.Narrow("", "spine", "ct"));
        Assert.Null(limit.Narrow("orthopedics", null, "ct,x-ray"));
        Assert.Null(limit.Narrow("cardiology", null, "ct"));
        Assert.True(limit.Allows("ImageModality", "CT"));
        Assert.False(limit.Allows("ImageModality", "X-ray"));
        Assert.True(limit.Allows("BodyRegion", "Spine"));
        Assert.False(limit.Allows("Speciality", "Cardiology"));
    }

    [Fact]
    public async Task ApprovingSetsTheChosenImagesAsFiltersAndLimitAndQueuesTheParticipantsEmail()
    {
        await using var db = await Fixture.CreateAsync(emailsOn: true);
        var person = await db.RegisterAsync("new", "Professional", modality: "ct,x-ray", speciality: "orthopedics");
        Assert.Equal(ParticipantAccess.Pending, person.AccessStatus);
        Assert.Equal(1, await db.Context.Users.CountAsync(user => user.AccessStatus == ParticipantAccess.Pending));

        // The study team removes X-ray, keeps CT.
        var result = await db.Service.DecideAccessAsync(person.Id, AccessDecision.Approve, "orthopedics", "", "ct", emailThem: true, "admin-id");

        Assert.True(result.Released, result.Message);
        Assert.Contains("approved", result.Message);
        db.Context.ChangeTracker.Clear();
        var stored = await db.Context.Users.SingleAsync(user => user.Id == person.Id);
        Assert.Equal((ParticipantAccess.Approved, "admin-id"), (stored.AccessStatus, stored.AccessDecidedBy));
        Assert.NotNull(stored.AccessDecidedAt);
        Assert.Equal(("orthopedics", "", "ct"), (stored.Speciality, stored.BodyRegion, stored.ImageModality));
        Assert.Equal(("orthopedics", "", "ct"), (stored.AllowedSpeciality, stored.AllowedBodyRegion, stored.AllowedModality));
        var email = await db.Context.Notifications.SingleAsync(item => item.Kind == Notification.Participant);
        Assert.Equal(("new@hospital.example", "Your access is ready"), (email.Recipient, email.Title));
        Assert.Contains("Orthopedics", email.Body);
        Assert.Contains("CT", email.Body);
        Assert.DoesNotContain("X-ray", email.Body);
        Assert.Contains("https://clinimark.example/Identity/Login", email.Body);
        var audit = await db.Context.AdminActions.SingleAsync();
        Assert.Equal(("approve-access", person.Id, "admin-id"), (audit.Action, audit.TargetUserId, audit.AdminUserId));
        Assert.DoesNotContain("@", audit.Details);

        // Approved once is enough; changing images is its own decision.
        Assert.False((await db.Service.DecideAccessAsync(person.Id, AccessDecision.Approve, "orthopedics", "", "ct", true, "admin-id")).Released);
        Assert.False((await db.Service.DecideAccessAsync(person.Id, AccessDecision.Reject, null, null, null, true, "admin-id")).Released);
    }

    [Fact]
    public async Task RejectingIsOnlyForAWaitingRegistrationAndApprovingNeedsAModalityAndASpeciality()
    {
        await using var db = await Fixture.CreateAsync(emailsOn: true);
        var person = await db.RegisterAsync("maybe", "Medical_Student");

        Assert.False((await db.Service.DecideAccessAsync(person.Id, AccessDecision.Approve, "orthopedics", "", "", true, "admin-id")).Released);
        Assert.False((await db.Service.DecideAccessAsync(person.Id, AccessDecision.Approve, "", "", "ct", true, "admin-id")).Released);
        Assert.False((await db.Service.DecideAccessAsync(person.Id, AccessDecision.ChangeImages, "orthopedics", "", "ct", true, "admin-id")).Released);

        var rejected = await db.Service.DecideAccessAsync(person.Id, AccessDecision.Reject, null, null, null, emailThem: true, "admin-id");
        Assert.True(rejected.Released, rejected.Message);
        db.Context.ChangeTracker.Clear();
        Assert.Equal(ParticipantAccess.Rejected, (await db.Context.Users.SingleAsync(user => user.Id == person.Id)).AccessStatus);
        Assert.Equal("Your registration", (await db.Context.Notifications.SingleAsync()).Title);

        // The study team can still change its mind.
        Assert.True((await db.Service.DecideAccessAsync(person.Id, AccessDecision.Approve, "orthopedics", "", "ct", emailThem: false, "admin-id")).Released);
        db.Context.ChangeTracker.Clear();
        Assert.Equal(ParticipantAccess.Approved, (await db.Context.Users.SingleAsync(user => user.Id == person.Id)).AccessStatus);
        Assert.Single(await db.Context.Notifications.ToListAsync());
        Assert.False((await db.Service.DecideAccessAsync("admin-id", AccessDecision.Approve, "orthopedics", "", "ct", true, "admin-id")).Released);
    }

    [Fact]
    public async Task WithEmailSwitchedOffNothingIsQueuedAndTheAdminIsTold()
    {
        await using var db = await Fixture.CreateAsync(emailsOn: false);
        var person = await db.RegisterAsync("quiet", "Professional");

        var result = await db.Service.DecideAccessAsync(person.Id, AccessDecision.Approve, "orthopedics", "", "ct", emailThem: true, "admin-id");

        Assert.True(result.Released);
        Assert.Contains("let them know yourself", result.Message);
        Assert.Empty(await db.Context.Notifications.ToListAsync());
    }

    [Fact]
    public async Task ChangingAnApprovedParticipantsImagesReleasesAnImageOutsideThem()
    {
        await using var db = await Fixture.CreateAsync(emailsOn: true);
        var person = await db.RegisterAsync("busy", "Professional", modality: "ct,x-ray");
        Assert.True((await db.Service.DecideAccessAsync(person.Id, AccessDecision.Approve, "orthopedics", "", "ct,x-ray", false, "admin-id")).Released);
        var repository = new MedDataRepository(db.Context);
        var (image, _) = await repository.GetNthMedDataBySpecialityAndPositionAsync("orthopedics", "professional", "", "ct,x-ray", person.Id);
        Assert.Equal(1, image?.Id);

        var result = await db.Service.DecideAccessAsync(person.Id, AccessDecision.ChangeImages, "orthopedics", "", "x-ray", true, "admin-id");

        Assert.True(result.Released, result.Message);
        db.Context.ChangeTracker.Clear();
        Assert.Null((await db.Context.MedDatas.SingleAsync(item => item.Id == 1)).LockedByUserId);
        Assert.Equal("x-ray", (await db.Context.Users.SingleAsync(user => user.Id == person.Id)).AllowedModality);
        Assert.Empty(await db.Context.Notifications.ToListAsync());
        Assert.Equal(["approve-access", "change-image-access"], await db.Context.AdminActions.OrderBy(item => item.Id).Select(item => item.Action).ToListAsync());
    }

    [Fact]
    public async Task AvailabilityIsCountedPerModalityLargestFirst()
    {
        await using var db = await Fixture.CreateAsync(emailsOn: false);
        var repository = new MedDataRepository(db.Context);
        var selection = ImageSelectionFilters.Parse("orthopedics", "", "ct,x-ray");

        var counts = await repository.CountAvailableByModalityAsync(selection, isStudent: false, "someone");

        Assert.Equal([("X-ray", 2), ("CT", 1)], counts);
        Assert.Equal(3, await repository.CountAvailableAsync(selection, false, "someone"));
        Assert.Empty(await repository.CountAvailableByModalityAsync(ImageSelectionFilters.Parse("orthopedics", "", ""), false, "someone"));
    }

    [Fact]
    public async Task ParticipantEmailsGoToTheParticipantAloneOrToTheTeamOnATestSite()
    {
        await using var db = await Fixture.CreateAsync(emailsOn: true);
        var person = await db.RegisterAsync("mail", "Professional");
        var now = DateTime.UtcNow;
        db.Context.Notifications.AddRange(
            AccessEmails.Rejected(person, now),
            new Notification { Key = "signup:x", Kind = Notification.Signup, Title = "Approval needed: Dr X (specialist)", Body = "<p>x</p>", CreatedAt = now },
            new Notification { Key = "access:bad", Kind = Notification.Participant, Recipient = "not an address", Title = "Your registration", Body = "", CreatedAt = now });
        await db.Context.SaveChangesAsync();
        var mailer = new Mailer();

        Assert.Equal(2, await Sender(db, mailer, redirect: "").SendAsync(now));

        Assert.Equal([["mail@hospital.example"], ["team@example.test"]], mailer.To);
        Assert.Equal(["CliniMark: Your registration", "CliniMark: Approval needed: Dr X (specialist)"], mailer.Subjects);
        Assert.Contains("Please don't reply", mailer.Bodies[0]);
        Assert.DoesNotContain("admin panel", mailer.Bodies[0], StringComparison.OrdinalIgnoreCase);
        var bad = await db.Context.Notifications.SingleAsync(item => item.Key == "access:bad");
        Assert.NotNull(bad.SentAt);
        Assert.Contains("no valid email address", bad.LastError);

        // A test site never writes to participants: the team gets the email, saying whom it was for.
        db.Context.Notifications.Add(AccessEmails.Rejected(person, now.AddSeconds(1)));
        await db.Context.SaveChangesAsync();
        var test = new Mailer();
        Assert.Equal(1, await Sender(db, test, redirect: "team@example.test").SendAsync(now.AddMinutes(2)));
        Assert.Equal([["team@example.test"]], test.To);
        Assert.Contains("this email was meant for mail@hospital.example", test.Bodies[0]);
    }

    [Fact]
    public async Task TheGateKeepsWaitingParticipantsOnTheWaitingPage()
    {
        await using var db = await Fixture.CreateAsync(emailsOn: false);
        var waiting = await db.RegisterAsync("waiting", "Professional");
        var approved = await db.RegisterAsync("approved", "Medical_Student");
        await db.Service.DecideAccessAsync(approved.Id, AccessDecision.Approve, "orthopedics", "", "ct", false, "admin-id");

        Assert.Equal((302, "/Identity/Awaiting", false), await GateAsync(db, waiting.Id, "Professional", "/Home/Professional", "text/html"));
        Assert.Equal((403, null, false), await GateAsync(db, waiting.Id, "Professional", "/study-images/1/a.webp", "image/webp"));
        Assert.Equal((403, null, false), await GateAsync(db, waiting.Id, "Professional", "/MedData/AddAnnotatedMedData", "application/json", "POST"));
        Assert.Equal((403, null, false), await GateAsync(db, waiting.Id, "Professional", "/Identity/Filters", "text/html", "POST"));
        foreach (var open in new[] { "/Identity/Awaiting", "/Identity/EndSession", "/identity/logout", "/Home/Error" })
            Assert.Equal((200, null, true), await GateAsync(db, waiting.Id, "Professional", open, "text/html"));
        Assert.Equal((200, null, true), await GateAsync(db, approved.Id, "Medical_Student", "/Home/Student", "text/html"));
        Assert.Equal((200, null, true), await GateAsync(db, "admin-id", "Admin", "/Admin", "text/html"));
        Assert.Equal((200, null, true), await GateAsync(db, null, null, "/Identity/Login", "text/html"));
        // A deleted account has no status, so nothing opens.
        Assert.Equal((302, "/Identity/Awaiting", false), await GateAsync(db, "gone", "Professional", "/Home/Professional", "text/html"));
    }

    [Fact]
    public async Task SignupWaitsButAccountsTheStudyTeamCreatesAreApproved()
    {
        await using var db = await Fixture.CreateAsync(emailsOn: false);
        var identity = new IdentityService(db.Users, db.Provider.GetRequiredService<SignInManager<User>>());

        var signup = new User { Email = "self@hospital.example", UserName = "self@hospital.example", ImageModality = "ct" };
        Assert.True((await identity.SignupAsync(signup, "PersonalPassword1!", "Professional")).Succeeded);
        var created = new User { Email = "made@hospital.example", UserName = "made@hospital.example", ImageModality = "ct" };
        Assert.True((await identity.CreateParticipantAsync(created, "Professional")).Succeeded);
        Assert.True((await identity.CreateAdminAsync("second.admin@hospital.example")).Succeeded);

        db.Context.ChangeTracker.Clear();
        var status = await db.Context.Users.ToDictionaryAsync(user => user.Email!, user => user.AccessStatus);
        Assert.Equal(ParticipantAccess.Pending, status["self@hospital.example"]);
        Assert.Equal(ParticipantAccess.Approved, status["made@hospital.example"]);
        Assert.Equal(ParticipantAccess.Approved, status["second.admin@hospital.example"]);
    }

    private static async Task<(int Status, string? Location, bool Passed)> GateAsync(Fixture db, string? userId, string? role, string path, string accept, string method = "GET")
    {
        using var scope = db.Provider.CreateScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Path = path;
        context.Request.Method = method;
        context.Request.Headers.Accept = accept;
        context.Response.Body = new MemoryStream();
        if (userId != null)
        {
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId) };
            if (role != null) claims.Add(new Claim(ClaimTypes.Role, role));
            context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        }
        var passed = false;
        await ParticipantAccessGate.InvokeAsync(context, () => { passed = true; return Task.CompletedTask; });
        var location = context.Response.Headers.Location.ToString();
        return (context.Response.StatusCode, location.Length == 0 ? null : location, passed);
    }

    private static NotificationSender Sender(Fixture db, INotificationMailer mailer, string redirect) => new(db.Context, mailer,
        Options.Create(new NotificationOptions { Enabled = true, Recipients = "team@example.test", ParticipantEmailsTo = redirect }),
        NullLogger<NotificationSender>.Instance);

    private sealed class Mailer : INotificationMailer
    {
        public List<IReadOnlyList<string>> To { get; } = [];
        public List<string> Subjects { get; } = [];
        public List<string> Bodies { get; } = [];
        public bool IsConfigured => true;

        public Task SendAsync(IReadOnlyList<string> to, string subject, string html, CancellationToken cancellationToken)
        {
            To.Add(to);
            Subjects.Add(subject);
            Bodies.Add(html);
            return Task.CompletedTask;
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection connection;
        private readonly IServiceScope scope;
        public ServiceProvider Provider { get; }
        public MedDataDbContext Context { get; }
        public UserManager<User> Users { get; }
        public ParticipantAdminService Service { get; }

        private Fixture(SqliteConnection connection, ServiceProvider provider, bool emailsOn)
        {
            this.connection = connection;
            Provider = provider;
            scope = provider.CreateScope();
            Context = scope.ServiceProvider.GetRequiredService<MedDataDbContext>();
            Users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            Service = new ParticipantAdminService(Context, Users, Options.Create(new NotificationOptions
            {
                Enabled = emailsOn, Recipients = "team@example.test", SiteUrl = "https://clinimark.example"
            }), new Mailer());
        }

        public static async Task<Fixture> CreateAsync(bool emailsOn)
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
            var provider = services.BuildServiceProvider();
            var fixture = new Fixture(connection, provider, emailsOn);
            await fixture.Context.Database.EnsureCreatedAsync();
            var roles = fixture.scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            foreach (var role in new[] { "Professional", "Medical_Student", "Admin" }) await roles.CreateAsync(new IdentityRole(role));
            var admin = new User { Id = "admin-id", Email = "admin@hospital.example", UserName = "admin@hospital.example", AccessStatus = ParticipantAccess.Approved };
            await fixture.Users.CreateAsync(admin, "AdminPassword1!");
            await fixture.Users.AddToRoleAsync(admin, "Admin");
            fixture.Context.MedDatas.AddRange(
                Image(1, "CT"), Image(2, "X-ray"), Image(3, "X-ray"),
                new MedData { Id = 4, ImageUrl = "https://images.example.test/4.png", Speciality = "Cardiology", Modality = "CT", BodyRegion = "Chest" });
            fixture.Context.MedDataKeywords.AddRange(Enumerable.Range(1, 4).Select(id => new MedDataKeyword { MedDataId = id, Keyword = "fracture" }));
            await fixture.Context.SaveChangesAsync();
            return fixture;

            static MedData Image(int id, string modality) => new()
            {
                Id = id, ImageUrl = $"https://images.example.test/{id}.png", Speciality = "Orthopedics", Modality = modality, BodyRegion = "Spine"
            };
        }

        // As the sign-up page does it: a new account in a participant role, waiting for approval.
        public async Task<User> RegisterAsync(string id, string role, string modality = "ct", string speciality = "orthopedics")
        {
            var user = new User
            {
                Id = id, Email = id + "@hospital.example", UserName = id + "@hospital.example", FullName = "Dr " + id,
                Speciality = speciality, BodyRegion = "", ImageModality = modality, CreatedAt = DateTime.UtcNow
            };
            Assert.True((await Users.CreateAsync(user, "PersonalPassword1!")).Succeeded);
            Assert.True((await Users.AddToRoleAsync(user, role)).Succeeded);
            return user;
        }

        public async ValueTask DisposeAsync()
        {
            scope.Dispose();
            await Provider.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
