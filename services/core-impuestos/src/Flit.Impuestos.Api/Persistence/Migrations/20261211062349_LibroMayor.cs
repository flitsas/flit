using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Impuestos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LibroMayor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "libro_attempt",
                schema: "impuestos",
                table: "placas_compania",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "libro_intento_id",
                schema: "impuestos",
                table: "placas_compania",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "libro_observado_en",
                schema: "impuestos",
                table: "placas_compania",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "obligaciones_fiscales",
                schema: "impuestos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    placa_compania_id = table.Column<Guid>(type: "uuid", nullable: false),
                    vigencia = table.Column<int>(type: "integer", nullable: false),
                    departamento_codigo = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    estado = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    estado_motivo = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    primer_intento_id = table.Column<Guid>(type: "uuid", nullable: false),
                    primera_observacion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    impuesto_inicial = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    descuento_inicial = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    total_inicial = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    avaluo = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    ultimo_intento_deuda_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ultima_observacion_deuda = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    total_ultimo = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    descuento_ultimo = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    sancion_ultima = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    intereses_ultimos = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    vencimiento_recibo = table.Column<DateOnly>(type: "date", nullable: true),
                    cierre_intento_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cierre_detectado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cierre_regla = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    valor_pagado = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    fecha_pago = table.Column<DateOnly>(type: "date", nullable: true),
                    pago_fuente = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true),
                    reabierta_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    reabierta_veces = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_obligaciones_fiscales", x => x.id);
                    table.CheckConstraint("ck_oblig_estado", "estado IN ('ABIERTA', 'PAGADA', 'SIN_OBLIGACION', 'INDETERMINADA', 'NO_LIQUIDABLE')");
                    table.CheckConstraint("ck_oblig_fuente", "pago_fuente IS NULL OR pago_fuente IN ('INFERIDO', 'PORTAL', 'MANUAL', 'IMPORTACION')");
                    table.CheckConstraint("ck_oblig_regla", "cierre_regla IS NULL OR cierre_regla IN ('PAZ_Y_SALVO', 'DESAPARECE_CON_DEUDA', 'SIN_OBLIGACION', 'PRESCRIPCION_PROBABLE', 'TRASLADO', 'PAGO_MANUAL', 'PAGO_PORTAL')");
                    table.ForeignKey(
                        name: "fk_obligaciones_fiscales_placa",
                        column: x => x.placa_compania_id,
                        principalSchema: "impuestos",
                        principalTable: "placas_compania",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "Libro mayor tributario: una obligación por compañía, placa y vigencia (HU #14959 D.2). Sin PII.");

            migrationBuilder.CreateTable(
                name: "presupuestos_anuales",
                schema: "impuestos",
                columns: table => new
                {
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    anio = table.Column<int>(type: "integer", nullable: false),
                    monto = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    actualizado_por = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, comment: "@pii:medium Nombre del usuario interno (en claro por decisión del usuario)"),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_presupuestos_anuales", x => new { x.tenant_id, x.anio });
                    table.CheckConstraint("ck_presupuesto_monto", "monto > 0");
                },
                comment: "Presupuesto anual de impuestos por compañía (D2).");

            migrationBuilder.CreateTable(
                name: "pagos_obligacion",
                schema: "impuestos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    obligacion_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fecha_pago = table.Column<DateOnly>(type: "date", nullable: false),
                    monto = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    referencia = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true, comment: "@pii:none Referencia del pago (PSE o ERP)."),
                    origen = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    anula_id = table.Column<Guid>(type: "uuid", nullable: true),
                    registrado_por = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true, comment: "@pii:medium Nombre del usuario interno (en claro por decisión del usuario)"),
                    registrado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    estado_anterior = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    regla_anterior = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    valor_anterior = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    fecha_anterior = table.Column<DateOnly>(type: "date", nullable: true),
                    fuente_anterior = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pagos_obligacion", x => x.id);
                    table.CheckConstraint("ck_pagos_monto", "monto >= 0");
                    table.CheckConstraint("ck_pagos_origen", "origen IN ('PORTAL', 'MANUAL', 'IMPORTACION', 'ANULACION')");
                    table.ForeignKey(
                        name: "fk_pagos_obligacion_obligacion",
                        column: x => x.obligacion_id,
                        principalSchema: "impuestos",
                        principalTable: "obligaciones_fiscales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "Pagos de obligaciones (D1). Solo se agregan filas; una anulación es otra fila.");

            migrationBuilder.CreateIndex(
                name: "ix_oblig_tenant_depto",
                schema: "impuestos",
                table: "obligaciones_fiscales",
                columns: new[] { "tenant_id", "departamento_codigo", "vigencia" });

            migrationBuilder.CreateIndex(
                name: "ix_oblig_tenant_estado",
                schema: "impuestos",
                table: "obligaciones_fiscales",
                columns: new[] { "tenant_id", "estado", "vigencia" });

            migrationBuilder.CreateIndex(
                name: "ix_oblig_tenant_vencimiento",
                schema: "impuestos",
                table: "obligaciones_fiscales",
                columns: new[] { "tenant_id", "vencimiento_recibo" },
                filter: "estado = 'ABIERTA'");

            migrationBuilder.CreateIndex(
                name: "ix_obligaciones_fiscales_placa_compania_id",
                schema: "impuestos",
                table: "obligaciones_fiscales",
                column: "placa_compania_id");

            migrationBuilder.CreateIndex(
                name: "ux_obligacion",
                schema: "impuestos",
                table: "obligaciones_fiscales",
                columns: new[] { "tenant_id", "placa_compania_id", "vigencia" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_pagos_obligacion_obligacion",
                schema: "impuestos",
                table: "pagos_obligacion",
                column: "obligacion_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pagos_obligacion",
                schema: "impuestos");

            migrationBuilder.DropTable(
                name: "presupuestos_anuales",
                schema: "impuestos");

            migrationBuilder.DropTable(
                name: "obligaciones_fiscales",
                schema: "impuestos");

            migrationBuilder.DropColumn(
                name: "libro_attempt",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "libro_intento_id",
                schema: "impuestos",
                table: "placas_compania");

            migrationBuilder.DropColumn(
                name: "libro_observado_en",
                schema: "impuestos",
                table: "placas_compania");
        }
    }
}
