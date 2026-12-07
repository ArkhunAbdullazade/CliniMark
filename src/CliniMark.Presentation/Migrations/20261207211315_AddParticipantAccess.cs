using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CliniMark.Presentation.Migrations
{
    /// <inheritdoc />
    public partial class AddParticipantAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Recipient",
                table: "Notifications",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AccessDecidedAt",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccessDecidedBy",
                table: "AspNetUsers",
                type: "character varying(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AccessStatus",
                table: "AspNetUsers",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "pending");

            // Everyone who already had an account keeps their access: approvals apply to registrations from now on.
            // Their decision date stays empty, which the admin panel shows as "approved before approvals began".
            migrationBuilder.Sql("UPDATE \"AspNetUsers\" SET \"AccessStatus\" = 'approved';");

            migrationBuilder.AddColumn<string>(
                name: "AllowedBodyRegion",
                table: "AspNetUsers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AllowedModality",
                table: "AspNetUsers",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AllowedSpeciality",
                table: "AspNetUsers",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_AccessStatus",
                table: "AspNetUsers",
                column: "AccessStatus");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_AccessStatus",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "Recipient",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "AccessDecidedAt",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "AccessDecidedBy",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "AccessStatus",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "AllowedBodyRegion",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "AllowedModality",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "AllowedSpeciality",
                table: "AspNetUsers");
        }
    }
}
