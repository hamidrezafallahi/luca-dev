using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    public partial class AddPaymentWebhookInbox : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(name: "LastReconciledAt", table: "Payment",
                type: "timestamp with time zone", nullable: true);
            migrationBuilder.CreateTable(name: "PaymentWebhookEvents", columns: table => new
            {
                ProviderCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                MerchantIdentity = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Environment = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                EventId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                EventType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ProviderPaymentId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ExternalOrderId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            }, constraints: table => table.PrimaryKey("PK_PaymentWebhookEvents",
                x => new { x.ProviderCode, x.MerchantIdentity, x.Environment, x.EventId }));
            migrationBuilder.CreateIndex(name: "IX_PaymentWebhookEvents_ProcessedAt_NextAttemptAt",
                table: "PaymentWebhookEvents", columns: new[] { "ProcessedAt", "NextAttemptAt" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "PaymentWebhookEvents") OR
                       EXISTS (SELECT 1 FROM "Payment" WHERE "LastReconciledAt" IS NOT NULL OR "ReconciliationState" IN (6, 7)) THEN
                        RAISE EXCEPTION 'Payment webhook or reservation evidence exists; reconcile before rollback';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(name: "PaymentWebhookEvents");
            migrationBuilder.DropColumn(name: "LastReconciledAt", table: "Payment");
        }
    }
}
