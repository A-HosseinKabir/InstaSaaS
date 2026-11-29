using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InstaSaaS.Api.Migrations
{
    /// <inheritdoc />
    public partial class InboxV2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SendSeen",
                table: "InstagramAccounts",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsPinned",
                table: "Conversations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsStarred",
                table: "Conversations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "SeenAt",
                table: "Conversations",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SendSeen",
                table: "InstagramAccounts");

            migrationBuilder.DropColumn(
                name: "IsPinned",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "IsStarred",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "SeenAt",
                table: "Conversations");
        }
    }
}
