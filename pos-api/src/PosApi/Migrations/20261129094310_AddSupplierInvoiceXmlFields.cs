using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PosApi.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierInvoiceXmlFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "InvoiceDate",
                table: "SupplierInvoices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InvoiceNumber",
                table: "SupplierInvoices",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InvoiceSeries",
                table: "SupplierInvoices",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SellerName",
                table: "SupplierInvoices",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SellerTaxCode",
                table: "SupplierInvoices",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalAmount",
                table: "SupplierInvoices",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalTax",
                table: "SupplierInvoices",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierInvoices_SellerTaxCode_InvoiceSeries_InvoiceNumber",
                table: "SupplierInvoices",
                columns: new[] { "SellerTaxCode", "InvoiceSeries", "InvoiceNumber" },
                unique: true,
                filter: "\"SellerTaxCode\" IS NOT NULL AND \"InvoiceSeries\" IS NOT NULL AND \"InvoiceNumber\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SupplierInvoices_SellerTaxCode_InvoiceSeries_InvoiceNumber",
                table: "SupplierInvoices");

            migrationBuilder.DropColumn(
                name: "InvoiceDate",
                table: "SupplierInvoices");

            migrationBuilder.DropColumn(
                name: "InvoiceNumber",
                table: "SupplierInvoices");

            migrationBuilder.DropColumn(
                name: "InvoiceSeries",
                table: "SupplierInvoices");

            migrationBuilder.DropColumn(
                name: "SellerName",
                table: "SupplierInvoices");

            migrationBuilder.DropColumn(
                name: "SellerTaxCode",
                table: "SupplierInvoices");

            migrationBuilder.DropColumn(
                name: "TotalAmount",
                table: "SupplierInvoices");

            migrationBuilder.DropColumn(
                name: "TotalTax",
                table: "SupplierInvoices");
        }
    }
}
