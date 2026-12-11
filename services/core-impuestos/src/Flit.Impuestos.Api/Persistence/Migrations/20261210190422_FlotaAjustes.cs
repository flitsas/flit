using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FlotaAjustes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_liquidacion_items_estado",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_liquidacion_item_intentos_estado",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_configuracion_empresa_max_contractual",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.AddColumn<string>(
                name: "capa_fallo",
                schema: "impuestos",
                table: "liquidacion_items",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "origen_correo",
                schema: "impuestos",
                table: "liquidacion_items",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "origen_direccion",
                schema: "impuestos",
                table: "liquidacion_items",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "origen_telefono",
                schema: "impuestos",
                table: "liquidacion_items",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "placa_compania_id",
                schema: "impuestos",
                table: "liquidacion_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "max_registros_lote_contractual",
                schema: "impuestos",
                table: "configuracion_empresa",
                type: "integer",
                nullable: true,
                comment: "NULL = sin límite de placas por lote.",
                oldClrType: typeof(int),
                oldType: "integer",
                oldDefaultValue: 500);

            migrationBuilder.AddColumn<string>(
                name: "correo_respaldo",
                schema: "impuestos",
                table: "configuracion_empresa",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true,
                comment: "@pii:high Correo de respaldo de la compañía.");

            migrationBuilder.AddColumn<string>(
                name: "direccion_respaldo",
                schema: "impuestos",
                table: "configuracion_empresa",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                comment: "@pii:high Dirección de respaldo de la compañía.");

            migrationBuilder.AddColumn<string>(
                name: "telefono_respaldo",
                schema: "impuestos",
                table: "configuracion_empresa",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true,
                comment: "@pii:high Teléfono de respaldo de la compañía.");

            migrationBuilder.CreateTable(
                name: "cargas_masivas",
                schema: "impuestos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    liquidacion_id = table.Column<Guid>(type: "uuid", nullable: false),
                    estado = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    nombre_archivo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    contenido = table.Column<byte[]>(type: "bytea", nullable: false),
                    procesadas = table.Column<int>(type: "integer", nullable: false),
                    total = table.Column<int>(type: "integer", nullable: false),
                    mensaje = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    creada_por = table.Column<Guid>(type: "uuid", nullable: false),
                    creada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cargas_masivas", x => x.id);
                    table.CheckConstraint("ck_cargas_masivas_estado", "estado IN ('PENDIENTE', 'PROCESANDO', 'LISTA', 'ERROR')");
                    table.ForeignKey(
                        name: "fk_cargas_masivas_liquidaciones",
                        column: x => x.liquidacion_id,
                        principalSchema: "impuestos",
                        principalTable: "liquidaciones",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "Archivos de carga masiva procesados por trozos en segundo plano.");

            migrationBuilder.CreateTable(
                name: "placas_compania",
                schema: "impuestos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    placa = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, comment: "@pii:low Placa normalizada (S16)."),
                    creada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_placas_compania", x => x.id);
                },
                comment: "Placa única por compañía. Las liquidaciones son sus ejecuciones.");

            migrationBuilder.CreateIndex(
                name: "ix_items_placa_compania",
                schema: "impuestos",
                table: "liquidacion_items",
                column: "placa_compania_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_liquidacion_items_estado",
                schema: "impuestos",
                table: "liquidacion_items",
                sql: "estado IN ('PENDIENTE', 'CONSULTANDO_RUNT', 'REINTENTO_PROGRAMADO', 'ENVIANDO', 'ENVIADO', 'INCIERTO', 'INCIERTO_REQUIERE_DECISION', 'DATOS_INCOMPLETOS', 'DEPARTAMENTO_NO_HABILITADO', 'EXITOSO', 'ERROR', 'SIN_RESULTADO_LOTE_CERRADO', 'NO_APLICA', 'OMITIDA')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_liquidacion_item_intentos_estado",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                sql: "estado IN ('PENDIENTE', 'CONSULTANDO_RUNT', 'REINTENTO_PROGRAMADO', 'ENVIANDO', 'ENVIADO', 'INCIERTO', 'INCIERTO_REQUIERE_DECISION', 'DATOS_INCOMPLETOS', 'DEPARTAMENTO_NO_HABILITADO', 'EXITOSO', 'ERROR', 'SIN_RESULTADO_LOTE_CERRADO', 'NO_APLICA', 'OMITIDA')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_configuracion_empresa_max_contractual",
                schema: "impuestos",
                table: "configuracion_empresa",
                sql: "max_registros_lote_contractual IS NULL OR max_registros_lote_contractual >= 1");

            migrationBuilder.CreateIndex(
                name: "ix_cargas_masivas_estado",
                schema: "impuestos",
                table: "cargas_masivas",
                column: "estado");

            migrationBuilder.CreateIndex(
                name: "ix_cargas_masivas_liquidacion_id",
                schema: "impuestos",
                table: "cargas_masivas",
                column: "liquidacion_id");

            migrationBuilder.CreateIndex(
                name: "ux_placas_compania_tenant_placa",
                schema: "impuestos",
                table: "placas_compania",
                columns: new[] { "tenant_id", "placa" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_liquidacion_items_placas_compania",
                schema: "impuestos",
                table: "liquidacion_items",
                column: "placa_compania_id",
                principalSchema: "impuestos",
                principalTable: "placas_compania",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql(
                """
                INSERT INTO impuestos.placas_compania (id, tenant_id, placa, creada_en)
                SELECT gen_random_uuid(), tenant_id, placa, MIN(actualizado_en)
                FROM impuestos.liquidacion_items
                GROUP BY tenant_id, placa;

                UPDATE impuestos.liquidacion_items AS i
                SET placa_compania_id = p.id
                FROM impuestos.placas_compania AS p
                WHERE p.tenant_id = i.tenant_id AND p.placa = i.placa;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_liquidacion_items_placas_compania",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropTable(
                name: "cargas_masivas",
                schema: "impuestos");

            migrationBuilder.DropTable(
                name: "placas_compania",
                schema: "impuestos");

            migrationBuilder.DropIndex(
                name: "ix_items_placa_compania",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_liquidacion_items_estado",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropCheckConstraint(
                name: "ck_liquidacion_item_intentos_estado",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_configuracion_empresa_max_contractual",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "capa_fallo",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropColumn(
                name: "origen_correo",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropColumn(
                name: "origen_direccion",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropColumn(
                name: "origen_telefono",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropColumn(
                name: "placa_compania_id",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropColumn(
                name: "correo_respaldo",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "direccion_respaldo",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "telefono_respaldo",
                schema: "impuestos",
                table: "configuracion_empresa");

            migrationBuilder.AlterColumn<int>(
                name: "max_registros_lote_contractual",
                schema: "impuestos",
                table: "configuracion_empresa",
                type: "integer",
                nullable: false,
                defaultValue: 500,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true,
                oldComment: "NULL = sin límite de placas por lote.");

            migrationBuilder.AddCheckConstraint(
                name: "ck_liquidacion_items_estado",
                schema: "impuestos",
                table: "liquidacion_items",
                sql: "estado IN ('PENDIENTE', 'CONSULTANDO_RUNT', 'REINTENTO_PROGRAMADO', 'ENVIANDO', 'ENVIADO', 'INCIERTO', 'INCIERTO_REQUIERE_DECISION', 'DATOS_INCOMPLETOS', 'DEPARTAMENTO_NO_HABILITADO', 'EXITOSO', 'ERROR', 'SIN_RESULTADO_LOTE_CERRADO', 'NO_APLICA')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_liquidacion_item_intentos_estado",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                sql: "estado IN ('PENDIENTE', 'CONSULTANDO_RUNT', 'REINTENTO_PROGRAMADO', 'ENVIANDO', 'ENVIADO', 'INCIERTO', 'INCIERTO_REQUIERE_DECISION', 'DATOS_INCOMPLETOS', 'DEPARTAMENTO_NO_HABILITADO', 'EXITOSO', 'ERROR', 'SIN_RESULTADO_LOTE_CERRADO', 'NO_APLICA')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_configuracion_empresa_max_contractual",
                schema: "impuestos",
                table: "configuracion_empresa",
                sql: "max_registros_lote_contractual BETWEEN 1 AND 5000");
        }
    }
}
