using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Facturacion.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class NotasDebito : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MotivoDebito",
                table: "comprobantes",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalInafecto",
                table: "comprobantes",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "Afectacion",
                table: "comprobante_lineas",
                type: "integer",
                nullable: false,
                // Catálogo 07, 10 = gravado: todas las líneas emitidas hasta ahora lo son.
                defaultValue: 10);

            // Series de notas de débito para una base que ya tiene datos (en una base nueva las crea DatosDemo).
            migrationBuilder.Sql("""
                INSERT INTO series ("Tipo", "Codigo", "UltimoCorrelativo")
                SELECT 8, v.codigo, 0 FROM (VALUES ('FD01'), ('BD01')) AS v(codigo)
                WHERE EXISTS (SELECT 1 FROM emisores)
                ON CONFLICT ("Codigo") DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM series WHERE "Tipo" = 8 AND "UltimoCorrelativo" = 0;""");

            migrationBuilder.DropColumn(
                name: "MotivoDebito",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "TotalInafecto",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "Afectacion",
                table: "comprobante_lineas");
        }
    }
}
