using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CliniMark.Presentation.Migrations
{
    /// <inheritdoc />
    public partial class AddOutlineCopiedFrom : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OutlineCopiedFrom",
                table: "AnswerRevisions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OutlineCopiedFrom",
                table: "AnnotatedMedDatas",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "OutlineCopiedFrom",
                table: "AnswerRevisions");

            migrationBuilder.DropColumn(
                name: "OutlineCopiedFrom",
                table: "AnnotatedMedDatas");
        }
    }
}
