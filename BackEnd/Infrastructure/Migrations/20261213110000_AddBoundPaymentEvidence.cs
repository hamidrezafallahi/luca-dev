using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    public partial class AddBoundPaymentEvidence : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "ProviderCode", table: "Payment",
                type: "character varying(50)", maxLength: 50, nullable: true);
            migrationBuilder.AddColumn<string>(name: "MerchantIdentity", table: "Payment",
                type: "character varying(200)", maxLength: 200, nullable: true);
            migrationBuilder.AddColumn<string>(name: "ProviderEnvironment", table: "Payment",
                type: "character varying(16)", maxLength: 16, nullable: true);
            migrationBuilder.AddColumn<string>(name: "ExternalOrderId", table: "Payment",
                type: "character varying(100)", maxLength: 100, nullable: true);
            migrationBuilder.AddColumn<string>(name: "ProviderPaymentId", table: "Payment",
                type: "character varying(200)", maxLength: 200, nullable: true);
            migrationBuilder.AddColumn<string>(name: "ProviderPaymentUrl", table: "Payment",
                type: "character varying(500)", maxLength: 500, nullable: true);
            migrationBuilder.AddColumn<string>(name: "RequestedFeePayer", table: "Payment",
                type: "character varying(16)", maxLength: 16, nullable: true);
            migrationBuilder.AddColumn<decimal>(name: "ActualPayableAmount", table: "Payment",
                type: "decimal(18,2)", nullable: true);
            migrationBuilder.AddColumn<decimal>(name: "ProviderFee", table: "Payment",
                type: "decimal(18,2)", nullable: true);
            migrationBuilder.AddColumn<decimal>(name: "UniqueAmountAdjustment", table: "Payment",
                type: "decimal(18,2)", nullable: true);
            migrationBuilder.AddColumn<DateTimeOffset>(name: "ProviderCreatedAt", table: "Payment",
                type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<DateTimeOffset>(name: "ProviderExpiresAt", table: "Payment",
                type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<DateTimeOffset>(name: "ProviderPaidAt", table: "Payment",
                type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<DateTimeOffset>(name: "ProviderVerifiedAt", table: "Payment",
                type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<string>(name: "ConfirmationSource", table: "Payment",
                type: "character varying(32)", maxLength: 32, nullable: true);
            migrationBuilder.AddColumn<int>(name: "ReconciliationState", table: "Payment",
                type: "integer", nullable: true);
            migrationBuilder.CreateIndex(name: "IX_Payment_ProviderExternalOrder", table: "Payment",
                columns: new[] { "ProviderCode", "MerchantIdentity", "ProviderEnvironment", "ExternalOrderId" }, unique: true);
            migrationBuilder.CreateIndex(name: "IX_Payment_ProviderPaymentId", table: "Payment",
                columns: new[] { "ProviderCode", "MerchantIdentity", "ProviderEnvironment", "ProviderPaymentId" }, unique: true);
            migrationBuilder.AddCheckConstraint(name: "CK_Payment_ProviderBinding", table: "Payment",
                sql: "(\"ProviderCode\" IS NULL AND \"MerchantIdentity\" IS NULL AND \"ProviderEnvironment\" IS NULL AND \"ExternalOrderId\" IS NULL AND \"RequestedFeePayer\" IS NULL AND \"ReconciliationState\" IS NULL AND \"ProviderPaymentId\" IS NULL AND \"ProviderPaymentUrl\" IS NULL AND \"ActualPayableAmount\" IS NULL AND \"ProviderFee\" IS NULL AND \"UniqueAmountAdjustment\" IS NULL AND \"ProviderCreatedAt\" IS NULL AND \"ProviderExpiresAt\" IS NULL AND \"ProviderPaidAt\" IS NULL AND \"ProviderVerifiedAt\" IS NULL AND \"ConfirmationSource\" IS NULL) OR (\"ProviderCode\" IS NOT NULL AND \"MerchantIdentity\" IS NOT NULL AND \"ProviderEnvironment\" IS NOT NULL AND \"ExternalOrderId\" IS NOT NULL AND \"RequestedFeePayer\" IS NOT NULL AND \"ReconciliationState\" IS NOT NULL AND \"ProviderEnvironment\" IN ('test', 'live') AND \"RequestedFeePayer\" IN ('merchant', 'customer'))");
            migrationBuilder.AddCheckConstraint(name: "CK_Payment_ProviderEvidence", table: "Payment",
                sql: "(\"ProviderPaymentId\" IS NULL AND \"ProviderPaymentUrl\" IS NULL AND \"ActualPayableAmount\" IS NULL AND \"ProviderFee\" IS NULL AND \"UniqueAmountAdjustment\" IS NULL AND \"ProviderCreatedAt\" IS NULL AND \"ProviderExpiresAt\" IS NULL) OR (\"ProviderPaymentId\" IS NOT NULL AND \"ProviderPaymentUrl\" IS NOT NULL AND \"ActualPayableAmount\" IS NOT NULL AND \"ProviderFee\" IS NOT NULL AND \"UniqueAmountAdjustment\" IS NOT NULL AND \"ProviderCreatedAt\" IS NOT NULL AND \"ProviderExpiresAt\" IS NOT NULL AND \"ProviderCode\" IS NOT NULL AND \"ActualPayableAmount\" > 0 AND \"ProviderFee\" >= 0 AND \"UniqueAmountAdjustment\" >= 0 AND \"ActualPayableAmount\" = \"Amount\" + \"UniqueAmountAdjustment\" + CASE WHEN \"RequestedFeePayer\" = 'customer' THEN \"ProviderFee\" ELSE 0 END AND (\"ProviderEnvironment\" <> 'test' OR \"ProviderFee\" = 0) AND \"ProviderExpiresAt\" > \"ProviderCreatedAt\")");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM "Payment" WHERE "ProviderCode" IS NOT NULL OR "MerchantIdentity" IS NOT NULL OR "ProviderEnvironment" IS NOT NULL OR "ExternalOrderId" IS NOT NULL OR "ProviderPaymentId" IS NOT NULL OR "ProviderPaymentUrl" IS NOT NULL OR "RequestedFeePayer" IS NOT NULL OR "ActualPayableAmount" IS NOT NULL OR "ProviderFee" IS NOT NULL OR "UniqueAmountAdjustment" IS NOT NULL OR "ProviderCreatedAt" IS NOT NULL OR "ProviderExpiresAt" IS NOT NULL OR "ProviderPaidAt" IS NOT NULL OR "ProviderVerifiedAt" IS NOT NULL OR "ConfirmationSource" IS NOT NULL OR "ReconciliationState" IS NOT NULL) THEN
                        RAISE EXCEPTION 'Bound payment evidence exists; reconcile before schema rollback';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropCheckConstraint(name: "CK_Payment_ProviderBinding", table: "Payment");
            migrationBuilder.DropCheckConstraint(name: "CK_Payment_ProviderEvidence", table: "Payment");
            migrationBuilder.DropIndex(name: "IX_Payment_ProviderExternalOrder", table: "Payment");
            migrationBuilder.DropIndex(name: "IX_Payment_ProviderPaymentId", table: "Payment");
            migrationBuilder.DropColumn(name: "ProviderCode", table: "Payment");
            migrationBuilder.DropColumn(name: "MerchantIdentity", table: "Payment");
            migrationBuilder.DropColumn(name: "ProviderEnvironment", table: "Payment");
            migrationBuilder.DropColumn(name: "ExternalOrderId", table: "Payment");
            migrationBuilder.DropColumn(name: "ProviderPaymentId", table: "Payment");
            migrationBuilder.DropColumn(name: "ProviderPaymentUrl", table: "Payment");
            migrationBuilder.DropColumn(name: "RequestedFeePayer", table: "Payment");
            migrationBuilder.DropColumn(name: "ActualPayableAmount", table: "Payment");
            migrationBuilder.DropColumn(name: "ProviderFee", table: "Payment");
            migrationBuilder.DropColumn(name: "UniqueAmountAdjustment", table: "Payment");
            migrationBuilder.DropColumn(name: "ProviderCreatedAt", table: "Payment");
            migrationBuilder.DropColumn(name: "ProviderExpiresAt", table: "Payment");
            migrationBuilder.DropColumn(name: "ProviderPaidAt", table: "Payment");
            migrationBuilder.DropColumn(name: "ProviderVerifiedAt", table: "Payment");
            migrationBuilder.DropColumn(name: "ConfirmationSource", table: "Payment");
            migrationBuilder.DropColumn(name: "ReconciliationState", table: "Payment");
        }
    }
}
