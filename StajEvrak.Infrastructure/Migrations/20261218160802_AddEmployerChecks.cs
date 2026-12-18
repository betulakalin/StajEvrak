gusing Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StajEvrak.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployerChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ApprovalsEmpty",
                table: "Ek16Data",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmployerEmail",
                table: "Ek16Data",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmployerName",
                table: "Ek16Data",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmployerPhone",
                table: "Ek16Data",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmployerTitle",
                table: "Ek16Data",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "HasStamp",
                table: "Ek16Data",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ApprovalsEmpty",
                table: "Ek16Data");

            migrationBuilder.DropColumn(
                name: "EmployerEmail",
                table: "Ek16Data");

            migrationBuilder.DropColumn(
                name: "EmployerName",
                table: "Ek16Data");

            migrationBuilder.DropColumn(
                name: "EmployerPhone",
                table: "Ek16Data");

            migrationBuilder.DropColumn(
                name: "EmployerTitle",
                table: "Ek16Data");

            migrationBuilder.DropColumn(
                name: "HasStamp",
                table: "Ek16Data");
        }
    }
}
