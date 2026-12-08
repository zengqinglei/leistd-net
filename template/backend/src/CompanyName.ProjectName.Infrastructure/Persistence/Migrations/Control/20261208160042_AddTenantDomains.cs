using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CompanyName.ProjectName.Infrastructure.Persistence.Migrations.Control
{
    /// <inheritdoc />
    public partial class AddTenantDomains : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TenantDomainRecord",
                schema: "companyname-projectname",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(253)", maxLength: 253, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TenantDomainRecord", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TenantDomainRecord_TenantRecord_TenantId",
                        column: x => x.TenantId,
                        principalSchema: "companyname-projectname",
                        principalTable: "TenantRecord",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TenantDomainRecord_Lookup",
                schema: "companyname-projectname",
                table: "TenantDomainRecord",
                columns: new[] { "Kind", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_TenantDomainRecord_SiteHost",
                schema: "companyname-projectname",
                table: "TenantDomainRecord",
                columns: new[] { "Kind", "Name" },
                unique: true,
                filter: "\"Kind\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_TenantDomainRecord_Tenant",
                schema: "companyname-projectname",
                table: "TenantDomainRecord",
                columns: new[] { "TenantId", "Kind", "Name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TenantDomainRecord",
                schema: "companyname-projectname");
        }
    }
}
