using CliniMark.Core.Models;
using CliniMark.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CliniMark.Tests;

/// <summary>The release migration for approvals, run on PostgreSQL as the live database will run it.</summary>
public sealed class PostgreSqlAccessMigrationTests
{
    private const string Before = "20261126185212_AddImageComments";

    [PostgreSqlFact]
    [Trait("Category", "PostgreSQL")]
    public async Task EveryExistingAccountKeepsItsAccessAndANewOneWaits()
    {
        var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("CLINIMARK_TEST_POSTGRES_CONNECTION")!);
        Assert.StartsWith("clinimark_audit_", builder.Database);
        Assert.Contains(builder.Host, new[] { "localhost", "127.0.0.1", "::1" });
        var schema = "audit_access_" + Guid.NewGuid().ToString("N");
        await using var setup = new NpgsqlConnection(builder.ConnectionString);
        await setup.OpenAsync();
        await Execute(setup, $"CREATE SCHEMA \"{schema}\"");
        builder.SearchPath = schema;
        var options = new DbContextOptionsBuilder<MedDataDbContext>()
            .UseNpgsql(builder.ConnectionString, npgsql => npgsql.MigrationsAssembly("CliniMark.Presentation")
                .MigrationsHistoryTable("__EFMigrationsHistory", schema)).Options;
        try
        {
            await using var context = new MedDataDbContext(options);
            var migrator = context.GetService<IMigrator>();
            await migrator.MigrateAsync(Before);
            await using (var connection = new NpgsqlConnection(builder.ConnectionString))
            {
                await connection.OpenAsync();
                foreach (var id in new[] { "specialist", "student" })
                    await Execute(connection, "INSERT INTO \"AspNetUsers\" (\"Id\", \"EmailConfirmed\", \"PhoneNumberConfirmed\", \"TwoFactorEnabled\", " +
                        $"\"LockoutEnabled\", \"AccessFailedCount\", \"ClinicalExperience\") VALUES ('{id}', true, false, false, true, 0, 0)");
            }

            await migrator.MigrateAsync();

            await using (var connection = new NpgsqlConnection(builder.ConnectionString))
            {
                await connection.OpenAsync();
                // A row written without a status (for example by the previous app version during the release) waits.
                await Execute(connection, "INSERT INTO \"AspNetUsers\" (\"Id\", \"EmailConfirmed\", \"PhoneNumberConfirmed\", \"TwoFactorEnabled\", " +
                    "\"LockoutEnabled\", \"AccessFailedCount\", \"ClinicalExperience\") VALUES ('later', true, false, false, true, 0, 0)");
            }
            var status = await context.Users.AsNoTracking().ToDictionaryAsync(user => user.Id, user => (user.AccessStatus, user.AccessDecidedAt, user.AllowedModality));
            Assert.Equal((ParticipantAccess.Approved, (DateTime?)null, (string?)null), status["specialist"]);
            Assert.Equal((ParticipantAccess.Approved, (DateTime?)null, (string?)null), status["student"]);
            Assert.Equal(ParticipantAccess.Pending, status["later"].AccessStatus);
            Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        }
        finally
        {
            await Execute(setup, $"DROP SCHEMA \"{schema}\" CASCADE");
        }
    }

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
