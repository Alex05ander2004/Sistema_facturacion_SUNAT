using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Facturacion.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class ComunicacionesBaja : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "BajaEnCurso",
                table: "comprobantes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "comunicaciones_baja",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    Correlativo = table.Column<int>(type: "integer", nullable: false),
                    ComprobanteId = table.Column<int>(type: "integer", nullable: false),
                    ComprobanteTipo = table.Column<int>(type: "integer", nullable: false),
                    ComprobanteSerie = table.Column<string>(type: "character(4)", fixedLength: true, maxLength: 4, nullable: false),
                    ComprobanteCorrelativo = table.Column<int>(type: "integer", nullable: false),
                    ComprobanteFecha = table.Column<DateOnly>(type: "date", nullable: false),
                    Motivo = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    XmlFirmado = table.Column<string>(type: "text", nullable: true),
                    Ticket = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    CodigoRespuesta = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    DescripcionRespuesta = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Observaciones = table.Column<string>(type: "text", nullable: true),
                    Cdr = table.Column<byte[]>(type: "bytea", nullable: true),
                    Intentos = table.Column<int>(type: "integer", nullable: false),
                    ProximoIntento = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FechaRespuesta = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_comunicaciones_baja", x => x.Id);
                    table.ForeignKey(
                        name: "FK_comunicaciones_baja_comprobantes_ComprobanteId",
                        column: x => x.ComprobanteId,
                        principalTable: "comprobantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_comunicaciones_baja_ComprobanteId",
                table: "comunicaciones_baja",
                column: "ComprobanteId");

            migrationBuilder.CreateIndex(
                name: "IX_comunicaciones_baja_Estado_ProximoIntento",
                table: "comunicaciones_baja",
                columns: new[] { "Estado", "ProximoIntento" });

            migrationBuilder.CreateIndex(
                name: "IX_comunicaciones_baja_Fecha_Correlativo",
                table: "comunicaciones_baja",
                columns: new[] { "Fecha", "Correlativo" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "comunicaciones_baja");

            migrationBuilder.DropColumn(
                name: "BajaEnCurso",
                table: "comprobantes");
        }
    }
}
