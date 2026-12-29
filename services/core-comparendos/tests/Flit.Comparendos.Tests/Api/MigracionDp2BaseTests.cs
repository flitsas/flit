using Flit.Comparendos.Api.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// DP 2.0 — la migración <c>GDC_DP2Base</c> sobre una base propia: cada DP que ya existe queda en una carta de un comparendo, sin
/// tumbar el arranque si un dato viejo no cuadra, y se puede devolver. Sin Postgres se omite en local y falla en CI.
/// </summary>
public sealed class MigracionDp2BaseTests : IAsyncLifetime
{
    private const string Anterior = "20261222001227_GDC_15219_AusenciasConsecutivas";
    private const string Objetivo = "GDC_DP2Base";
    private static readonly Guid Tenant = Guid.Parse("0199a000-0000-7000-8000-00000000000a");
    private static readonly Guid Organismo = Guid.Parse("0199a000-0000-7000-8000-0000000000c1");
    private static readonly Guid Tipologia = Guid.Parse("0199a000-0000-7000-8000-0000000000d1");

    private string _database = string.Empty;
    private string? _omitir;

    public async ValueTask InitializeAsync()
    {
        var server = Environment.GetEnvironmentVariable("ConnectionStrings__Core") ?? $"Host=127.0.0.1;Port=5432;Username={Environment.UserName}";
        _database = new NpgsqlConnectionStringBuilder(server) { Database = $"flit_cmp_{Guid.NewGuid():N}"[..30] }.ConnectionString;
        try
        {
            await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server) { Database = "postgres" }.ConnectionString);
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{new NpgsqlConnectionStringBuilder(_database).Database}\"", admin);
            await create.ExecuteNonQueryAsync();
        }
        catch (NpgsqlException ex) when (!string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            _omitir = $"Postgres no alcanzable: {ex.Message}";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_omitir is not null)
            return;
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_database) { Database = "postgres" }.ConnectionString);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{new NpgsqlConnectionStringBuilder(_database).Database}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task CadaDpExistente_QuedaEnSuCarta_YSePuedeDevolver()
    {
        Assert.SkipWhen(_omitir is not null, _omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using var conexion = new NpgsqlConnection(_database);
        await conexion.OpenAsync(ct);
        var opciones = new DbContextOptionsBuilder<ComparendosDb>()
            .UseNpgsql(conexion, n => n.MigrationsHistoryTable("__EFMigrationsHistory", ComparendosDb.Schema))
            .UseSnakeCaseNamingConvention()
            .Options;
        await using var db = new ComparendosDb(opciones);
        var migrador = db.GetService<IMigrator>();
        await migrador.MigrateAsync(Anterior, cancellationToken: ct);

        await EjecutarAsync(conexion, """
            INSERT INTO comparendos.organismo_transito (id, codigo, nombre, activo_plataforma, correos_radicacion, permite_cambio_contraventor, sincronizado_en, creado_en)
            VALUES (@organismo, '99999000', 'Organismo de prueba', true, '{}', true, now(), now());
            INSERT INTO comparendos.tipologia_dp (id, codigo, nombre, descripcion_juridica, prefijo_radicado, estados_legales_permitidos, permite_masivo,
                plazo_respuesta_ot_dias_habiles, adjuntos_requeridos, alias_v2, activo, creado_en)
            VALUES (@tipologia, 'DCI', 'Caducidad', '', 'DCI', '{}', false, 15, '{}', '{}', true, now());
            """, ct);
        var enviado = await SembrarAsync(conexion, "1", "Enviado", "NIT", "9001234568", null, Organismo, ct);
        var respondido = await SembrarAsync(conexion, "2", "Respondido", null, "9001234568", "900123456", Organismo, ct);
        var fallido = await SembrarAsync(conexion, "3", "EnvioFallido", "CC", "1020304050", "900123456", Organismo, ct);
        var sinDocumento = await SembrarAsync(conexion, "4", "Enviando", null, null, "900.123.456", Organismo, ct);
        var personaNatural = await SembrarAsync(conexion, "6", "Enviado", "NIT", "1020304051", null, Organismo, ct);
        var sinOrganismo = await SembrarAsync(conexion, "5", "Enviado", "NIT", "900123456", null, Guid.NewGuid(), ct);
        // Los más antiguos guardaban un solo correo, sin la lista.
        await EjecutarAsync(conexion, $"UPDATE comparendos.derecho_peticion SET comunicacion_ids = '{"{}"}' WHERE id = '{respondido}'", ct);

        await migrador.MigrateAsync(Objetivo, cancellationToken: ct);

        var cartas = await LeerAsync(conexion, """
            SELECT d.id::text, k.estado, k.propietario_documento, k.total::text, k.radicado = d.radicado, d.orden::text, k.valor_total::text,
                (SELECT count(*) FROM comparendos.comunicacion_saliente m WHERE m.carta_id = k.id)::text,
                (SELECT count(*) FROM comparendos.correo_entrante e WHERE e.carta_id = k.id)::text,
                k.enviada_en IS NOT NULL
            FROM comparendos.derecho_peticion d JOIN comparendos.carta_dp k ON k.id = d.carta_id AND k.tenant_id = d.tenant_id
            """, ct);
        cartas.Should().HaveCount(5, "el DP con un organismo que no está en el catálogo se queda sin carta y no tumba la migración");
        cartas[enviado].Should().Equal(["Enviada", "900123456", "1", "True", "1", "150000.00", "3", "1", "True"], "el correo de un intento anterior también es de su carta");
        cartas[respondido].Should().Equal(["Enviada", "900123456", "1", "True", "1", "150000.00", "2", "1", "True"], "con un solo correo guardado también se sabe cuándo salió");
        cartas[fallido].Should().Equal(["EnvioFallido", "1020304050", "1", "True", "1", "150000.00", "3", "1", "False"], "una cédula de diez dígitos no lleva dígito de verificación, y lo que no llegó no tiene fecha de envío");
        cartas[personaNatural][1].Should().Be("1020304051", "el décimo dígito no es el de verificación: es la cédula de una persona");
        cartas[sinDocumento].Should().Equal("Enviando", "900123456", "1", "True", "1", "150000.00", "3", "1", "False");
        cartas.Should().NotContainKey(sinOrganismo);

        // Una segunda carta con el mismo radicado no entra; un segundo renglón con el radicado de su carta, sí.
        var repetida = () => EjecutarAsync(conexion, $"""
            INSERT INTO comparendos.carta_dp (id, tenant_id, radicado, propietario_documento, organismo_transito_id, canal, estado, total, correos_destino, correos_copia, peticionario_snapshot, anexos, intentos, creado_en)
            SELECT gen_random_uuid(), tenant_id, radicado, propietario_documento, organismo_transito_id, canal, estado, 1, '{"{}"}', '{"{}"}', '{"{}"}', '[]', 0, now() FROM comparendos.carta_dp WHERE id = '{enviado}'
            """, ct);
        (await repetida.Should().ThrowAsync<PostgresException>()).Which.ConstraintName.Should().Be("ix_carta_dp_radicado");

        // Un renglón nunca cuelga de la carta de otra empresa.
        var ajena = () => EjecutarAsync(conexion, $"UPDATE comparendos.derecho_peticion SET tenant_id = gen_random_uuid() WHERE id = '{enviado}'", ct);
        (await ajena.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.ForeignKeyViolation);

        // La versión nueva siembra al arrancar un trabajo que la anterior no conoce: si queda, la anterior no arranca.
        await EjecutarAsync(conexion, """
            INSERT INTO comparendos.trabajo_programado (id, tipo, expresion_cron, solo_dias_habiles, activo, creado_en)
            VALUES (gen_random_uuid(), 'RegistroCamaras', '30 4 * * *', false, true, now()), (gen_random_uuid(), 'LecturaBuzonDp', '*/10 * * * *', false, true, now());
            """, ct);
        // Con una carta de la versión nueva no se devuelve: borraría un escrito que ya recibió un organismo.
        await EjecutarAsync(conexion, $"""
            INSERT INTO comparendos.carta_dp (id, tenant_id, radicado, propietario_documento, organismo_transito_id, canal, estado, total, correos_destino, correos_copia, peticionario_snapshot, anexos, intentos, creado_en)
            SELECT @tenant, tenant_id, 'DP-NUEVA', propietario_documento, organismo_transito_id, canal, estado, 2, '{"{}"}', '{"{}"}', '{"{}"}', '[]', 0, now() FROM comparendos.carta_dp WHERE id = '{enviado}'
            """, ct);
        var conCartaNueva = () => migrador.MigrateAsync(Anterior, cancellationToken: ct);
        (await conCartaNueva.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain("Usa el respaldo");
        (await LeerAsync(conexion, "SELECT id::text, tipo FROM comparendos.trabajo_programado", ct)).Should().HaveCount(2, "no deja nada a medias");
        await EjecutarAsync(conexion, "DELETE FROM comparendos.carta_dp WHERE id = @tenant", ct);

        // Una carta de antes gestionada con la versión nueva tampoco: la anterior daría error al abrirla.
        foreach (var (gestion, deshacer) in new[]
        {
            ($"UPDATE comparendos.derecho_peticion SET respuesta_sentido = 'SinFondo' WHERE id = '{respondido}'", $"UPDATE comparendos.derecho_peticion SET respuesta_sentido = NULL WHERE id = '{respondido}'"),
            ($"UPDATE comparendos.derecho_peticion SET estado = 'PorRadicar' WHERE id = '{respondido}'", $"UPDATE comparendos.derecho_peticion SET estado = 'Respondido' WHERE id = '{respondido}'"),
            ($"""
                INSERT INTO comparendos.timeline_evento (id, tenant_id, comparendo_id, tipo, descripcion, actor_tipo, actor_nombre, ocurrido_en)
                SELECT @tenant, tenant_id, comparendo_id, 'DpPorRadicar', '', 'Usuario', '', now() FROM comparendos.derecho_peticion WHERE id = '{respondido}'
                """, "DELETE FROM comparendos.timeline_evento WHERE id = @tenant"),
        })
        {
            await EjecutarAsync(conexion, gestion, ct);
            (await conCartaNueva.Should().ThrowAsync<PostgresException>(gestion)).Which.MessageText.Should().Contain("Usa el respaldo");
            await EjecutarAsync(conexion, deshacer, ct);
        }

        // La sugerencia la pone sola la lectura del buzón: no impide devolver, se quita.
        await EjecutarAsync(conexion, "UPDATE comparendos.correo_entrante SET sentido_sugerido = 'SinFondo'", ct);

        await migrador.MigrateAsync(Anterior, cancellationToken: ct);
        (await LeerAsync(conexion, "SELECT id::text, estado FROM comparendos.derecho_peticion", ct)).Should().HaveCount(6, "devolver la migración no pierde DP");
        (await LeerAsync(conexion, "SELECT tipo, 'x' FROM comparendos.trabajo_programado", ct)).Keys.Should().Equal("LecturaBuzonDp");
        (await LeerAsync(conexion, "SELECT id::text, 'x' FROM comparendos.correo_entrante WHERE sentido_sugerido IS NOT NULL", ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task ElAutomatico_QuedaApagado_YLosLotesPendientesSeCierran()
    {
        Assert.SkipWhen(_omitir is not null, _omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using var conexion = new NpgsqlConnection(_database);
        await conexion.OpenAsync(ct);
        await using var db = new ComparendosDb(new DbContextOptionsBuilder<ComparendosDb>()
            .UseNpgsql(conexion, n => n.MigrationsHistoryTable("__EFMigrationsHistory", ComparendosDb.Schema)).UseSnakeCaseNamingConvention().Options);
        var migrador = db.GetService<IMigrator>();
        await migrador.MigrateAsync(Anterior, cancellationToken: ct);
        var (apagada, abierto, conFallos, cerrado) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await EjecutarAsync(conexion, """
            INSERT INTO comparendos.configuracion_empresa (tenant_id, has_right_petition_module, allows_contravener_consultation, allows_contravener_change, has_ocr_access,
                has_reportes_module, notification_channel, canal_correo, cc, bcc, tipo_integracion_conductor, conjunto_plantillas, requiere_representante_legal,
                destinatarios_reportes, correos_alerta_operativa, creado_en, dp_automatico_activo)
            SELECT e.id, true, false, false, false, false, 'Email', 'Flit', '[]', '[]', 'Ninguna', 'Flit', false, '{}', '{}', now(), e.activo
            FROM (VALUES (@tenant, true), (@apagada, false)) e (id, activo);
            INSERT INTO comparendos.lote_dp (id, tenant_id, tipologia_id, organismo_transito_id, estado, total, enviados, omitidos, fallidos, creado_por, creado_en, terminado_en)
            VALUES (@abierto, @tenant, @tipologia, @organismo, 'EnCurso', 3, 1, 1, 0, @tenant, now(), NULL),
                (@fallos, @tenant, @tipologia, @organismo, 'EnCurso', 2, 0, 0, 1, @tenant, now(), NULL),
                (@cerrado, @tenant, @tipologia, @organismo, 'Completado', 1, 1, 0, 0, @tenant, now(), '2026-12-01');
            INSERT INTO comparendos.lote_dp_item (id, lote_id, comparendo_id, estado, motivo)
            VALUES (gen_random_uuid(), @abierto, gen_random_uuid(), 'Enviado', NULL), (gen_random_uuid(), @abierto, gen_random_uuid(), 'Omitido', 'Ya tenía DP'),
                (gen_random_uuid(), @abierto, gen_random_uuid(), 'Pendiente', NULL), (gen_random_uuid(), @fallos, gen_random_uuid(), 'Fallido', 'Rebotó'),
                (gen_random_uuid(), @fallos, gen_random_uuid(), 'Pendiente', NULL), (gen_random_uuid(), @cerrado, gen_random_uuid(), 'Enviado', NULL);
            """, ct, ("apagada", apagada), ("abierto", abierto), ("fallos", conFallos), ("cerrado", cerrado));

        await migrador.MigrateAsync(Objetivo, cancellationToken: ct);

        var empresas = await LeerAsync(conexion, """
            SELECT e.tenant_id::text, e.dp_automatico_activo, (SELECT count(*) FROM comparendos.auditoria_configuracion a
                WHERE a.tenant_id = e.tenant_id AND a.entidad = 'configuracion_empresa' AND a.entidad_id = e.tenant_id::text AND a.accion = 'DESACTIVAR')::text
            FROM comparendos.configuracion_empresa e
            """, ct);
        empresas[Tenant.ToString()].Should().Equal(["False", "1"], "nadie empieza a enviar cartas sin que lo enciendan, y queda dicho que lo tenía encendido");
        empresas[apagada.ToString()].Should().Equal(["False", "0"], "la que ya estaba apagada no cambia");

        var lotes = await LeerAsync(conexion, """
            SELECT l.id::text, l.estado, l.omitidos::text, CASE WHEN l.terminado_en IS NULL THEN 'abierto' WHEN l.terminado_en = '2026-12-01' THEN 'antes' ELSE 'ahora' END,
                (SELECT count(*) FROM comparendos.lote_dp_item i WHERE i.lote_id = l.id AND i.motivo LIKE 'El envío masivo ahora%')::text
            FROM comparendos.lote_dp l
            """, ct);
        lotes[abierto.ToString()].Should().Equal(["Completado", "2", "ahora", "1"], "solo lo pendiente cambia de motivo");
        lotes[conFallos.ToString()].Should().Equal("CompletadoConErrores", "1", "ahora", "1");
        lotes[cerrado.ToString()].Should().Equal(["Completado", "0", "antes", "0"], "el que ya había terminado no se toca");
    }

    private static async Task<string> SembrarAsync(NpgsqlConnection conexion, string sufijo, string estado, string? tipo, string? documento, string? nit, Guid organismo, CancellationToken ct)
    {
        var (dp, comparendo) = (Guid.NewGuid(), Guid.NewGuid());
        await EjecutarAsync(conexion, """
            INSERT INTO comparendos.comparendo (id, tenant_id, numero, numero_normalizado, tipo_ingreso, en_cobro_coactivo, activo, estado_gestion,
                estado_notificacion_conductor, estado_cambio_contraventor, estado_consulta_contraventor, intentos_consulta_contraventor,
                notificado_fisicamente, pagado, tiene_dp, gestionado, ultimo_evento_en, creado_en, tipo_documento_infractor, numero_documento_infractor, nit_consultado)
            VALUES (@comparendo, @tenant, @sufijo, @sufijo, 0, false, true, 'DpEnviado', 'SinNotificar', 'SinSolicitar', 'NoAplica', 0,
                false, false, true, true, now(), now(), @tipo, @documento, @nit);
            INSERT INTO comparendos.comunicacion_saliente (id, tenant_id, tipo, canal, destinatarios, asunto, cuerpo_html_archivo_id, plantilla_clave, estado,
                cantidad_reintentos, desviado, aperturas, creado_en, enviado_en)
            VALUES (@m1, @tenant, 'DpOt', 'Email', '{}', '', gen_random_uuid(), 'comparendos.dp_ot', 'Enviado', 0, false, 0, now(), now()),
                (@m2, @tenant, 'DpOt', 'Email', '{}', '', gen_random_uuid(), 'comparendos.dp_ot', 'Fallido', 0, false, 0, now(), NULL);
            INSERT INTO comparendos.comunicacion_saliente (id, tenant_id, comparendo_id, tipo, canal, destinatarios, asunto, cuerpo_html_archivo_id, plantilla_clave, estado,
                cantidad_reintentos, desviado, aperturas, creado_en)
            VALUES (gen_random_uuid(), @tenant, @comparendo, 'DpOt', 'Email', '{}', '', gen_random_uuid(), 'comparendos.dp_ot', 'Fallido', 0, false, 0, now()),
                (gen_random_uuid(), @tenant, @comparendo, 'Aviso1', 'Email', '{}', '', gen_random_uuid(), 'comparendos.otra', 'Enviado', 0, false, 0, now());
            INSERT INTO comparendos.derecho_peticion (id, tenant_id, comparendo_id, tipologia_id, plantilla_version_id, radicado, organismo_transito_id, correos_destino,
                peticionario_snapshot, estado_legal_al_radicar, documento_archivo_id, firmado_digitalmente, comunicacion_ids, comunicacion_id, estado, enviado_por, creado_en, valor_al_radicar)
            VALUES (@dp, @tenant, @comparendo, @tipologia, gen_random_uuid(), 'DCI-261201080000-00' || @sufijo, @ot, '{ot@example.com}',
                '{}', 'Caducado', gen_random_uuid(), false, ARRAY[@m1, @m2], @m1, @estado, '00000000-0000-0000-0000-000000000000', now(), 150000);
            INSERT INTO comparendos.correo_entrante (id, message_id, remitente, asunto, recibido_en, clasificacion, datos_extraidos, intentos, creado_en, tenant_id, derecho_peticion_id)
            VALUES (gen_random_uuid(), '<' || @sufijo || '@example.com>', 'ot@example.com', '', now(), 'Otro', '{}', 0, now(), @tenant, @dp);
            """, ct, ("dp", dp), ("comparendo", comparendo), ("sufijo", sufijo), ("estado", estado), ("tipo", (object?)tipo ?? DBNull.Value),
            ("documento", (object?)documento ?? DBNull.Value), ("nit", (object?)nit ?? DBNull.Value), ("ot", organismo), ("m1", Guid.NewGuid()), ("m2", Guid.NewGuid()));
        return dp.ToString();
    }

    private static async Task EjecutarAsync(NpgsqlConnection conexion, string sql, CancellationToken ct, params (string Nombre, object Valor)[] parametros)
    {
        await using var cmd = new NpgsqlCommand(sql, conexion);
        foreach (var (nombre, valor) in parametros.Concat([("tenant", (object)Tenant), ("organismo", Organismo), ("tipologia", Tipologia)]).Where(p => sql.Contains($"@{p.Item1}", StringComparison.Ordinal)))
        {
            if (valor is DBNull)
                cmd.Parameters.Add(new NpgsqlParameter(nombre, NpgsqlTypes.NpgsqlDbType.Text) { Value = valor });
            else
                cmd.Parameters.AddWithValue(nombre, valor);
        }

        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<Dictionary<string, string[]>> LeerAsync(NpgsqlConnection conexion, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conexion);
        await using var lector = await cmd.ExecuteReaderAsync(ct);
        var filas = new Dictionary<string, string[]>(StringComparer.Ordinal);
        while (await lector.ReadAsync(ct))
            filas[lector.GetString(0)] = [.. Enumerable.Range(1, lector.FieldCount - 1).Select(i => Convert.ToString(lector.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)!)];
        return filas;
    }
}
