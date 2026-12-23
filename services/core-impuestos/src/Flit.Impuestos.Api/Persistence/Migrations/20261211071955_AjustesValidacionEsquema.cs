using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AjustesValidacionEsquema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_contactos_liquidacion_departamentos_contacto",
                schema: "impuestos",
                table: "contactos_liquidacion_departamentos");

            migrationBuilder.AddUniqueConstraint(
                name: "uq_contactos_liquidacion_id_tenant",
                schema: "impuestos",
                table: "contactos_liquidacion",
                columns: new[] { "id", "tenant_id" });

            migrationBuilder.CreateIndex(
                name: "ix_pagos_obligacion_tenant_obligacion",
                schema: "impuestos",
                table: "pagos_obligacion",
                columns: new[] { "tenant_id", "obligacion_id" });

            migrationBuilder.CreateIndex(
                name: "uq_pagos_obligacion_anula",
                schema: "impuestos",
                table: "pagos_obligacion",
                column: "anula_id",
                unique: true,
                filter: "anula_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_contactos_liquidacion_departamentos_contacto_tenant",
                schema: "impuestos",
                table: "contactos_liquidacion_departamentos",
                columns: new[] { "contacto_id", "tenant_id" });

            migrationBuilder.CreateIndex(
                name: "ix_contactos_liquidacion_tenant",
                schema: "impuestos",
                table: "contactos_liquidacion",
                column: "tenant_id");

            // Una reliquidación activa sin frecuencia no corre nunca (ReliquidacionProgramada la salta): se apaga antes del CHECK.
            migrationBuilder.Sql("UPDATE impuestos.configuracion_empresa SET reliquidacion_activa = false WHERE reliquidacion_activa AND reliquidacion_frecuencia_dias IS NULL;");

            migrationBuilder.AddCheckConstraint(
                name: "ck_configuracion_empresa_reliquidacion_activa",
                schema: "impuestos",
                table: "configuracion_empresa",
                sql: "NOT reliquidacion_activa OR reliquidacion_frecuencia_dias IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_contactos_liquidacion_departamentos_contacto",
                schema: "impuestos",
                table: "contactos_liquidacion_departamentos",
                columns: new[] { "contacto_id", "tenant_id" },
                principalSchema: "impuestos",
                principalTable: "contactos_liquidacion",
                principalColumns: new[] { "id", "tenant_id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_pagos_obligacion_anula",
                schema: "impuestos",
                table: "pagos_obligacion",
                column: "anula_id",
                principalSchema: "impuestos",
                principalTable: "pagos_obligacion",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // Libro de pagos append-only: un pago no se corrige ni se borra; anularlo es agregar una fila ANULACION (ServicioPagos).
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION impuestos.fn_pagos_obligacion_append_only() RETURNS trigger LANGUAGE plpgsql SET search_path = impuestos, pg_temp AS $$
                BEGIN
                    RAISE EXCEPTION 'Los pagos de obligación son append-only: % no está permitido (el pago % se anula con otra fila).', TG_OP, OLD.id
                        USING ERRCODE = 'P0001';
                END
                $$;

                CREATE TRIGGER trg_pagos_obligacion_append_only
                    BEFORE UPDATE OR DELETE ON impuestos.pagos_obligacion
                    FOR EACH ROW EXECUTE FUNCTION impuestos.fn_pagos_obligacion_append_only();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS trg_pagos_obligacion_append_only ON impuestos.pagos_obligacion;
                DROP FUNCTION IF EXISTS impuestos.fn_pagos_obligacion_append_only();
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_contactos_liquidacion_departamentos_contacto",
                schema: "impuestos",
                table: "contactos_liquidacion_departamentos");

            migrationBuilder.DropForeignKey(
                name: "fk_pagos_obligacion_anula",
                schema: "impuestos",
                table: "pagos_obligacion");

            migrationBuilder.DropIndex(
                name: "ix_pagos_obligacion_tenant_obligacion",
                schema: "impuestos",
                table: "pagos_obligacion");

            migrationBuilder.DropIndex(
                name: "uq_pagos_obligacion_anula",
                schema: "impuestos",
                table: "pagos_obligacion");

            migrationBuilder.DropIndex(
                name: "ix_contactos_liquidacion_departamentos_contacto_tenant",
                schema: "impuestos",
                table: "contactos_liquidacion_departamentos");

            migrationBuilder.DropUniqueConstraint(
                name: "uq_contactos_liquidacion_id_tenant",
                schema: "impuestos",
                table: "contactos_liquidacion");

            migrationBuilder.DropIndex(
                name: "ix_contactos_liquidacion_tenant",
                schema: "impuestos",
                table: "contactos_liquidacion");

            migrationBuilder.DropCheckConstraint(
                name: "ck_configuracion_empresa_reliquidacion_activa",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.AddForeignKey(
                name: "fk_contactos_liquidacion_departamentos_contacto",
                schema: "impuestos",
                table: "contactos_liquidacion_departamentos",
                column: "contacto_id",
                principalSchema: "impuestos",
                principalTable: "contactos_liquidacion",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
