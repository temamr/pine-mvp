using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Pine.WebApi.Migrations;

[DbContext(typeof(PineDb))]
[Migration("20261201062000_NotifyRealtime")]
public sealed class NotifyRealtime : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE FUNCTION pine_signal_notification() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                PERFORM pg_notify('pine_notifications_changed', NEW."UserId"::text);
                RETURN NEW;
            END;
            $$;

            CREATE TRIGGER pine_notifications_changed
            AFTER INSERT OR UPDATE OF "ReadAt" ON "Notifications"
            FOR EACH ROW EXECUTE FUNCTION pine_signal_notification();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER pine_notifications_changed ON "Notifications";
            DROP FUNCTION pine_signal_notification();
            """);
    }
}
