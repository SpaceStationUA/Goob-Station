// SPDX-License-Identifier: AGPL-3.0-or-later

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Content.Server.Database.Migrations.Postgres;

[DbContext(typeof(PostgresServerDbContext))]
[Migration("20261223190001_PirateInstallationBans")]
public sealed class PirateInstallationBans : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte[]>("pirate_installation_hash", "connection_log", nullable: true);
        migrationBuilder.CreateIndex("IX_connection_log_pirate_installation_hash", "connection_log", "pirate_installation_hash");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_connection_log_pirate_installation_hash", "connection_log");
        migrationBuilder.DropColumn("pirate_installation_hash", "connection_log");
    }
}
