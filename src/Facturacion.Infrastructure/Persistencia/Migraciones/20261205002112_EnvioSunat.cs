using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Facturacion.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class EnvioSunat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "Cdr",
                table: "comprobantes",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodigoRespuestaSunat",
                table: "comprobantes",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescripcionRespuestaSunat",
                table: "comprobantes",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FechaRespuestaSunat",
                table: "comprobantes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IntentosEnvio",
                table: "comprobantes",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "ObservacionesSunat",
                table: "comprobantes",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ProximoIntento",
                table: "comprobantes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_comprobantes_Estado_ProximoIntento",
                table: "comprobantes",
                columns: new[] { "Estado", "ProximoIntento" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_comprobantes_Estado_ProximoIntento",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "Cdr",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "CodigoRespuestaSunat",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "DescripcionRespuestaSunat",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "FechaRespuestaSunat",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "IntentosEnvio",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "ObservacionesSunat",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "ProximoIntento",
                table: "comprobantes");
        }
    }
}
