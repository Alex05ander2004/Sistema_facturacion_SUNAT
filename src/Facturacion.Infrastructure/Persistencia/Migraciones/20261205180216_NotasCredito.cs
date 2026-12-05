using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Facturacion.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class NotasCredito : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MotivoNota",
                table: "comprobantes",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ReferenciaFecha",
                table: "comprobantes",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReferenciaId",
                table: "comprobantes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReferenciaNumero",
                table: "comprobantes",
                type: "character varying(13)",
                maxLength: 13,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReferenciaTipo",
                table: "comprobantes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SustentoNota",
                table: "comprobantes",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OrdenOriginal",
                table: "comprobante_lineas",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_comprobantes_ReferenciaId",
                table: "comprobantes",
                column: "ReferenciaId");

            migrationBuilder.AddForeignKey(
                name: "FK_comprobantes_comprobantes_ReferenciaId",
                table: "comprobantes",
                column: "ReferenciaId",
                principalTable: "comprobantes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Series de notas para una base que ya tiene datos. En una base nueva no hay emisor
            // todavía y las crea DatosDemo (o quien configure la empresa).
            migrationBuilder.Sql("""
                INSERT INTO series ("Tipo", "Codigo", "UltimoCorrelativo")
                SELECT 7, v.codigo, 0 FROM (VALUES ('FC01'), ('BC01')) AS v(codigo)
                WHERE EXISTS (SELECT 1 FROM emisores)
                ON CONFLICT ("Codigo") DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM series WHERE "Tipo" = 7 AND "UltimoCorrelativo" = 0;""");

            migrationBuilder.DropForeignKey(
                name: "FK_comprobantes_comprobantes_ReferenciaId",
                table: "comprobantes");

            migrationBuilder.DropIndex(
                name: "IX_comprobantes_ReferenciaId",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "MotivoNota",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "ReferenciaFecha",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "ReferenciaId",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "ReferenciaNumero",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "ReferenciaTipo",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "SustentoNota",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "OrdenOriginal",
                table: "comprobante_lineas");
        }
    }
}
