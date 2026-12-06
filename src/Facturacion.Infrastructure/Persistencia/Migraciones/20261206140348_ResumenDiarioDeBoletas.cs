using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Facturacion.Infrastructure.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class ResumenDiarioDeBoletas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EnvioBoletas",
                table: "emisores",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Individual");

            migrationBuilder.AddColumn<bool>(
                name: "PorResumen",
                table: "comprobantes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ResumenEnCurso",
                table: "comprobantes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "resumenes_diarios",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    Correlativo = table.Column<int>(type: "integer", nullable: false),
                    FechaEmision = table.Column<DateOnly>(type: "date", nullable: false),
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
                    table.PrimaryKey("PK_resumenes_diarios", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "resumen_diario_lineas",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Orden = table.Column<int>(type: "integer", nullable: false),
                    ComprobanteId = table.Column<int>(type: "integer", nullable: false),
                    ComprobanteTipo = table.Column<int>(type: "integer", nullable: false),
                    ComprobanteSerie = table.Column<string>(type: "character(4)", fixedLength: true, maxLength: 4, nullable: false),
                    ComprobanteCorrelativo = table.Column<int>(type: "integer", nullable: false),
                    Moneda = table.Column<string>(type: "character(3)", fixedLength: true, maxLength: 3, nullable: false),
                    Total = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    ResumenId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_resumen_diario_lineas", x => x.Id);
                    table.ForeignKey(
                        name: "FK_resumen_diario_lineas_comprobantes_ComprobanteId",
                        column: x => x.ComprobanteId,
                        principalTable: "comprobantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_resumen_diario_lineas_resumenes_diarios_ResumenId",
                        column: x => x.ResumenId,
                        principalTable: "resumenes_diarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_comprobantes_PorResumen_Estado_FechaEmision",
                table: "comprobantes",
                columns: new[] { "PorResumen", "Estado", "FechaEmision" });

            migrationBuilder.CreateIndex(
                name: "IX_resumen_diario_lineas_ComprobanteId",
                table: "resumen_diario_lineas",
                column: "ComprobanteId");

            migrationBuilder.CreateIndex(
                name: "IX_resumen_diario_lineas_ResumenId",
                table: "resumen_diario_lineas",
                column: "ResumenId");

            migrationBuilder.CreateIndex(
                name: "IX_resumenes_diarios_Estado_ProximoIntento",
                table: "resumenes_diarios",
                columns: new[] { "Estado", "ProximoIntento" });

            migrationBuilder.CreateIndex(
                name: "IX_resumenes_diarios_Fecha_Correlativo",
                table: "resumenes_diarios",
                columns: new[] { "Fecha", "Correlativo" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "resumen_diario_lineas");

            migrationBuilder.DropTable(
                name: "resumenes_diarios");

            migrationBuilder.DropIndex(
                name: "IX_comprobantes_PorResumen_Estado_FechaEmision",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "EnvioBoletas",
                table: "emisores");

            migrationBuilder.DropColumn(
                name: "PorResumen",
                table: "comprobantes");

            migrationBuilder.DropColumn(
                name: "ResumenEnCurso",
                table: "comprobantes");
        }
    }
}
