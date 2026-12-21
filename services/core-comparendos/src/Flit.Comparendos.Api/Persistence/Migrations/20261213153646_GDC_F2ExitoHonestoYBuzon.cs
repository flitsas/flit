using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Flit.Comparendos.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GDC_F2ExitoHonestoYBuzon : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "confirmacion_motivo",
                schema: "comparendos",
                table: "derecho_peticion",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "confirmada_en",
                schema: "comparendos",
                table: "derecho_peticion",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "confirmada_por",
                schema: "comparendos",
                table: "derecho_peticion",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "radicado_organismo",
                schema: "comparendos",
                table: "derecho_peticion",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "estado_cartera",
                schema: "comparendos",
                table: "comparendo",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "estado_cartera_codigo",
                schema: "comparendos",
                table: "comparendo",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "estado_pago",
                schema: "comparendos",
                table: "comparendo",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "fecha_coactivo",
                schema: "comparendos",
                table: "comparendo",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "liquidacion_impresa",
                schema: "comparendos",
                table: "comparendo",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "numero_coactivo",
                schema: "comparendos",
                table: "comparendo",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "posee_curso",
                schema: "comparendos",
                table: "comparendo",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "referencia_pago",
                schema: "comparendos",
                table: "comparendo",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "valor_intereses",
                schema: "comparendos",
                table: "comparendo",
                type: "numeric(14,2)",
                precision: 14,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "buzon_estado",
                schema: "comparendos",
                columns: table => new
                {
                    id = table.Column<short>(type: "smallint", nullable: false),
                    cursor = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    ultima_lectura_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ultimo_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_buzon_estado", x => x.id);
                    table.CheckConstraint("ck_buzon_estado_una_fila", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "correo_entrante",
                schema: "comparendos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    message_id = table.Column<string>(type: "character varying(998)", maxLength: 998, nullable: false),
                    remitente = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    asunto = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    recibido_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cuerpo = table.Column<string>(type: "text", nullable: true),
                    clasificacion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    estado = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false, defaultValue: "Pendiente"),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: true),
                    derecho_peticion_id = table.Column<Guid>(type: "uuid", nullable: true),
                    comparendo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    confianza = table.Column<decimal>(type: "numeric(4,3)", precision: 4, scale: 3, nullable: true),
                    metodo_asociacion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    asociado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    asociado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sentido_sugerido = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    datos_extraidos = table.Column<string>(type: "jsonb", nullable: false),
                    intentos = table.Column<int>(type: "integer", nullable: false),
                    ultimo_error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    creado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    creado_por = table.Column<Guid>(type: "uuid", nullable: true),
                    actualizado_en = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    actualizado_por = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_correo_entrante", x => x.id);
                    table.CheckConstraint("ck_correo_entrante_asociado_con_empresa", "estado <> 'Asociado' OR tenant_id IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_correo_entrante_comparendo_comparendo_id",
                        column: x => x.comparendo_id,
                        principalSchema: "comparendos",
                        principalTable: "comparendo",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_correo_entrante_derecho_peticion_derecho_peticion_id",
                        column: x => x.derecho_peticion_id,
                        principalSchema: "comparendos",
                        principalTable: "derecho_peticion",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "correo_entrante_adjunto",
                schema: "comparendos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    correo_id = table.Column<Guid>(type: "uuid", nullable: false),
                    archivo_id = table.Column<Guid>(type: "uuid", nullable: false),
                    nombre = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    content_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    tamano_bytes = table.Column<long>(type: "bigint", nullable: false),
                    sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_correo_entrante_adjunto", x => x.id);
                    table.ForeignKey(
                        name: "fk_correo_entrante_adjunto_correo_entrante_correo_id",
                        column: x => x.correo_id,
                        principalSchema: "comparendos",
                        principalTable: "correo_entrante",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_derecho_peticion_radicado_organismo",
                schema: "comparendos",
                table: "derecho_peticion",
                column: "radicado_organismo",
                filter: "radicado_organismo IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_correo_entrante_comparendo_id",
                schema: "comparendos",
                table: "correo_entrante",
                column: "comparendo_id");

            migrationBuilder.CreateIndex(
                name: "ix_correo_entrante_derecho_peticion_id",
                schema: "comparendos",
                table: "correo_entrante",
                column: "derecho_peticion_id");

            migrationBuilder.CreateIndex(
                name: "ix_correo_entrante_estado_recibido_en",
                schema: "comparendos",
                table: "correo_entrante",
                columns: new[] { "estado", "recibido_en" });

            migrationBuilder.CreateIndex(
                name: "ix_correo_entrante_message_id",
                schema: "comparendos",
                table: "correo_entrante",
                column: "message_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_correo_entrante_tenant_id_recibido_en",
                schema: "comparendos",
                table: "correo_entrante",
                columns: new[] { "tenant_id", "recibido_en" });

            migrationBuilder.CreateIndex(
                name: "ix_correo_entrante_adjunto_correo_id_archivo_id",
                schema: "comparendos",
                table: "correo_entrante_adjunto",
                columns: new[] { "correo_id", "archivo_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_correo_entrante_adjunto_sha256",
                schema: "comparendos",
                table: "correo_entrante_adjunto",
                column: "sha256");
            // Frente 2 · ajuste de los favorables automáticos existentes. Sacar dump antes de desplegar: el Down solo deshace el sentido.
            // 1) Si el comparendo está activo o pagado, el «éxito» era falso: el DP vuelve a esperar respuesta.
            migrationBuilder.Sql("""
                WITH rev AS (
                  UPDATE comparendos.derecho_peticion dp
                     SET estado = 'Enviado', respuesta_sentido = NULL, respuesta_origen = NULL,
                         respuesta_fecha = NULL, respuesta_registrada_en = NULL
                    FROM comparendos.comparendo c
                   WHERE c.id = dp.comparendo_id
                     AND dp.respuesta_origen = 'AutomaticaDesaparicion'
                     AND (c.activo OR c.pagado OR c.estado_cambio_contraventor = 'AceptadoOt')
                  RETURNING dp.id, dp.tenant_id, dp.comparendo_id, dp.radicado, c.pagado, (c.estado_cambio_contraventor = 'AceptadoOt' AND NOT c.pagado) AS trasladado
                ), gestion AS (
                  UPDATE comparendos.comparendo c SET estado_gestion = 'DpEnviado'
                    FROM rev WHERE c.id = rev.comparendo_id AND c.estado_gestion = 'RespuestaOt'
                  RETURNING c.id
                )
                INSERT INTO comparendos.timeline_evento
                  (id, tenant_id, comparendo_id, tipo, ocurrido_en, actor_tipo, actor_usuario_id, actor_nombre, descripcion, relacionado_tipo, relacionado_id)
                SELECT gen_random_uuid(), rev.tenant_id, rev.comparendo_id,
                       CASE WHEN rev.pagado THEN 'DpRevertidoPago' WHEN rev.trasladado THEN 'DpRevertidoTraslado' ELSE 'DpRevertidoReaparicion' END,
                       now(), 'Sistema', NULL, 'Sistema',
                       'El DP ' || rev.radicado || ' se había marcado favorable porque el comparendo dejó de aparecer, pero '
                         || CASE WHEN rev.pagado THEN 'está pagado' WHEN rev.trasladado THEN 'se aceptó el cambio de contraventor' ELSE 'volvió a aparecer' END
                         || ': vuelve a esperar la respuesta del organismo.',
                       'derecho_peticion', rev.id
                  FROM rev;
                """);

            // 2) El resto de favorables automáticos queda «por confirmar»; el trabajo de confirmación decide.
            migrationBuilder.Sql("""
                UPDATE comparendos.derecho_peticion
                   SET respuesta_sentido = 'FavorablePorConfirmar'
                 WHERE respuesta_origen = 'AutomaticaDesaparicion' AND respuesta_sentido = 'Favorable';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Volver al código anterior: el enum viejo no conoce FavorablePorConfirmar ni los eventos nuevos.
            migrationBuilder.Sql("""
                UPDATE comparendos.derecho_peticion SET respuesta_sentido = 'Favorable' WHERE respuesta_sentido = 'FavorablePorConfirmar';
                DELETE FROM comparendos.timeline_evento
                 WHERE tipo IN ('DpFavorablePorConfirmar','DpConfirmado','DpRevertidoReaparicion','DpRevertidoPago','DpRevertidoTraslado','CorreoOrganismoAsociado');
                """);

            migrationBuilder.DropTable(
                name: "buzon_estado",
                schema: "comparendos");

            migrationBuilder.DropTable(
                name: "correo_entrante_adjunto",
                schema: "comparendos");

            migrationBuilder.DropTable(
                name: "correo_entrante",
                schema: "comparendos");

            migrationBuilder.DropIndex(
                name: "ix_derecho_peticion_radicado_organismo",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.DropColumn(
                name: "confirmacion_motivo",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.DropColumn(
                name: "confirmada_en",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.DropColumn(
                name: "confirmada_por",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.DropColumn(
                name: "radicado_organismo",
                schema: "comparendos",
                table: "derecho_peticion");

            migrationBuilder.DropColumn(
                name: "estado_cartera",
                schema: "comparendos",
                table: "comparendo");

            migrationBuilder.DropColumn(
                name: "estado_cartera_codigo",
                schema: "comparendos",
                table: "comparendo");

            migrationBuilder.DropColumn(
                name: "estado_pago",
                schema: "comparendos",
                table: "comparendo");

            migrationBuilder.DropColumn(
                name: "fecha_coactivo",
                schema: "comparendos",
                table: "comparendo");

            migrationBuilder.DropColumn(
                name: "liquidacion_impresa",
                schema: "comparendos",
                table: "comparendo");

            migrationBuilder.DropColumn(
                name: "numero_coactivo",
                schema: "comparendos",
                table: "comparendo");

            migrationBuilder.DropColumn(
                name: "posee_curso",
                schema: "comparendos",
                table: "comparendo");

            migrationBuilder.DropColumn(
                name: "referencia_pago",
                schema: "comparendos",
                table: "comparendo");

            migrationBuilder.DropColumn(
                name: "valor_intereses",
                schema: "comparendos",
                table: "comparendo");
        }
    }
}
