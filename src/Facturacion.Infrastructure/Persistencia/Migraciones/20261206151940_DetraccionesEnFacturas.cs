using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Facturacion.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class DetraccionesEnFacturas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CuentaDetracciones",
                table: "emisores",
                type: "character varying(25)",
                maxLength: 25,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DetraccionCodigo",
                table: "comprobantes",
                type: "character(3)",
                fixedLength: true,
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DetraccionCuenta",
                table: "comprobantes",
                type: "character varying(25)",
                maxLength: 25,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DetraccionMonto",
                table: "comprobantes",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DetraccionPorcentaje",
                table: "comprobantes",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CuentaDetracciones",
                table: "emisores");

            migrationBuilder.DropColumn(
                name: "DetraccionCodigo",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "DetraccionCuenta",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "DetraccionMonto",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "DetraccionPorcentaje",
                table: "comprobantes");
        }
    }
}
