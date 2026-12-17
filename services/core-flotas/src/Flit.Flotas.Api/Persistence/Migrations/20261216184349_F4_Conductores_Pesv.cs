using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Flotas.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class F4_Conductores_Pesv : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "conductores",
                schema: "flotas",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    codigo = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    categoria = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    licencia_vence = table.Column<DateOnly>(type: "date", nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_conductores", x => new { x.tenant_id, x.codigo });
                    table.CheckConstraint("ck_conductores_categoria", "categoria IS NULL OR categoria IN ('A1','A2','B1','B2','B3','C1','C2','C3')");
                    table.CheckConstraint("ck_conductores_codigo", "codigo ~ '^[A-Z0-9][A-Z0-9._-]{0,19}$' AND codigo ~ '[0-9]' AND regexp_replace(codigo, '[._-]', '', 'g') !~ '[0-9]{5,}'");
                });

            migrationBuilder.CreateTable(
                name: "pesv_actividades",
                schema: "flotas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    anio = table.Column<int>(type: "integer", nullable: false),
                    paso = table.Column<int>(type: "integer", nullable: true),
                    tipo = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                    descripcion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    responsable = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    programada = table.Column<DateOnly>(type: "date", nullable: false),
                    ejecutada = table.Column<DateOnly>(type: "date", nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pesv_actividades", x => x.id);
                    table.CheckConstraint("ck_pesv_actividades_anio", "anio BETWEEN 2022 AND 2100 AND (paso IS NULL OR paso BETWEEN 1 AND 24)");
                    table.CheckConstraint("ck_pesv_actividades_descripcion", "length(descripcion) BETWEEN 3 AND 300");
                    table.CheckConstraint("ck_pesv_actividades_tipo", "tipo IN ('general','formacion','mantenimiento','inspeccion','comunicacion','simulacro','auditoria')");
                });

            migrationBuilder.CreateTable(
                name: "pesv_config",
                schema: "flotas",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    misionalidad = table.Column<int>(type: "integer", nullable: false),
                    conductores = table.Column<int>(type: "integer", nullable: false),
                    colaboradores = table.Column<int>(type: "integer", nullable: false),
                    contratistas = table.Column<int>(type: "integer", nullable: false),
                    vehiculos = table.Column<int>(type: "integer", nullable: true),
                    cargo_lider = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actualizado_por = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pesv_config", x => x.tenant_id);
                    table.CheckConstraint("ck_pesv_config", "misionalidad IN (1,2) AND conductores BETWEEN 0 AND 1000000 AND colaboradores BETWEEN 0 AND 1000000 AND contratistas BETWEEN 0 AND 1000000 AND (vehiculos IS NULL OR vehiculos BETWEEN 0 AND 1000000)");
                });

            migrationBuilder.CreateTable(
                name: "pesv_hallazgos",
                schema: "flotas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    anio = table.Column<int>(type: "integer", nullable: false),
                    origen = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    descripcion = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    accion = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    responsable = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    vence = table.Column<DateOnly>(type: "date", nullable: true),
                    cerrado = table.Column<DateOnly>(type: "date", nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pesv_hallazgos", x => x.id);
                    table.CheckConstraint("ck_pesv_hallazgos_anio", "anio BETWEEN 2022 AND 2100");
                    table.CheckConstraint("ck_pesv_hallazgos_descripcion", "length(descripcion) BETWEEN 3 AND 400");
                    table.CheckConstraint("ck_pesv_hallazgos_origen", "origen IN ('auditoria','inspeccion','siniestro','otro')");
                });

            migrationBuilder.CreateTable(
                name: "pesv_mediciones",
                schema: "flotas",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    anio = table.Column<int>(type: "integer", nullable: false),
                    indicador = table.Column<int>(type: "integer", nullable: false),
                    periodo = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    numerador = table.Column<decimal>(type: "numeric(16,2)", precision: 16, scale: 2, nullable: false),
                    denominador = table.Column<decimal>(type: "numeric(16,2)", precision: 16, scale: 2, nullable: true),
                    nota = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actualizado_por = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pesv_mediciones", x => new { x.tenant_id, x.anio, x.indicador, x.periodo });
                    table.CheckConstraint("ck_pesv_mediciones_periodo", "periodo ~ '^(A|T[1-4]|M(0[1-9]|1[0-2]))$'");
                    table.CheckConstraint("ck_pesv_mediciones_rango", "anio BETWEEN 2022 AND 2100 AND indicador BETWEEN 1 AND 13");
                    table.CheckConstraint("ck_pesv_mediciones_valores", "numerador >= 0 AND (denominador IS NULL OR denominador >= 0)");
                });

            migrationBuilder.CreateTable(
                name: "pesv_metas",
                schema: "flotas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    anio = table.Column<int>(type: "integer", nullable: false),
                    descripcion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    indicador = table.Column<int>(type: "integer", nullable: true),
                    alcanzada = table.Column<bool>(type: "boolean", nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pesv_metas", x => x.id);
                    table.CheckConstraint("ck_pesv_metas_anio", "anio BETWEEN 2022 AND 2100");
                    table.CheckConstraint("ck_pesv_metas_descripcion", "length(descripcion) BETWEEN 3 AND 300");
                    table.CheckConstraint("ck_pesv_metas_indicador", "indicador IS NULL OR indicador BETWEEN 1 AND 13");
                });

            migrationBuilder.CreateTable(
                name: "pesv_pasos",
                schema: "flotas",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    anio = table.Column<int>(type: "integer", nullable: false),
                    paso = table.Column<int>(type: "integer", nullable: false),
                    estado = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    evidencia = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: true),
                    responsable = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    revisado = table.Column<DateOnly>(type: "date", nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    actualizado_por = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pesv_pasos", x => new { x.tenant_id, x.anio, x.paso });
                    table.CheckConstraint("ck_pesv_pasos_estado", "estado IN ('pendiente','en_curso','cumplido','no_aplica')");
                    table.CheckConstraint("ck_pesv_pasos_rango", "anio BETWEEN 2022 AND 2100 AND paso BETWEEN 1 AND 24");
                });

            migrationBuilder.CreateTable(
                name: "asignaciones",
                schema: "flotas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    placa = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    conductor = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    desde = table.Column<DateOnly>(type: "date", nullable: false),
                    hasta = table.Column<DateOnly>(type: "date", nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_asignaciones", x => x.id);
                    table.CheckConstraint("ck_asignaciones_fechas", "hasta IS NULL OR hasta >= desde");
                    table.ForeignKey(
                        name: "FK_asignaciones_conductores_tenant_id_conductor",
                        columns: x => new { x.tenant_id, x.conductor },
                        principalSchema: "flotas",
                        principalTable: "conductores",
                        principalColumns: new[] { "tenant_id", "codigo" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_asignaciones_tenant_id_conductor",
                schema: "flotas",
                table: "asignaciones",
                columns: new[] { "tenant_id", "conductor" });

            migrationBuilder.CreateIndex(
                name: "ix_asignaciones_empresa_placa",
                schema: "flotas",
                table: "asignaciones",
                columns: new[] { "tenant_id", "placa", "desde" });

            migrationBuilder.CreateIndex(
                name: "ux_asignaciones_fila",
                schema: "flotas",
                table: "asignaciones",
                columns: new[] { "tenant_id", "placa", "conductor", "desde" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pesv_actividades_empresa_anio",
                schema: "flotas",
                table: "pesv_actividades",
                columns: new[] { "tenant_id", "anio", "programada" });

            migrationBuilder.CreateIndex(
                name: "ix_pesv_hallazgos_empresa_anio",
                schema: "flotas",
                table: "pesv_hallazgos",
                columns: new[] { "tenant_id", "anio" });

            migrationBuilder.CreateIndex(
                name: "ix_pesv_metas_empresa_anio",
                schema: "flotas",
                table: "pesv_metas",
                columns: new[] { "tenant_id", "anio" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "asignaciones",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "pesv_actividades",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "pesv_config",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "pesv_hallazgos",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "pesv_mediciones",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "pesv_metas",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "pesv_pasos",
                schema: "flotas");

            migrationBuilder.DropTable(
                name: "conductores",
                schema: "flotas");
        }
    }
}
