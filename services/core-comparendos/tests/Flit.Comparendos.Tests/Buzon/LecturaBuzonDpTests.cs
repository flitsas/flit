using Flit.Comparendos.Api.Modulos.Buzon;
using Flit.Comparendos.Api.Modulos.Buzon.Asociacion;
using Flit.Comparendos.Api.Modulos.Buzon.Lectura;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using static Flit.Comparendos.Tests.Buzon.BuzonLecturaUnitTests;

namespace Flit.Comparendos.Tests.Buzon;

/// <summary>Buzón controlado por la prueba: mensajes, bytes de adjuntos, cursores recibidos y una falla opcional.</summary>
public sealed class BuzonDePrueba : IBuzonCorreo
{
    public bool Conectado { get; set; } = true;
    public List<MensajeBuzon> Mensajes { get; } = [];
    public Dictionary<string, byte[]> Bytes { get; } = [];
    public List<string?> Cursores { get; } = [];
    public string SiguienteCursor { get; set; } = "c1";
    public Exception? Falla { get; set; }

    /// <summary>Ronda 5: carpetas que el lector informa como incompletas.</summary>
    public List<string> Fallas { get; } = [];

    /// <summary>Quedaron más correos de los que caben en una lectura.</summary>
    public bool QuedanMas { get; set; }

    public void Limpiar()
    {
        Fallas.Clear();
        QuedanMas = false;
        Conectado = true;
        Mensajes.Clear();
        Bytes.Clear();
        Cursores.Clear();
        SiguienteCursor = "c1";
        Falla = null;
        Transitoria = null;
    }

    public Task<LecturaBuzon> LeerNuevosAsync(string? cursor, CancellationToken ct)
    {
        Cursores.Add(cursor);
        return Falla is not null ? Task.FromException<LecturaBuzon>(Falla) : Task.FromResult(new LecturaBuzon(Mensajes.ToList(), SiguienteCursor) { Fallas = Fallas.ToList(), Pendiente = QuedanMas });
    }

    public Task<byte[]> DescargarAdjuntoAsync(string messageId, string idAdjunto, CancellationToken ct) =>
        Bytes.TryGetValue(idAdjunto, out var b) ? Task.FromResult(b) : Task.FromException<byte[]>(Transitoria ?? new HttpRequestException("ya no existe", null, System.Net.HttpStatusCode.NotFound));

    /// <summary>Si se fija, la descarga de un adjunto inexistente falla con esto (p. ej. 429) en vez de 404.</summary>
    public Exception? Transitoria { get; set; }
}

/// <summary>Asociador de prueba: anota a quién le piden asociar y deja el correo SinAsociar (como haría s5 sin pistas).</summary>
public sealed class AsociacionesDePrueba
{
    public List<Guid> Pedidas { get; } = [];
    public bool Fallar { get; set; }

    /// <summary>Devuelve sin tocar el correo (como el marcador de F0): el trabajo debe contar el intento para no reintentar sin fin.</summary>
    public bool SinEfecto { get; set; }
}

public sealed class AsociadorDePrueba(ComparendosDb db, AsociacionesDePrueba registro) : IAsociadorRespuesta
{
    public async Task<ResultadoAsociacion> AsociarAsync(Guid correoId, CancellationToken ct)
    {
        registro.Pedidas.Add(correoId);
        if (registro.Fallar)
            throw new InvalidOperationException("falla de prueba");
        if (registro.SinEfecto)
            return new ResultadoAsociacion(EstadoCorreoEntrante.SinAsociar, null, null, null, null, "sin efecto");
        await db.CorreosEntrantes.Where(c => c.Id == correoId)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, EstadoCorreoEntrante.SinAsociar), ct);
        return new ResultadoAsociacion(EstadoCorreoEntrante.SinAsociar, null, null, null, null, "sin pistas");
    }
}

public sealed class ApiConBuzon : ApiDePrueba
{
    public BuzonDePrueba Buzon { get; } = new();
    public AsociacionesDePrueba Asociaciones { get; } = new();

