// SPDX-License-Identifier: AGPL-3.0-or-later

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Content.Server.Database.Migrations.Postgres;

[DbContext(typeof(PostgresServerDbContext))]
[Migration("20261223200001_PirateFirstAccount")]
public sealed class PirateFirstAccount : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<short>("pirate_first_account_status", "connection_log", nullable: true);
        migrationBuilder.AddColumn<byte[]>("pirate_first_account_hash", "connection_log", nullable: true);
        migrationBuilder.CreateIndex("IX_connection_log_user_id_time", "connection_log", new[] { "user_id", "time" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_connection_log_user_id_time", "connection_log");
        migrationBuilder.DropColumn("pirate_first_account_hash", "connection_log");
        migrationBuilder.DropColumn("pirate_first_account_status", "connection_log");
    }
}
