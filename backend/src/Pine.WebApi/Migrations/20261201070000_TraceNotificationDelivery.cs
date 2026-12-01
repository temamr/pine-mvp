using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Pine.WebApi.Migrations;

[DbContext(typeof(PineDb))]
[Migration("20261201070000_TraceNotificationDelivery")]
public sealed class TraceNotificationDelivery : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION pine_signal_notification() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE parent text;
            BEGIN
                IF TG_OP = 'INSERT' THEN
                    SELECT "TraceParent" INTO parent FROM "Jobs" WHERE "Id" = NEW."Id";
                END IF;
                PERFORM pg_notify('pine_notifications_changed',
                    jsonb_build_object('UserId', NEW."UserId", 'EventId', CASE WHEN TG_OP = 'INSERT' THEN NEW."Id" ELSE '00000000-0000-0000-0000-000000000000'::uuid END, 'TraceParent', parent)::text);
                RETURN NEW;
            END;
            $$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE OR REPLACE FUNCTION pine_signal_notification() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                PERFORM pg_notify('pine_notifications_changed', NEW."UserId"::text);
                RETURN NEW;
            END;
            $$;
            """);
    }
}
