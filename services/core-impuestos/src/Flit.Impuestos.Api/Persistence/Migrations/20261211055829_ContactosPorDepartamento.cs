using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ContactosPorDepartamento : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // D1: el respaldo viejo (texto plano) espera aquí a que MigradorContactosRespaldo lo cifre como contacto «General».
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS impuestos.contactos_respaldo_pendientes (
                  tenant_id uuid PRIMARY KEY,
                  direccion varchar(200) NULL,
                  correo varchar(254) NULL,
                  telefono varchar(20) NULL);
                COMMENT ON TABLE impuestos.contactos_respaldo_pendientes IS 'Respaldo de contacto previo a M5 pendiente de cifrar (MigradorContactosRespaldo). @pii:high';
                INSERT INTO impuestos.contactos_respaldo_pendientes (tenant_id, direccion, correo, telefono)
                SELECT tenant_id, direccion_respaldo, correo_respaldo, telefono_respaldo
                  FROM impuestos.configuracion_empresa
                 WHERE direccion_respaldo IS NOT NULL OR correo_respaldo IS NOT NULL OR telefono_respaldo IS NOT NULL
                ON CONFLICT (tenant_id) DO NOTHING;
                """);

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

            migrationBuilder.AddColumn<Guid>(
                name: "contacto_id",
                schema: "impuestos",
                table: "liquidacion_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "contacto_nombre",
                schema: "impuestos",
                table: "liquidacion_items",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "contacto_nombre",
                schema: "impuestos",
                table: "liquidacion_item_intentos",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "contactos_liquidacion",
                schema: "impuestos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    nombre = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    aplica_todos = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    direccion_cifrada = table.Column<byte[]>(type: "bytea", nullable: true, comment: "@pii:high Dirección de liquidación cifrada (impuestos.pii.v1)."),
                    municipio_codigo = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: true),
                    departamento_direccion = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    correo_cifrado = table.Column<byte[]>(type: "bytea", nullable: true, comment: "@pii:high Correo de liquidación cifrado (impuestos.pii.v1)."),
                    telefono_cifrado = table.Column<byte[]>(type: "bytea", nullable: true, comment: "@pii:high Teléfono de liquidación cifrado (impuestos.pii.v1)."),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actualizado_por = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true, comment: "@pii:medium Nombre del usuario interno (en claro por decisión del usuario)")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contactos_liquidacion", x => x.id);
                    table.CheckConstraint("ck_contacto_algo", "direccion_cifrada IS NOT NULL OR correo_cifrado IS NOT NULL OR telefono_cifrado IS NOT NULL");
                },
                comment: "Contactos de liquidación por compañía y departamento (D1). Solo completan lo que el RUNT no trae. PII cifrada.");

            migrationBuilder.CreateTable(
                name: "contactos_liquidacion_departamentos",
                schema: "impuestos",
                columns: table => new
                {
                    contacto_id = table.Column<Guid>(type: "uuid", nullable: false),
                    departamento_codigo = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_contactos_liquidacion_departamentos", x => new { x.contacto_id, x.departamento_codigo });
                    table.ForeignKey(
                        name: "fk_contactos_liquidacion_departamentos_contacto",
                        column: x => x.contacto_id,
                        principalSchema: "impuestos",
                        principalTable: "contactos_liquidacion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                },
                comment: "Departamentos de cada contacto de liquidación (D1).");

            migrationBuilder.CreateIndex(
                name: "ux_contacto_todos",
                schema: "impuestos",
                table: "contactos_liquidacion",
                column: "tenant_id",
                unique: true,
                filter: "aplica_todos");

            migrationBuilder.CreateIndex(
                name: "ux_contacto_departamento",
                schema: "impuestos",
                table: "contactos_liquidacion_departamentos",
                columns: new[] { "tenant_id", "departamento_codigo" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "contactos_liquidacion_departamentos",
                schema: "impuestos");

            migrationBuilder.DropTable(
                name: "contactos_liquidacion",
                schema: "impuestos");

            migrationBuilder.DropColumn(
                name: "contacto_id",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropColumn(
                name: "contacto_nombre",
                schema: "impuestos",
                table: "liquidacion_items");

            migrationBuilder.DropColumn(
                name: "contacto_nombre",
                schema: "impuestos",
                table: "liquidacion_item_intentos");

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

            // Vuelve el respaldo que MigradorContactosRespaldo aún no había cifrado. Lo ya cifrado como contacto «General» no vuelve
            // a texto plano: esas compañías quedan sin respaldo.
            migrationBuilder.Sql("""
                UPDATE impuestos.configuracion_empresa c
                   SET direccion_respaldo = p.direccion, correo_respaldo = p.correo, telefono_respaldo = p.telefono
                  FROM impuestos.contactos_respaldo_pendientes p
                 WHERE p.tenant_id = c.tenant_id;
                DROP TABLE IF EXISTS impuestos.contactos_respaldo_pendientes;
                """);
        }
    }
}
