using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Comparendos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GDC_DP2Base : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // derecho_peticion queda tomada hasta el final. Si otro la tiene (un envío generando su PDF), se falla pronto y se reintenta, en vez
            // de dejar a todos en fila detrás de esta espera.
            migrationBuilder.Sql("SET LOCAL lock_timeout = '20s';");

            migrationBuilder.DropIndex(
                name: "ix_derecho_peticion_radicado",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.AddColumn<string>(
                name: "ciudad_notificacion",
                schema: "comparendos",
                table: "representante_legal",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tipo_flota",
                schema: "comparendos",
                table: "identificacion_monitoreada",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "tipologia_id",
                schema: "comparendos",
                table: "derecho_peticion",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "plantilla_version_id",
                schema: "comparendos",
                table: "derecho_peticion",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "documento_archivo_id",
                schema: "comparendos",
                table: "derecho_peticion",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<List<string>>(
                name: "argumentos",
                schema: "comparendos",
                table: "derecho_peticion",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<Guid>(
                name: "carta_id",
                schema: "comparendos",
                table: "derecho_peticion",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "orden",
                schema: "comparendos",
                table: "derecho_peticion",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<Guid>(
                name: "carta_id",
                schema: "comparendos",
                table: "correo_entrante",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "carta_insistencia_id",
                schema: "comparendos",
                table: "correo_entrante",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "tipo_flota",
                schema: "comparendos",
                table: "configuracion_empresa",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "carta_id",
                schema: "comparendos",
                table: "comunicacion_saliente",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "carta_insistencia_id",
                schema: "comparendos",
                table: "comunicacion_saliente",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "camara_autorizada",
                schema: "comparendos",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    solicitud = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    codigo_unico = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    departamento = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    municipio = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    jurisdiccion = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    solicitante = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    direccion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    codigo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    tecnologia = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    estado_operacion = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    infracciones = table.Column<List<string>>(type: "text[]", nullable: false),
                    aprobada = table.Column<DateOnly>(type: "date", nullable: true),
                    inicio = table.Column<DateOnly>(type: "date", nullable: true),
                    vence = table.Column<DateOnly>(type: "date", nullable: true),
                    prorroga = table.Column<DateOnly>(type: "date", nullable: true),
                    velocidad_maxima = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_camara_autorizada", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "camara_carga",
                schema: "comparendos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    corte = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cargada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ubicaciones = table.Column<int>(type: "integer", nullable: false),
                    aceptada = table.Column<bool>(type: "boolean", nullable: false),
                    detalle = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_camara_carga", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "membrete_empresa",
                schema: "comparendos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    numero_version = table.Column<int>(type: "integer", nullable: false),
                    estado = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    encabezado_archivo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pie_archivo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    fondo_archivo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    margen_superior_mm = table.Column<short>(type: "smallint", nullable: true),
                    margen_inferior_mm = table.Column<short>(type: "smallint", nullable: true),
                    texto_pie_documento = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    encabezado_correo_archivo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    pie_correo_archivo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    color_correo = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: true),
                    texto_pie_correo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    clave_publica = table.Column<Guid>(type: "uuid", nullable: false),
                    publicado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    publicado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    publicado_por_nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    retirado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actualizado_por = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_membrete_empresa", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "organismo_camara",
                schema: "comparendos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organismo_transito_id = table.Column<Guid>(type: "uuid", nullable: false),
                    departamento = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    municipio = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    solicitante = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    origen = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actualizado_por = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organismo_camara", x => x.id);
                    table.ForeignKey(
                        name: "fk_organismo_camara_organismo_transito_organismo_transito_id",
                        column: x => x.organismo_transito_id,
                        principalSchema: "comparendos",
                        principalTable: "organismo_transito",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "organismo_canal_dp",
                schema: "comparendos",
                columns: table => new
                {
                    organismo_transito_id = table.Column<Guid>(type: "uuid", nullable: false),
                    canal = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    correos = table.Column<string>(type: "jsonb", nullable: false),
                    enlace_portal = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    instrucciones = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    sitio_oficial = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    nombre_oficial = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    direccion = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    comprobado = table.Column<bool>(type: "boolean", nullable: false),
                    comprobado_en = table.Column<DateOnly>(type: "date", nullable: true),
                    origen = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actualizado_por = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_organismo_canal_dp", x => x.organismo_transito_id);
                    table.ForeignKey(
                        name: "fk_organismo_canal_dp_organismo_transito_organismo_transito_id",
                        column: x => x.organismo_transito_id,
                        principalSchema: "comparendos",
                        principalTable: "organismo_transito",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "texto_dp_version",
                schema: "comparendos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    numero_version = table.Column<int>(type: "integer", nullable: false),
                    estado = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    contenido = table.Column<string>(type: "jsonb", nullable: false),
                    basada_en_id = table.Column<Guid>(type: "uuid", nullable: true),
                    nota = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    aprobada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    aprobada_por = table.Column<Guid>(type: "uuid", nullable: true),
                    aprobada_por_nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    retirada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actualizado_por = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_texto_dp_version", x => x.id);
                    table.ForeignKey(
                        name: "fk_texto_dp_version_texto_dp_version_basada_en_id",
                        column: x => x.basada_en_id,
                        principalSchema: "comparendos",
                        principalTable: "texto_dp_version",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "carta_dp",
                schema: "comparendos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    propietario_documento = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    propietario_nombre = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    organismo_transito_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tipologia_id = table.Column<Guid>(type: "uuid", nullable: true),
                    valor_total = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: true),
                    envio_automatico = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actualizado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    radicado = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    canal = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    estado = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    total = table.Column<int>(type: "integer", nullable: false),
                    correos_destino = table.Column<List<string>>(type: "text[]", nullable: false),
                    correos_copia = table.Column<List<string>>(type: "text[]", nullable: false),
                    texto_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    membrete_id = table.Column<Guid>(type: "uuid", nullable: true),
                    representante_legal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    peticionario_snapshot = table.Column<string>(type: "jsonb", nullable: false),
                    datos_documento = table.Column<string>(type: "jsonb", nullable: true),
                    documento_archivo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    anexos = table.Column<string>(type: "jsonb", nullable: false),
                    enviado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    enviada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    fecha_radicacion = table.Column<DateOnly>(type: "date", nullable: true),
                    fecha_limite_respuesta_ot = table.Column<DateOnly>(type: "date", nullable: true),
                    radicado_organismo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    soporte_radicacion_archivo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    radicada_por = table.Column<Guid>(type: "uuid", nullable: true),
                    clave_solicitud = table.Column<Guid>(type: "uuid", nullable: true),
                    parte_solicitud = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)1),
                    intentos = table.Column<short>(type: "smallint", nullable: false),
                    tomada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_fallo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_carta_dp", x => x.id);
                    table.UniqueConstraint("ak_cartas_dp_tenant_id_id", x => new { x.tenant_id, x.id });
                    table.CheckConstraint("ck_carta_dp_total", "total BETWEEN 1 AND 250");
                    table.ForeignKey(
                        name: "fk_carta_dp_membretes_empresa_membrete_id",
                        column: x => x.membrete_id,
                        principalSchema: "comparendos",
                        principalTable: "membrete_empresa",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_carta_dp_organismo_transito_organismo_transito_id",
                        column: x => x.organismo_transito_id,
                        principalSchema: "comparendos",
                        principalTable: "organismo_transito",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_carta_dp_textos_dp_version_texto_version_id",
                        column: x => x.texto_version_id,
                        principalSchema: "comparendos",
                        principalTable: "texto_dp_version",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_carta_dp_tipologia_dp_tipologia_id",
                        column: x => x.tipologia_id,
                        principalSchema: "comparendos",
                        principalTable: "tipologia_dp",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "carta_dp_insistencia",
                schema: "comparendos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    carta_id = table.Column<Guid>(type: "uuid", nullable: false),
                    numero = table.Column<short>(type: "smallint", nullable: false),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actualizado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    radicado = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    canal = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    estado = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    total = table.Column<int>(type: "integer", nullable: false),
                    correos_destino = table.Column<List<string>>(type: "text[]", nullable: false),
                    correos_copia = table.Column<List<string>>(type: "text[]", nullable: false),
                    texto_version_id = table.Column<Guid>(type: "uuid", nullable: true),
                    membrete_id = table.Column<Guid>(type: "uuid", nullable: true),
                    representante_legal_id = table.Column<Guid>(type: "uuid", nullable: true),
                    peticionario_snapshot = table.Column<string>(type: "jsonb", nullable: false),
                    datos_documento = table.Column<string>(type: "jsonb", nullable: true),
                    documento_archivo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    anexos = table.Column<string>(type: "jsonb", nullable: false),
                    enviado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    enviada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    fecha_radicacion = table.Column<DateOnly>(type: "date", nullable: true),
                    fecha_limite_respuesta_ot = table.Column<DateOnly>(type: "date", nullable: true),
                    radicado_organismo = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    soporte_radicacion_archivo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    radicada_por = table.Column<Guid>(type: "uuid", nullable: true),
                    clave_solicitud = table.Column<Guid>(type: "uuid", nullable: true),
                    parte_solicitud = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)1),
                    intentos = table.Column<short>(type: "smallint", nullable: false),
                    tomada_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    motivo_fallo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_carta_dp_insistencia", x => x.id);
                    table.CheckConstraint("ck_carta_dp_insistencia_total", "total BETWEEN 1 AND 250");
                    table.ForeignKey(
                        name: "fk_carta_dp_insistencia_carta_dp_tenant_id_carta_id",
                        columns: x => new { x.tenant_id, x.carta_id },
                        principalSchema: "comparendos",
                        principalTable: "carta_dp",
                        principalColumns: new[] { "tenant_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_carta_dp_insistencia_membretes_empresa_membrete_id",
                        column: x => x.membrete_id,
                        principalSchema: "comparendos",
                        principalTable: "membrete_empresa",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_carta_dp_insistencia_textos_dp_version_texto_version_id",
                        column: x => x.texto_version_id,
                        principalSchema: "comparendos",
                        principalTable: "texto_dp_version",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "carta_dp_insistencia_item",
                schema: "comparendos",
                columns: table => new
                {
                    insistencia_id = table.Column<Guid>(type: "uuid", nullable: false),
                    derecho_peticion_id = table.Column<Guid>(type: "uuid", nullable: false),
                    respuesta_anterior = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_carta_dp_insistencia_item", x => new { x.insistencia_id, x.derecho_peticion_id });
                    table.ForeignKey(
                        name: "fk_carta_dp_insistencia_item_carta_dp_insistencia_insistencia_",
                        column: x => x.insistencia_id,
                        principalSchema: "comparendos",
                        principalTable: "carta_dp_insistencia",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_carta_dp_insistencia_item_derecho_peticion_derecho_peticion",
                        column: x => x.derecho_peticion_id,
                        principalSchema: "comparendos",
                        principalTable: "derecho_peticion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_derecho_peticion_carta_id",
                schema: "comparendos",
                table: "derecho_peticion",
                column: "carta_id");

            migrationBuilder.CreateIndex(
                name: "ix_comunicacion_saliente_por_enviar",
                schema: "comparendos",
                table: "comunicacion_saliente",
                column: "creado_en",
                filter: "estado = 'Pendiente'");

            migrationBuilder.CreateIndex(
                name: "ix_derecho_peticion_por_vencer",
                schema: "comparendos",
                table: "derecho_peticion",
                columns: new[] { "tenant_id", "fecha_limite_respuesta_ot" },
                filter: "estado = 'Enviado' AND (respuesta_sentido IS NULL OR respuesta_sentido = 'SinFondo')");

            migrationBuilder.CreateIndex(
                name: "ix_derecho_peticion_radicado",
                schema: "comparendos",
                table: "derecho_peticion",
                column: "radicado",
                unique: true,
                filter: "carta_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_derecho_peticion_tenant_id_carta_id_orden",
                schema: "comparendos",
                table: "derecho_peticion",
                columns: new[] { "tenant_id", "carta_id", "orden" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_correo_entrante_carta_id",
                schema: "comparendos",
                table: "correo_entrante",
                column: "carta_id",
                filter: "carta_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_correo_entrante_carta_insistencia_id",
                schema: "comparendos",
                table: "correo_entrante",
                column: "carta_insistencia_id",
                filter: "carta_insistencia_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_comunicacion_saliente_carta_id",
                schema: "comparendos",
                table: "comunicacion_saliente",
                column: "carta_id",
                filter: "carta_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_comunicacion_saliente_carta_insistencia_id",
                schema: "comparendos",
                table: "comunicacion_saliente",
                column: "carta_insistencia_id",
                filter: "carta_insistencia_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_camara_carga_cargada_en",
                schema: "comparendos",
                table: "camara_carga",
                column: "cargada_en");

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_automaticas",
                schema: "comparendos",
                table: "carta_dp",
                columns: new[] { "tenant_id", "creado_en" },
                filter: "envio_automatico");

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_creado_en",
                schema: "comparendos",
                table: "carta_dp",
                column: "creado_en",
                filter: "estado = 'EnPreparacion'");

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_membrete_id",
                schema: "comparendos",
                table: "carta_dp",
                column: "membrete_id");

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_organismo_transito_id",
                schema: "comparendos",
                table: "carta_dp",
                column: "organismo_transito_id");

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_radicado",
                schema: "comparendos",
                table: "carta_dp",
                column: "radicado",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_radicado_organismo",
                schema: "comparendos",
                table: "carta_dp",
                column: "radicado_organismo",
                filter: "radicado_organismo IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_tenant_id_clave_solicitud_parte_solicitud",
                schema: "comparendos",
                table: "carta_dp",
                columns: new[] { "tenant_id", "clave_solicitud", "parte_solicitud" },
                unique: true,
                filter: "clave_solicitud IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_tenant_id_estado_creado_en",
                schema: "comparendos",
                table: "carta_dp",
                columns: new[] { "tenant_id", "estado", "creado_en" });

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_tenant_id_fecha_radicacion",
                schema: "comparendos",
                table: "carta_dp",
                columns: new[] { "tenant_id", "fecha_radicacion" });

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_tenant_id_organismo_transito_id",
                schema: "comparendos",
                table: "carta_dp",
                columns: new[] { "tenant_id", "organismo_transito_id" });

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_tenant_id_propietario_documento",
                schema: "comparendos",
                table: "carta_dp",
                columns: new[] { "tenant_id", "propietario_documento" });

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_texto_version_id",
                schema: "comparendos",
                table: "carta_dp",
                column: "texto_version_id");

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_tipologia_id",
                schema: "comparendos",
                table: "carta_dp",
                column: "tipologia_id");

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_insistencia_carta_id_numero",
                schema: "comparendos",
                table: "carta_dp_insistencia",
                columns: new[] { "carta_id", "numero" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_insistencia_creado_en",
                schema: "comparendos",
                table: "carta_dp_insistencia",
                column: "creado_en",
                filter: "estado = 'EnPreparacion'");

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_insistencia_membrete_id",
                schema: "comparendos",
                table: "carta_dp_insistencia",
                column: "membrete_id");

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_insistencia_radicado",
                schema: "comparendos",
                table: "carta_dp_insistencia",
                column: "radicado",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_insistencia_tenant_id_carta_id",
                schema: "comparendos",
                table: "carta_dp_insistencia",
                columns: new[] { "tenant_id", "carta_id" });

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_insistencia_tenant_id_clave_solicitud_parte_solici",
                schema: "comparendos",
                table: "carta_dp_insistencia",
                columns: new[] { "tenant_id", "clave_solicitud", "parte_solicitud" },
                unique: true,
                filter: "clave_solicitud IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_insistencia_texto_version_id",
                schema: "comparendos",
                table: "carta_dp_insistencia",
                column: "texto_version_id");

            migrationBuilder.CreateIndex(
                name: "ux_carta_dp_insistencia_abierta",
                schema: "comparendos",
                table: "carta_dp_insistencia",
                column: "carta_id",
                unique: true,
                filter: "estado IN ('EnPreparacion', 'Enviando', 'PorRadicar', 'EnvioFallido')");

            migrationBuilder.CreateIndex(
                name: "ix_carta_dp_insistencia_item_derecho_peticion_id",
                schema: "comparendos",
                table: "carta_dp_insistencia_item",
                column: "derecho_peticion_id");

            migrationBuilder.CreateIndex(
                name: "ix_membrete_empresa_clave_publica",
                schema: "comparendos",
                table: "membrete_empresa",
                column: "clave_publica",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_membrete_empresa_tenant_id_numero_version",
                schema: "comparendos",
                table: "membrete_empresa",
                columns: new[] { "tenant_id", "numero_version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_membrete_empresa_borrador",
                schema: "comparendos",
                table: "membrete_empresa",
                column: "tenant_id",
                unique: true,
                filter: "estado = 'Borrador'");

            migrationBuilder.CreateIndex(
                name: "ux_membrete_empresa_publicado",
                schema: "comparendos",
                table: "membrete_empresa",
                column: "tenant_id",
                unique: true,
                filter: "estado = 'Publicado'");

            migrationBuilder.CreateIndex(
                name: "ix_organismo_camara_organismo_transito_id_departamento_municip",
                schema: "comparendos",
                table: "organismo_camara",
                columns: new[] { "organismo_transito_id", "departamento", "municipio", "solicitante" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_texto_dp_version_basada_en_id",
                schema: "comparendos",
                table: "texto_dp_version",
                column: "basada_en_id");

            migrationBuilder.CreateIndex(
                name: "ix_texto_dp_version_tenant_id_numero_version",
                schema: "comparendos",
                table: "texto_dp_version",
                columns: new[] { "tenant_id", "numero_version" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ux_texto_dp_version_aprobada",
                schema: "comparendos",
                table: "texto_dp_version",
                column: "tenant_id",
                unique: true,
                filter: "estado = 'Aprobada'")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ux_texto_dp_version_borrador",
                schema: "comparendos",
                table: "texto_dp_version",
                column: "tenant_id",
                unique: true,
                filter: "estado = 'Borrador'")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.AddForeignKey(
                name: "fk_comunicacion_saliente_carta_dp_insistencias_carta_insistenc",
                schema: "comparendos",
                table: "comunicacion_saliente",
                column: "carta_insistencia_id",
                principalSchema: "comparendos",
                principalTable: "carta_dp_insistencia",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_comunicacion_saliente_cartas_dp_carta_id",
                schema: "comparendos",
                table: "comunicacion_saliente",
                column: "carta_id",
                principalSchema: "comparendos",
                principalTable: "carta_dp",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_correo_entrante_carta_dp_carta_id",
                schema: "comparendos",
                table: "correo_entrante",
                column: "carta_id",
                principalSchema: "comparendos",
                principalTable: "carta_dp",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_correo_entrante_carta_dp_insistencia_carta_insistencia_id",
                schema: "comparendos",
                table: "correo_entrante",
                column: "carta_insistencia_id",
                principalSchema: "comparendos",
                principalTable: "carta_dp_insistencia",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_derecho_peticion_cartas_dp_tenant_id_carta_id",
                schema: "comparendos",
                table: "derecho_peticion",
                columns: new[] { "tenant_id", "carta_id" },
                principalSchema: "comparendos",
                principalTable: "carta_dp",
                principalColumns: new[] { "tenant_id", "id" },
                onDelete: ReferentialAction.Restrict);

            // Una carta por cada DP que ya existe, para que todo lo enviado se vea igual en la bandeja de cartas. La carta lleva el
            // id de su DP: así el enlace no depende de ninguna búsqueda. Un DP con un organismo que ya no está en el catálogo se
            // queda sin carta (no debe impedir que el servicio arranque). El décimo dígito de un NIT se quita solo si es el de verificación.
            migrationBuilder.Sql("""
                INSERT INTO comparendos.carta_dp (id, tenant_id, radicado, propietario_documento, propietario_nombre, organismo_transito_id,
                    tipologia_id, canal, estado, total, valor_total, correos_destino, correos_copia, representante_legal_id,
                    peticionario_snapshot, documento_archivo_id, anexos, envio_automatico, enviado_por, enviada_en, fecha_radicacion,
                    fecha_limite_respuesta_ot, radicado_organismo, parte_solicitud, intentos, creado_en, creado_por)
                SELECT d.id, d.tenant_id, d.radicado,
                    CASE WHEN length(p.doc) = 10 AND (c.tipo_documento_infractor = 'NIT'
                            OR (c.tipo_documento_infractor IS NULL AND left(p.doc, 9) = p.nit))
                            AND right(p.doc, 1)::int = (SELECT CASE WHEN s.r > 1 THEN 11 - s.r ELSE s.r END
                                FROM (SELECT sum(substr(p.doc, g, 1)::int * (ARRAY[41,37,29,23,19,17,13,7,3])[g]) % 11 AS r FROM generate_series(1, 9) g) s)
                            THEN left(p.doc, 9)
                         ELSE left(COALESCE(NULLIF(p.doc, ''), p.nit), 20) END,
                    c.nombre_infractor, d.organismo_transito_id, t.id, 'Correo',
                    CASE d.estado WHEN 'Respondido' THEN 'Enviada' WHEN 'Enviado' THEN 'Enviada' ELSE d.estado END,
                    1, d.valor_al_radicar, d.correos_destino, '{}', d.representante_legal_id, d.peticionario_snapshot, d.documento_archivo_id,
                    '[]', d.envio_automatico, NULLIF(d.enviado_por, '00000000-0000-0000-0000-000000000000'),
                    CASE WHEN d.estado IN ('Enviado', 'Respondido')
                         THEN (SELECT min(k.enviado_en) FROM comparendos.comunicacion_saliente k WHERE k.id = ANY (d.comunicacion_ids || d.comunicacion_id)) END,
                    d.fecha_radicacion, d.fecha_limite_respuesta_ot, d.radicado_organismo, 1, 0, d.creado_en, d.creado_por
                FROM comparendos.derecho_peticion d
                JOIN comparendos.comparendo c ON c.id = d.comparendo_id
                JOIN comparendos.organismo_transito o ON o.id = d.organismo_transito_id
                LEFT JOIN comparendos.tipologia_dp t ON t.id = d.tipologia_id
                CROSS JOIN LATERAL (SELECT
                    ltrim(regexp_replace(COALESCE(c.numero_documento_infractor, ''), '\D', '', 'g'), '0') AS doc,
                    ltrim(regexp_replace(COALESCE(c.nit_consultado, ''), '\D', '', 'g'), '0') AS nit) p;

                UPDATE comparendos.derecho_peticion d SET carta_id = d.id
                WHERE EXISTS (SELECT 1 FROM comparendos.carta_dp k WHERE k.id = d.id);

                UPDATE comparendos.comunicacion_saliente k SET carta_id = x.carta_id
                FROM (SELECT d.carta_id, unnest(d.comunicacion_ids || d.comunicacion_id) AS comunicacion_id
                      FROM comparendos.derecho_peticion d WHERE d.carta_id IS NOT NULL) x
                WHERE k.id = x.comunicacion_id;

                -- Los correos de intentos anteriores: el reintento reemplaza la lista del DP, pero siguen siendo de la misma carta.
                UPDATE comparendos.comunicacion_saliente k SET carta_id = d.carta_id
                FROM comparendos.derecho_peticion d
                WHERE k.carta_id IS NULL AND k.tipo = 'DpOt' AND k.comparendo_id = d.comparendo_id AND k.tenant_id = d.tenant_id AND d.carta_id IS NOT NULL;

                UPDATE comparendos.correo_entrante e SET carta_id = d.carta_id
                FROM comparendos.derecho_peticion d WHERE d.id = e.derecho_peticion_id AND d.carta_id IS NOT NULL;
                """);

            // El envío automático se apaga en todas las empresas y se vuelve a encender a propósito, una por una: hasta hoy enviaba solo las
            // tipologías marcadas, y con las cartas enviaría todo lo que tenga algún argumento. La auditoría dice cuáles lo tenían encendido.
            migrationBuilder.Sql("""
                INSERT INTO comparendos.auditoria_configuracion (id, tenant_id, entidad, entidad_id, accion, cambios, usuario_id, usuario_nombre, registrado_en)
                SELECT gen_random_uuid(), e.tenant_id, 'configuracion_empresa', e.tenant_id::text, 'DESACTIVAR',
                    '[{"campo": "dp_automatico_activo", "anterior": true, "nuevo": false}]', '00000000-0000-0000-0000-000000000000', 'FLIT (cambio a cartas)', now()
                FROM comparendos.configuracion_empresa e WHERE e.dp_automatico_activo;

                UPDATE comparendos.configuracion_empresa SET dp_automatico_activo = false WHERE dp_automatico_activo;

                -- Ya nadie procesa los envíos masivos de antes: lo que faltaba se cierra con su motivo, para que no quede en curso para siempre.
                UPDATE comparendos.lote_dp_item SET estado = 'Omitido', motivo = 'El envío masivo ahora se hace con cartas. Arma una carta con este comparendo.'
                WHERE estado = 'Pendiente';

                UPDATE comparendos.lote_dp l SET estado = CASE WHEN l.fallidos > 0 THEN 'CompletadoConErrores' ELSE 'Completado' END, terminado_en = now(),
                    omitidos = (SELECT count(*) FROM comparendos.lote_dp_item i WHERE i.lote_id = l.id AND i.estado = 'Omitido')
                WHERE l.estado = 'EnCurso';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Las cartas de antes repiten el id de su derecho de petición. Si hay otras, o insistencias, quitarlas borraría escritos que ya
            // recibió un organismo. Y una de antes pudo quedar con un estado, una respuesta o un evento que la versión anterior no sabe leer.
            // Desde ese momento la única vuelta atrás es el respaldo.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM comparendos.carta_dp_insistencia)
                        OR EXISTS (SELECT 1 FROM comparendos.carta_dp k WHERE NOT EXISTS (SELECT 1 FROM comparendos.derecho_peticion d WHERE d.id = k.id))
                        OR EXISTS (SELECT 1 FROM comparendos.derecho_peticion d WHERE d.estado = 'PorRadicar' OR d.respuesta_sentido = 'SinFondo')
                        OR EXISTS (SELECT 1 FROM comparendos.timeline_evento t
                                   WHERE t.tipo IN ('DpPorRadicar', 'DpRadicado', 'DpInsistenciaEnviada', 'DpInsistenciaFallida', 'DpDescartado')) THEN
                        RAISE EXCEPTION 'Ya hay cartas, insistencias o respuestas de la versión nueva: al devolver esta migración se perderían, o la anterior no podría leerlas. Usa el respaldo.';
                    END IF;
                END $$;

                -- Solo es una sugerencia, y la pone sola la lectura del buzón: la versión anterior no la sabe leer.
                UPDATE comparendos.correo_entrante SET sentido_sugerido = NULL WHERE sentido_sugerido = 'SinFondo';

                -- La versión anterior no conoce este trabajo y no arranca si lo encuentra.
                DELETE FROM comparendos.trabajo_programado WHERE tipo = 'RegistroCamaras';
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_comunicacion_saliente_carta_dp_insistencias_carta_insistenc",
                schema: "comparendos",
                table: "comunicacion_saliente");

            migrationBuilder.DropForeignKey(
                name: "fk_comunicacion_saliente_cartas_dp_carta_id",
                schema: "comparendos",
                table: "comunicacion_saliente");

            migrationBuilder.DropForeignKey(
                name: "fk_correo_entrante_carta_dp_carta_id",
                schema: "comparendos",
                table: "correo_entrante");

            migrationBuilder.DropForeignKey(
                name: "fk_correo_entrante_carta_dp_insistencia_carta_insistencia_id",
                schema: "comparendos",
                table: "correo_entrante");

            migrationBuilder.DropForeignKey(
                name: "fk_derecho_peticion_cartas_dp_tenant_id_carta_id",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.DropTable(
                name: "camara_autorizada",
                schema: "comparendos");

            migrationBuilder.DropTable(
                name: "camara_carga",
                schema: "comparendos");

            migrationBuilder.DropTable(
                name: "carta_dp_insistencia_item",
                schema: "comparendos");

            migrationBuilder.DropTable(
                name: "organismo_camara",
                schema: "comparendos");

            migrationBuilder.DropTable(
                name: "organismo_canal_dp",
                schema: "comparendos");

            migrationBuilder.DropTable(
                name: "carta_dp_insistencia",
                schema: "comparendos");

            migrationBuilder.DropTable(
                name: "carta_dp",
                schema: "comparendos");

            migrationBuilder.DropTable(
                name: "membrete_empresa",
                schema: "comparendos");

            migrationBuilder.DropTable(
                name: "texto_dp_version",
                schema: "comparendos");

            migrationBuilder.DropIndex(
                name: "ix_derecho_peticion_carta_id",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.DropIndex(
                name: "ix_comunicacion_saliente_por_enviar",
                schema: "comparendos",
                table: "comunicacion_saliente");

            migrationBuilder.DropIndex(
                name: "ix_derecho_peticion_por_vencer",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.DropIndex(
                name: "ix_derecho_peticion_radicado",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.DropIndex(
                name: "ix_derecho_peticion_tenant_id_carta_id_orden",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.DropIndex(
                name: "ix_correo_entrante_carta_id",
                schema: "comparendos",
                table: "correo_entrante");

            migrationBuilder.DropIndex(
                name: "ix_correo_entrante_carta_insistencia_id",
                schema: "comparendos",
                table: "correo_entrante");

            migrationBuilder.DropIndex(
                name: "ix_comunicacion_saliente_carta_id",
                schema: "comparendos",
                table: "comunicacion_saliente");

            migrationBuilder.DropIndex(
                name: "ix_comunicacion_saliente_carta_insistencia_id",
                schema: "comparendos",
                table: "comunicacion_saliente");

            migrationBuilder.DropColumn(
                name: "ciudad_notificacion",
                schema: "comparendos",
                table: "representante_legal");

            migrationBuilder.DropColumn(
                name: "tipo_flota",
                schema: "comparendos",
                table: "identificacion_monitoreada");

            migrationBuilder.DropColumn(
                name: "argumentos",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.DropColumn(
                name: "carta_id",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.DropColumn(
                name: "orden",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.DropColumn(
                name: "carta_id",
                schema: "comparendos",
                table: "correo_entrante");

            migrationBuilder.DropColumn(
                name: "carta_insistencia_id",
                schema: "comparendos",
                table: "correo_entrante");

            migrationBuilder.DropColumn(
                name: "tipo_flota",
                schema: "comparendos",
                table: "configuracion_empresa");

            migrationBuilder.DropColumn(
                name: "carta_id",
                schema: "comparendos",
                table: "comunicacion_saliente");

            migrationBuilder.DropColumn(
                name: "carta_insistencia_id",
                schema: "comparendos",
                table: "comunicacion_saliente");

            migrationBuilder.AlterColumn<Guid>(
                name: "tipologia_id",
                schema: "comparendos",
                table: "derecho_peticion",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "plantilla_version_id",
                schema: "comparendos",
                table: "derecho_peticion",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "documento_archivo_id",
                schema: "comparendos",
                table: "derecho_peticion",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_derecho_peticion_radicado",
                schema: "comparendos",
                table: "derecho_peticion",
                column: "radicado",
                unique: true);
        }
    }
}
