using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    public partial class AddPaymentReconciliationEvidence : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "GatewayAuthority", table: "Payment",
                type: "character varying(200)", maxLength: 200, nullable: true);
            migrationBuilder.AddColumn<string>(
                name: "GatewayReference", table: "Payment",
                type: "character varying(200)", maxLength: 200, nullable: true);
            migrationBuilder.AddColumn<bool>(
                name: "CouponReservationHeld", table: "Orders",
                type: "boolean", nullable: true);
            migrationBuilder.CreateIndex(name: "IX_Payment_GatewayAuthority",
                table: "Payment", column: "GatewayAuthority", unique: true);
            migrationBuilder.CreateIndex(name: "IX_Payment_GatewayReference",
                table: "Payment", column: "GatewayReference", unique: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Dropping reconciliation evidence from live rows is not a safe rollback.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "Payment" WHERE "GatewayAuthority" IS NOT NULL OR "GatewayReference" IS NOT NULL OR "Status" = 5)
                       OR EXISTS (SELECT 1 FROM "Orders" WHERE "CouponReservationHeld" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Payment evidence exists; reconcile before schema rollback';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropIndex(name: "IX_Payment_GatewayAuthority", table: "Payment");
            migrationBuilder.DropIndex(name: "IX_Payment_GatewayReference", table: "Payment");
            migrationBuilder.DropColumn(name: "GatewayAuthority", table: "Payment");
            migrationBuilder.DropColumn(name: "GatewayReference", table: "Payment");
            migrationBuilder.DropColumn(name: "CouponReservationHeld", table: "Orders");
        }
    }
}
