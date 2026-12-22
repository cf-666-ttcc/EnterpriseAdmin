using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Partitioning;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnterpriseAdmin.Api.Data.FrameworkMigrations
{
    /// <inheritdoc />
    public partial class FrameworkAddPartitionedSystemEventLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            LoggingPartitionMigrationSql.CreateSystemEventLogTable(migrationBuilder);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP TABLE IF EXISTS "log_system_events" CASCADE;""");
        }
    }
}
