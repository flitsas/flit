using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Flotas.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class F2_Activos_HojaDeVida : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "documentos_resultado",
                schema: "flotas",
                table: "vehiculos",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "entregado",
                schema: "flotas",
                table: "vehiculos",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "estado_activo",
                schema: "flotas",
                table: "vehiculos",
                type: "character varying(12)",
                maxLength: 12,
                nullable: false,
                defaultValue: "activo");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "estado_at",
                schema: "flotas",
                table: "vehiculos",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "estado_desde",
                schema: "flotas",
                table: "vehiculos",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "estado_nota",
                schema: "flotas",
                table: "vehiculos",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "estado_por",
                schema: "flotas",
                table: "vehiculos",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "linea",
                schema: "flotas",
                table: "vehiculos",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "marca",
                schema: "flotas",
                table: "vehiculos",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "valor_activo",
                schema: "flotas",
                table: "vehiculos",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "vin",
                schema: "flotas",
                table: "vehiculos",
                type: "character varying(17)",
                maxLength: 17,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "lecturas_odometro",
                schema: "flotas",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    placa = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    leido = table.Column<DateOnly>(type: "date", nullable: false),
                    kilometraje = table.Column<int>(type: "integer", nullable: false),
                    origen = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_lecturas_odometro", x => new { x.tenant_id, x.placa, x.leido });
                    table.CheckConstraint("ck_lecturas_km", "kilometraje BETWEEN 0 AND 5000000");
                    table.CheckConstraint("ck_lecturas_origen", "origen IN ('empresa','archivo','mantenimiento','api')");
                    table.CheckConstraint("ck_lecturas_placa", "placa ~ '^[A-Z0-9]{4,8}$'");
                });

            migrationBuilder.CreateTable(
                name: "mantenimientos",
                schema: "flotas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    placa = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    kilometraje = table.Column<int>(type: "integer", nullable: true),
                    tipo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    descripcion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    taller = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    costo = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    origen = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_por = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mantenimientos", x => x.id);
                    table.CheckConstraint("ck_mantenimientos_costo", "costo IS NULL OR costo >= 0");
                    table.CheckConstraint("ck_mantenimientos_km", "kilometraje IS NULL OR kilometraje BETWEEN 0 AND 5000000");
                    table.CheckConstraint("ck_mantenimientos_origen", "origen IN ('empresa','archivo','api')");
                    table.CheckConstraint("ck_mantenimientos_placa", "placa ~ '^[A-Z0-9]{4,8}$'");
                    table.CheckConstraint("ck_mantenimientos_tipo", "tipo IN ('preventivo','correctivo')");
                });

            migrationBuilder.CreateTable(
                name: "siniestros",
                schema: "flotas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    placa = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    ocurrido = table.Column<DateOnly>(type: "date", nullable: false),
                    municipio = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    tipo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    heridos = table.Column<int>(type: "integer", nullable: false),
                    fallecidos = table.Column<int>(type: "integer", nullable: false),
                    laboral = table.Column<bool>(type: "boolean", nullable: true),
                    conductor = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    costo_directo = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    costo_indirecto = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    indemnizado = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    reclamo = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    origen = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    nota = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_por = table.Column<Guid>(type: "uuid", nullable: false),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_siniestros", x => x.id);
                    table.CheckConstraint("ck_siniestros_heridos", "heridos BETWEEN 0 AND 500 AND fallecidos BETWEEN 0 AND 500");
                    table.CheckConstraint("ck_siniestros_origen", "origen IN ('locatario','aseguradora','empresa')");
                    table.CheckConstraint("ck_siniestros_placa", "placa ~ '^[A-Z0-9]{4,8}$'");
                    table.CheckConstraint("ck_siniestros_reclamo", "reclamo IN ('sin_reclamo','en_tramite','pagado','negado')");
                    table.CheckConstraint("ck_siniestros_tipo", "tipo IN ('solo_danos','heridos_leves','heridos_graves','fatalidad','hurto','otro')");
                    table.CheckConstraint("ck_siniestros_valores", "costo_directo >= 0 AND costo_indirecto >= 0 AND indemnizado >= 0");
                });

            migrationBuilder.CreateIndex(
                name: "ix_vehiculos_empresa_estado",
                schema: "flotas",
                table: "vehiculos",
                columns: new[] { "tenant_id", "estado_activo" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_vehiculos_documentos_resultado",
                schema: "flotas",
                table: "vehiculos",
                sql: "documentos_resultado IS NULL OR documentos_resultado IN ('ok','otro_propietario','sin_datos')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_vehiculos_estado_activo",
                schema: "flotas",
                table: "vehiculos",
                sql: "estado_activo IN ('activo','por_aclarar','vendido','traspasado','baja')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_vehiculos_valor_activo",
                schema: "flotas",
                table: "vehiculos",
                sql: "valor_activo IS NULL OR valor_activo >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_vehiculos_vin",
                schema: "flotas",
                table: "vehiculos",
                sql: "vin IS NULL OR vin ~ '^[A-HJ-NPR-Z0-9]{17}$'");

            migrationBuilder.CreateIndex(
                name: "ix_mantenimientos_empresa_placa",
                schema: "flotas",
                table: "mantenimientos",
                columns: new[] { "tenant_id", "placa", "fecha" });

            migrationBuilder.CreateIndex(
                name: "ux_mantenimientos_fila",
                schema: "flotas",
                table: "mantenimientos",
                columns: new[] { "tenant_id", "placa", "fecha", "tipo", "descripcion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_siniestros_empresa_placa",
                schema: "flotas",
                table: "siniestros",
                columns: new[] { "tenant_id", "placa", "ocurrido" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "lecturas_odometro",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "mantenimientos",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "siniestros",
                schema: "flotas");

            migrationBuilder.DropIndex(
                name: "ix_vehiculos_empresa_estado",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_vehiculos_documentos_resultado",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_vehiculos_estado_activo",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_vehiculos_valor_activo",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropCheckConstraint(
                name: "ck_vehiculos_vin",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropColumn(
                name: "documentos_resultado",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropColumn(
                name: "entregado",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropColumn(
                name: "estado_activo",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropColumn(
                name: "estado_at",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropColumn(
                name: "estado_desde",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropColumn(
                name: "estado_nota",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropColumn(
                name: "estado_por",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropColumn(
                name: "linea",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropColumn(
                name: "marca",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropColumn(
                name: "valor_activo",
                schema: "flotas",
                table: "vehiculos");

            migrationBuilder.DropColumn(
                name: "vin",
                schema: "flotas",
                table: "vehiculos");
        }
    }
}
