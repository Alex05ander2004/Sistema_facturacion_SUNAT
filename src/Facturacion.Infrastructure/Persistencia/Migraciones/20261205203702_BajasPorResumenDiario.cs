using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Facturacion.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class BajasPorResumenDiario : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_comunicaciones_baja_Fecha_Correlativo",
                table: "comunicaciones_baja");

            migrationBuilder.AddColumn<string>(
                name: "Medio",
                table: "comunicaciones_baja",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                // Las bajas anteriores a esta migración son todas comunicaciones de baja (RA) de facturas.
                defaultValue: "ComunicacionBaja");

            migrationBuilder.CreateIndex(
                name: "IX_comunicaciones_baja_Medio_Fecha_Correlativo",
                table: "comunicaciones_baja",
                columns: new[] { "Medio", "Fecha", "Correlativo" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_comunicaciones_baja_Medio_Fecha_Correlativo",
                table: "comunicaciones_baja");

            migrationBuilder.DropColumn(
                name: "Medio",
                table: "comunicaciones_baja");

            migrationBuilder.CreateIndex(
                name: "IX_comunicaciones_baja_Fecha_Correlativo",
                table: "comunicaciones_baja",
                columns: new[] { "Fecha", "Correlativo" },
                unique: true);
        }
    }
}
