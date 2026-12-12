#if (IncludeWebhooks)
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CompanyName.ProjectName.Infrastructure.Persistence.Migrations.Identity
{
    public partial class AddWebhookRecipients : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Recipient",
                schema: "companyname-projectname",
                table: "WebhookSubscription",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Recipient",
                schema: "companyname-projectname",
                table: "WebhookEvent",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_WebhookSubscription_TenantId_Recipient",
                schema: "companyname-projectname",
                table: "WebhookSubscription",
                columns: new[] { "TenantId", "Recipient" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WebhookSubscription_TenantId_Recipient",
                schema: "companyname-projectname",
                table: "WebhookSubscription");

            migrationBuilder.DropColumn(
                name: "Recipient",
                schema: "companyname-projectname",
                table: "WebhookSubscription");

            migrationBuilder.DropColumn(
                name: "Recipient",
                schema: "companyname-projectname",
                table: "WebhookEvent");
        }
    }
}
#endif