    protected override void Reemplazar(IServiceCollection services)
    {
        services.AddSingleton<IBuzonCorreo>(Buzon);
        services.AddSingleton(Asociaciones);
        services.AddScoped<IAsociadorRespuesta, AsociadorDePrueba>();
    }
}

/// <summary>
/// Épica #14915 (HUs #15038 y #15042): el trabajo LecturaBuzonDp sobre Postgres real: dedupe por Message-ID, cursor, ruido,
/// adjuntos sin empresa, candado ante réplicas, fallas sin avanzar, purga a 90 días y la hora de la última lectura.
/// </summary>
public sealed class LecturaBuzonDpTests(ApiConBuzon api) : IClassFixture<ApiConBuzon>, IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        if (api.Omitir is not null)
            return;
        api.Buzon.Limpiar();
        api.Asociaciones.Pedidas.Clear();
        api.Asociaciones.Fallar = false;
        api.Asociaciones.SinEfecto = false;
        await api.EnDbAsync(async db =>
        {
            var archivos = await db.CorreoEntranteAdjuntos.Select(a => a.ArchivoId).ToListAsync(Ct);
            await db.CorreosEntrantes.ExecuteDeleteAsync(Ct);
            await db.Archivos.Where(a => archivos.Contains(a.Id)).ExecuteDeleteAsync(Ct);
            await db.BuzonEstado.ExecuteDeleteAsync(Ct);
        });
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private void Saltar() => Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);

    private async Task CorrerAsync()
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var ejecutor = scope.ServiceProvider.GetServices<IEjecutorTrabajo>().Single(e => e.Atiende(TipoTrabajo.LecturaBuzonDp));
        await ejecutor.EjecutarAsync(new SolicitudTrabajo(TipoTrabajo.LecturaBuzonDp, Disparo.Manual), Ct);
    }

    private static MensajeBuzon Organismo(string id, string asunto = "Radicación exitosa - 2025-1", string? cuerpo = "Su petición fue radicada", params AdjuntoBuzon[] adjuntos) =>
        new(id, "pqr@transito.gov.co", asunto, new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.Zero), cuerpo, adjuntos);

    [Fact]
    public async Task Correo_con_hora_de_Colombia_se_guarda_en_utc_y_la_lectura_no_falla()
    {
        Saltar();
        var bogota = new DateTimeOffset(2026, 12, 10, 10, 15, 0, TimeSpan.FromHours(-5));
        api.Buzon.Mensajes.Add(new MensajeBuzon("<co@org>", "pqr@transito.gov.co", "Radicación exitosa - 2025-1", bogota, "Su petición fue radicada", []));

        await CorrerAsync();

        var correo = await api.EnDbAsync(db => db.CorreosEntrantes.AsNoTracking().SingleAsync(Ct));
        correo.RecibidoEn.Should().Be(bogota, "es el mismo instante");
        correo.RecibidoEn.Offset.Should().Be(TimeSpan.Zero);
        (await api.EnDbAsync(db => db.BuzonEstado.Select(e => e.UltimoError).SingleAsync(Ct))).Should().BeNull("las fechas de los correos reales traen la zona del remitente");
    }

    [Fact]
    public async Task Guarda_cada_correo_una_sola_vez_y_pide_asociarlo_una_vez()
    {
        Saltar();
        api.Buzon.Mensajes.Add(Organismo("<a@org>"));
        api.Buzon.Mensajes.Add(Organismo("<a@org>"));

        await CorrerAsync();
        await CorrerAsync();

        var correos = await api.EnDbAsync(db => db.CorreosEntrantes.AsNoTracking().ToListAsync(Ct));
        var correo = correos.Should().ContainSingle().Subject;
        correo.MessageId.Should().Be("<a@org>");
        correo.TenantId.Should().BeNull("la empresa la fija la asociación con el DP encontrado");
        correo.Clasificacion.Should().Be(ClasificacionCorreo.AcuseRadicacion);
        correo.AutenticacionRemitente.Should().BeNull("el buzón no la dio: queda vacía y no rompe nada");
        correo.Estado.Should().Be(EstadoCorreoEntrante.SinAsociar);
        correo.Intentos.Should().Be(0, "la asociación terminó y fijó el estado: el trabajo no suma intentos");
        api.Asociaciones.Pedidas.Should().Equal(correo.Id);
        (await api.EnDbAsync(db => db.BuzonEstado.Select(e => e.UltimoError).SingleAsync(Ct))).Should().BeNull("la segunda lectura descarta el repetido sin chocar con el índice único");
    }

    [Fact]
    public async Task Lee_desde_el_cursor_guardado_y_deja_la_hora_de_la_ultima_lectura()
    {
        Saltar();
        api.Reloj.En(new DateTimeOffset(2026, 12, 13, 15, 0, 0, TimeSpan.Zero));
        await CorrerAsync();
        api.Buzon.SiguienteCursor = "c2";
        await CorrerAsync();

        api.Buzon.Cursores.Should().Equal(null, "c1");
        var estado = await api.EnDbAsync(db => db.BuzonEstado.AsNoTracking().SingleAsync(Ct));
        estado.Cursor.Should().Be("c2");
        estado.UltimaLecturaEn.Should().Be(api.Reloj.Ahora);
        estado.UltimoError.Should().BeNull();
        await using var scope = api.App.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<IEstadoBuzon>().UltimaLecturaAsync(Ct)).Should().Be(api.Reloj.Ahora);
    }

    [Fact]
    public async Task El_ruido_no_se_guarda_ni_se_descargan_sus_adjuntos()
    {
        Saltar();
        api.Buzon.Mensajes.Add(new MensajeBuzon("<v1@flit>", "asesor@flitsas.com", "Trámite FT1-0000927", DateTimeOffset.UnixEpoch, "x",
            [new AdjuntoBuzon("v1|1", "soporte.pdf", "application/pdf", 10)]));

        await CorrerAsync();

        (await api.EnDbAsync(db => db.CorreosEntrantes.CountAsync(Ct))).Should().Be(0);
        api.Asociaciones.Pedidas.Should().BeEmpty();
    }

    [Fact]
    public async Task Guarda_solo_pdf_verificados_sin_empresa_y_sin_repetir_contenido()
    {
        Saltar();
        api.Buzon.Bytes["1"] = Pdf("respuesta");
        api.Buzon.Bytes["2"] = Pdf("respuesta");
        api.Buzon.Bytes["3"] = "PK\u0003\u0004"u8.ToArray();
        api.Buzon.Bytes["4"] = System.Text.Encoding.ASCII.GetBytes("%PDF-1.7 /Encrypt");
        api.Buzon.Mensajes.Add(Organismo("<b@org>", "Respuesta radicado", "Damos respuesta a su petición", [
            new AdjuntoBuzon("1", "respuesta.pdf", "application/pdf", 100),
            new AdjuntoBuzon("2", "copia.pdf", "application/pdf", 100),
            new AdjuntoBuzon("3", "disfrazado.pdf", "application/pdf", 100),
            new AdjuntoBuzon("4", "cifrado.pdf", "application/pdf", 100),
            new AdjuntoBuzon("5", "anexos.zip", "application/zip", 100),
            new AdjuntoBuzon("6", "reenviado.eml", "message/rfc822", 100),
        ]));

        await CorrerAsync();

        var (correo, adjuntos, archivos) = await api.EnDbAsync(async db =>
        {
            var c = await db.CorreosEntrantes.AsNoTracking().SingleAsync(Ct);
            var a = await db.CorreoEntranteAdjuntos.AsNoTracking().Where(x => x.CorreoId == c.Id).ToListAsync(Ct);
            var ids = a.Select(x => x.ArchivoId).ToList();
            return (c, a, await db.Archivos.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(Ct));
        });
        correo.Clasificacion.Should().Be(ClasificacionCorreo.RespuestaFondo);
        var adjunto = adjuntos.Should().ContainSingle().Subject;
        adjunto.Nombre.Should().Be("respuesta.pdf");
        adjunto.Sha256.Should().Be(FiltroAdjuntos.Sha256(Pdf("respuesta")));
        adjunto.TamanoBytes.Should().Be(Pdf("respuesta").Length);
        var archivo = archivos.Should().ContainSingle().Subject;
        archivo.TenantId.Should().BeNull();
        archivo.Dominio.Should().Be(LecturaBuzonDp.Dominio);
        archivo.ContentType.Should().Be("application/pdf");
    }

    [Fact]
    public async Task Un_adjunto_que_no_se_puede_descargar_se_descarta_sin_frenar_la_lectura()
    {
        Saltar();
        api.Buzon.Bytes["ok"] = Pdf("bien");
        api.Buzon.Mensajes.Add(Organismo("<g@org>", "Respuesta", "Damos respuesta a su petición", [
            new AdjuntoBuzon("roto", "roto.pdf", "application/pdf", 100),
            new AdjuntoBuzon("ok", "bien.pdf", "application/pdf", 100),
        ]));

        await CorrerAsync();

        var (adjuntos, estado) = await api.EnDbAsync(async db => (
            await db.CorreoEntranteAdjuntos.Select(a => a.Nombre).ToListAsync(Ct),
            await db.BuzonEstado.AsNoTracking().SingleAsync(Ct)));
        adjuntos.Should().Equal("bien.pdf");
        estado.Cursor.Should().Be("c1");
        estado.UltimoError.Should().BeNull();
    }

    [Fact]
    public async Task Si_un_adjunto_falla_por_saturacion_no_se_guarda_nada_ni_avanza_el_cursor()
    {
        Saltar();
        api.Buzon.Transitoria = new HttpRequestException("saturado", null, System.Net.HttpStatusCode.TooManyRequests);
        api.Buzon.Mensajes.Add(Organismo("<h@org>", "Respuesta", "Damos respuesta a su petición", [new AdjuntoBuzon("lento", "respuesta.pdf", "application/pdf", 100)]));

        await CorrerAsync();

        (await api.EnDbAsync(db => db.CorreosEntrantes.CountAsync(Ct))).Should().Be(0, "se repite entera en la próxima corrida para no perder el PDF");
        var estado = await api.EnDbAsync(db => db.BuzonEstado.AsNoTracking().SingleAsync(Ct));
        estado.Cursor.Should().BeNull();
        estado.UltimoError.Should().Be("No hubo conexión con el buzón; se reintentará desde el mismo punto.");
    }

    [Fact]
    public async Task Guarda_la_autenticacion_del_remitente_recortada()
    {
        Saltar();
        api.Buzon.Mensajes.Add(Organismo("<auth@org>") with { AutenticacionRemitente = "dmarc=pass header.from=transito.gov.co;" + new string('x', 1500) });

        await CorrerAsync();

        var guardada = await api.EnDbAsync(db => db.CorreosEntrantes.Select(c => c.AutenticacionRemitente).SingleAsync(Ct));
        guardada.Should().HaveLength(1000).And.StartWith("dmarc=pass header.from=transito.gov.co;");
    }

    [Fact]
    public async Task El_cuerpo_se_guarda_recortado()
    {
        Saltar();
        api.Buzon.Mensajes.Add(Organismo("<largo@org>", cuerpo: "petición " + new string('x', 50_000)));

        await CorrerAsync();

        var cuerpo = await api.EnDbAsync(db => db.CorreosEntrantes.Select(c => c.Cuerpo).SingleAsync(Ct));
        cuerpo.Should().HaveLength(LecturaBuzonDp.MaximoCuerpo);
    }

    [Fact]
    public async Task Sin_conexion_no_lee_nada_ni_falla()
    {
        Saltar();
        api.Buzon.Conectado = false;
        api.Buzon.Mensajes.Add(Organismo("<c@org>"));

        await CorrerAsync();

        api.Buzon.Cursores.Should().BeEmpty();
        (await api.EnDbAsync(db => db.CorreosEntrantes.CountAsync(Ct))).Should().Be(0);
    }

    [Fact]
    public async Task Si_otra_replica_tiene_el_candado_no_lee()
    {
        Saltar();
        api.Buzon.Mensajes.Add(Organismo("<d@org>"));
        var conexion = await api.EnDbAsync(db => Task.FromResult(db.Database.GetConnectionString()!));
        await using var otra = new NpgsqlConnection(conexion);
        await otra.OpenAsync(Ct);
        await using (var crear = new NpgsqlCommand("INSERT INTO comparendos.buzon_estado (id) VALUES (1) ON CONFLICT DO NOTHING", otra))
            await crear.ExecuteNonQueryAsync(Ct);
        await using var tx = await otra.BeginTransactionAsync(Ct);
        await using (var tomar = new NpgsqlCommand("SELECT id FROM comparendos.buzon_estado WHERE id = 1 FOR UPDATE", otra, tx))
            await tomar.ExecuteScalarAsync(Ct);

        await CorrerAsync();

        api.Buzon.Cursores.Should().BeEmpty();
        (await api.EnDbAsync(db => db.CorreosEntrantes.CountAsync(Ct))).Should().Be(0);
        await tx.RollbackAsync(Ct);
    }

    [Fact]
    public async Task Si_una_carpeta_falla_a_mitad_se_guarda_lo_leido_y_queda_el_aviso()
    {
        Saltar();
        api.Buzon.Fallas.Add("El buzón respondió 503 en users/{buzón}/mailFolders/{id}/messages (página siguiente).");
        api.Buzon.SiguienteCursor = "c-parcial";

        await CorrerAsync();

        var estado = await api.EnDbAsync(db => db.BuzonEstado.AsNoTracking().SingleAsync(Ct));
        estado.Cursor.Should().Be("c-parcial", "el lector ya dejó la marca donde todas las carpetas estaban al día");
        estado.UltimoError.Should().Be("Algunas carpetas del buzón no se pudieron leer completas; se reintentará.");
    }

    [Fact]
    public async Task Si_la_lectura_falla_no_avanza_el_cursor_y_deja_el_error_sin_datos_del_correo()
    {
        Saltar();
        await CorrerAsync();
        api.Buzon.Falla = new HttpRequestException("respuesta con datos del correo: CC 1000000001");
        api.Buzon.SiguienteCursor = "no-debe-guardarse";

        await CorrerAsync();

        var estado = await api.EnDbAsync(db => db.BuzonEstado.AsNoTracking().SingleAsync(Ct));
        estado.Cursor.Should().Be("c1");
        estado.UltimoError.Should().Be("No hubo conexión con el buzón; se reintentará desde el mismo punto.");
        estado.UltimoError.Should().NotContainAny("Http", "Exception", "1000000001");
    }

    [Fact]
    public async Task Si_quedan_correos_por_leer_se_sabe_hasta_que_se_ponga_al_dia()
    {
        Saltar();
        api.Buzon.QuedanMas = true;
        await CorrerAsync();
        (await api.EnDbAsync(db => db.BuzonEstado.Select(e => e.UltimoError).SingleAsync(Ct))).Should().Contain("se sigue en la próxima");

        api.Buzon.QuedanMas = false;
        await CorrerAsync();
        (await api.EnDbAsync(db => db.BuzonEstado.Select(e => e.UltimoError).SingleAsync(Ct))).Should().BeNull();
    }

    [Fact]
    public async Task Una_asociacion_que_falla_se_reintenta_hasta_tres_veces_y_queda_en_la_bandeja()
    {
        Saltar();
        api.Asociaciones.Fallar = true;
        api.Buzon.Mensajes.Add(Organismo("<e@org>"));

        for (var i = 0; i < 5; i++)
            await CorrerAsync();

        api.Asociaciones.Pedidas.Should().HaveCount(LecturaBuzonDp.MaximoIntentos);
        var correo = await api.EnDbAsync(db => db.CorreosEntrantes.AsNoTracking().SingleAsync(Ct));
        correo.Estado.Should().Be(EstadoCorreoEntrante.SinAsociar, "si se queda pendiente no lo ve nadie");
        AsociadorRespuesta.MotivoGuardado(correo.DatosExtraidos).Should().Be("No se pudo revisar tras 3 intentos.");
        correo.Intentos.Should().Be(LecturaBuzonDp.MaximoIntentos);
        correo.UltimoError.Should().Be("La asociación automática falló; se reintentará.");
    }

    [Fact]
    public async Task El_que_ya_estaba_agotado_tambien_pasa_a_la_bandeja()
    {
        Saltar();
        api.Asociaciones.SinEfecto = true;
        api.Buzon.Mensajes.Add(Organismo("<g@org>"));
        await CorrerAsync();
        await api.EnDbAsync(db => db.CorreosEntrantes.ExecuteUpdateAsync(u => u.SetProperty(c => c.Intentos, LecturaBuzonDp.MaximoIntentos), Ct));

        await CorrerAsync();

        (await api.EnDbAsync(db => db.CorreosEntrantes.Select(c => c.Estado).SingleAsync(Ct))).Should().Be(EstadoCorreoEntrante.SinAsociar);
    }

    [Fact]
    public async Task Una_asociacion_que_no_cambia_el_correo_tambien_se_corta_a_los_tres_intentos()
    {
        Saltar();
        api.Asociaciones.SinEfecto = true;
        api.Buzon.Mensajes.Add(Organismo("<f@org>"));

        for (var i = 0; i < 5; i++)
            await CorrerAsync();

        api.Asociaciones.Pedidas.Should().HaveCount(LecturaBuzonDp.MaximoIntentos);
        (await api.EnDbAsync(db => db.CorreosEntrantes.Select(c => c.Intentos).SingleAsync(Ct))).Should().Be(LecturaBuzonDp.MaximoIntentos);
    }

    [Fact]
    public async Task Purga_lo_no_asociado_de_mas_de_90_dias_con_sus_archivos_y_conserva_lo_reciente_y_lo_asociado()
    {
        Saltar();
        api.Buzon.Conectado = false;
        api.Reloj.En(new DateTimeOffset(2026, 12, 13, 15, 0, 0, TimeSpan.Zero));
        var viejo = Guid.CreateVersion7();
        var reciente = Guid.CreateVersion7();
        var asociadoViejo = Guid.CreateVersion7();
        var descartadoConEmpresa = Guid.CreateVersion7();
        var archivoViejo = Guid.CreateVersion7();
        await api.EnDbAsync(async db =>
        {
            db.Archivos.Add(new Archivo { Id = archivoViejo, Referencia = "r", Dominio = "buzon", NombreOriginal = "a.pdf", ContentType = "application/pdf", Sha256 = "x", CreadoEn = api.Reloj.Ahora.AddDays(-91) });
            db.CorreosEntrantes.Add(new CorreoEntrante { Id = viejo, MessageId = "<viejo>", Estado = EstadoCorreoEntrante.SinAsociar, CreadoEn = api.Reloj.Ahora.AddDays(-91) });
            db.CorreosEntrantes.Add(new CorreoEntrante { Id = reciente, MessageId = "<reciente>", Estado = EstadoCorreoEntrante.SinAsociar, CreadoEn = api.Reloj.Ahora.AddDays(-89) });
            db.CorreosEntrantes.Add(new CorreoEntrante { Id = asociadoViejo, MessageId = "<asociado>", Estado = EstadoCorreoEntrante.Asociado, TenantId = Guid.NewGuid(), CreadoEn = api.Reloj.Ahora.AddDays(-200) });
            db.CorreosEntrantes.Add(new CorreoEntrante { Id = descartadoConEmpresa, MessageId = "<descartado>", Estado = EstadoCorreoEntrante.Descartado, TenantId = Guid.NewGuid(), CreadoEn = api.Reloj.Ahora.AddDays(-100) });
            db.CorreoEntranteAdjuntos.Add(new CorreoEntranteAdjunto { Id = Guid.CreateVersion7(), CorreoId = viejo, ArchivoId = archivoViejo, Nombre = "a.pdf", ContentType = "application/pdf", Sha256 = new string('a', 64) });
            await db.SaveChangesAsync(Ct);
        });

        await CorrerAsync();

        var (ids, hayArchivo, adjuntos) = await api.EnDbAsync(async db => (
            await db.CorreosEntrantes.Select(c => c.Id).ToListAsync(Ct),
            await db.Archivos.AnyAsync(a => a.Id == archivoViejo, Ct),
            await db.CorreoEntranteAdjuntos.CountAsync(Ct)));
        ids.Should().BeEquivalentTo([reciente, asociadoViejo], "lo asociado no se purga");
        hayArchivo.Should().BeFalse();
        adjuntos.Should().Be(0);
    }
}
