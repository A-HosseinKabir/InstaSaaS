using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InstaSaaS.Api.Migrations
{
    /// <inheritdoc />
    public partial class TenantPlanSnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PlanSnapshot",
                table: "Tenants",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PlanSnapshot",
                table: "Tenants");
        }
    }
}
