using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Facturacion.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class FacturasAlCredito : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FormaPago",
                table: "comprobantes",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Contado");

            migrationBuilder.CreateTable(
                name: "comprobante_cuotas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Numero = table.Column<int>(type: "integer", nullable: false),
                    Monto = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Vencimiento = table.Column<DateOnly>(type: "date", nullable: false),
                    FechaCobro = table.Column<DateOnly>(type: "date", nullable: true),
                    ComprobanteId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_comprobante_cuotas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_comprobante_cuotas_comprobantes_ComprobanteId",
                        column: x => x.ComprobanteId,
                        principalTable: "comprobantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_comprobante_cuotas_ComprobanteId",
                table: "comprobante_cuotas",
                column: "ComprobanteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "comprobante_cuotas");

            migrationBuilder.DropColumn(
                name: "FormaPago",
                table: "comprobantes");
        }
    }
}
