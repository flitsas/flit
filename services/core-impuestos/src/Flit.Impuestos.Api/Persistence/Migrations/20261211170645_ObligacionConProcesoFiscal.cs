using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <summary>
    /// HU #14959, contrato del webhook §4.2.1 (<c>pendingPeriods[].fiscalProcesses</c>): <c>con_proceso_fiscal</c> en claro, la última
    /// observación de la vigencia trae procesos fiscales. «Cobro coactivo» del listado de flota pasa a ser una obligación ABIERTA o
    /// NO_LIQUIDABLE con la marca. Las filas existentes quedan en false hasta la siguiente consulta de la placa: los procesos solo
    /// están en el resultado cifrado, que el SQL no puede leer. Down quita la columna sin tocar los demás datos del libro.
    /// </summary>
    public partial class ObligacionConProcesoFiscal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "con_proceso_fiscal",
                schema: "impuestos",
                table: "obligaciones_fiscales",
                type: "boolean",
                nullable: false,
                defaultValue: false,
                comment: "@pii:none La última observación de la vigencia trae procesos fiscales (fiscalProcesses no vacío).");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "con_proceso_fiscal",
                schema: "impuestos",
                table: "obligaciones_fiscales");
        }
    }
}
