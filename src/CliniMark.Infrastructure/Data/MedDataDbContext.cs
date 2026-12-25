using CliniMark.Core.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace CliniMark.Infrastructure.Data;

public class MedDataDbContext : IdentityDbContext<User, IdentityRole, string>
{
    public MedDataDbContext(DbContextOptions<MedDataDbContext> options) : base(options)
    {
    }

    public DbSet<MedData> MedDatas => Set<MedData>();
    public DbSet<MedDataKeyword> MedDataKeywords => Set<MedDataKeyword>();
    public DbSet<AnnotatedMedData> AnnotatedMedDatas => Set<AnnotatedMedData>();
    public DbSet<AnnotatedByStudentsMedData> AnnotatedByStudentsMedDatas => Set<AnnotatedByStudentsMedData>();
    public DbSet<AdminAction> AdminActions => Set<AdminAction>();
    public DbSet<ProblemReport> ProblemReports => Set<ProblemReport>();
    public DbSet<CustomAnnotation> CustomAnnotations => Set<CustomAnnotation>();
    public DbSet<MetadataCheck> MetadataChecks => Set<MetadataCheck>();
    public DbSet<ImageSkip> ImageSkips => Set<ImageSkip>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<SignIn> SignIns => Set<SignIn>();
    public DbSet<ImageTime> ImageTimes => Set<ImageTime>();
    public DbSet<AnswerRevision> AnswerRevisions => Set<AnswerRevision>();
    public DbSet<ImageComment> ImageComments => Set<ImageComment>();
    public DbSet<ParticipantPriority> ParticipantPriorities => Set<ParticipantPriority>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<MedData>()
            .Property(medData => medData.Id)
            .ValueGeneratedNever();

        modelBuilder.Entity<MedDataKeyword>()
            .HasOne(medDataKeyword => medDataKeyword.MedData)
            .WithMany(medData => medData.MedDataKeywords)
            .HasForeignKey(medDataKeyword => medDataKeyword.MedDataId);

        modelBuilder.Entity<MedData>()
            .Property(medData => medData.IsAnnotated)
            .HasDefaultValue(false);

        // Lock lookups run on every annotation page load; result lookups back the admin panel and exports.
        modelBuilder.Entity<MedData>().HasIndex(medData => medData.LockedByUserId);
        modelBuilder.Entity<MedData>().HasIndex(medData => medData.LockedByStudentUserId);
        modelBuilder.Entity<AnnotatedMedData>().HasIndex(annotation => annotation.MedDataId);
        modelBuilder.Entity<AnnotatedMedData>().HasIndex(annotation => annotation.Email);
        modelBuilder.Entity<AnnotatedMedData>().HasIndex(annotation => annotation.CreatedAt);
        modelBuilder.Entity<AnnotatedByStudentsMedData>().HasIndex(annotation => annotation.MedDataId);
        modelBuilder.Entity<AnnotatedByStudentsMedData>().HasIndex(annotation => annotation.CreatedAt);
        modelBuilder.Entity<AdminAction>().HasIndex(action => action.At);
        modelBuilder.Entity<ProblemReport>().HasIndex(report => report.CreatedAt);
        modelBuilder.Entity<ProblemReport>().HasIndex(report => report.ResolvedAt);
        modelBuilder.Entity<CustomAnnotation>().HasIndex(custom => custom.MedDataId);
        modelBuilder.Entity<CustomAnnotation>().HasIndex(custom => custom.CreatedAt);
        modelBuilder.Entity<MetadataCheck>().HasIndex(check => new { check.MedDataId, check.UserId, check.Field }).IsUnique();
        modelBuilder.Entity<MetadataCheck>().HasIndex(check => check.IsNewValue);
        modelBuilder.Entity<ImageSkip>().HasIndex(skip => new { skip.MedDataId, skip.UserId }).IsUnique();
        modelBuilder.Entity<AnswerRevision>().HasOne<AnnotatedMedData>().WithMany().HasForeignKey(revision => revision.AnswerId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<AnswerRevision>().HasIndex(revision => revision.MedDataId);
        modelBuilder.Entity<AnswerRevision>().HasIndex(revision => revision.RevisedAt);
        modelBuilder.Entity<ImageComment>().HasIndex(comment => new { comment.MedDataId, comment.UserId }).IsUnique();
        modelBuilder.Entity<ImageComment>().HasIndex(comment => comment.UpdatedAt);
        modelBuilder.Entity<Notification>().HasIndex(notification => notification.Key).IsUnique();
        modelBuilder.Entity<Notification>().HasIndex(notification => notification.SentAt);
        modelBuilder.Entity<Notification>().Property(notification => notification.Key).HasMaxLength(200);
        modelBuilder.Entity<Notification>().Property(notification => notification.Kind).HasMaxLength(20);
        modelBuilder.Entity<Notification>().Property(notification => notification.Recipient).HasMaxLength(256);
        // A row inserted without a status waits for approval; the migration approved every account that existed before.
        modelBuilder.Entity<User>().Property(user => user.AccessStatus).HasMaxLength(16).HasDefaultValue(ParticipantAccess.Pending);
        modelBuilder.Entity<User>().Property(user => user.AccessDecidedBy).HasMaxLength(450);
        modelBuilder.Entity<User>().HasIndex(user => user.AccessStatus);
        modelBuilder.Entity<SignIn>().HasIndex(signIn => new { signIn.UserId, signIn.At });
        modelBuilder.Entity<SignIn>().HasIndex(signIn => signIn.At);
        modelBuilder.Entity<ImageTime>().HasIndex(time => time.ViewId).IsUnique();
        modelBuilder.Entity<ImageTime>().HasIndex(time => new { time.UserId, time.MedDataId });
        modelBuilder.Entity<ParticipantPriority>().HasIndex(priority => new { priority.UserId, priority.Position });
        modelBuilder.Entity<ParticipantPriority>().Property(priority => priority.UserId).HasMaxLength(450);
        modelBuilder.Entity<ParticipantPriority>().Ignore(priority => priority.Modalities).Ignore(priority => priority.Specialities)
            .Ignore(priority => priority.BodyRegions);
    }
}
