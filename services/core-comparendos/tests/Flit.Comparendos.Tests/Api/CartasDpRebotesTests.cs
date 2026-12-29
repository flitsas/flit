using System.Net.Http.Json;
using Flit.Comparendos.Api.Modulos.Buzon;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0: un rebote de punta a punta, desde el buzón hasta la carta o la insistencia.</summary>
public sealed class CartasDpRebotesTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    /// <summary>Lo que se envió: la carta o, con <see cref="Insistencia"/>, la insistencia.</summary>
    private sealed record Envio(Guid Empresa, HttpClient Cliente, Guid Carta, Guid? Insistencia, string Radicado, Guid[] Comparendos, DateTimeOffset Salio);

    // ── Cuándo cuenta ──

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SiUnaCopiaSaleDespuesDelRebote_FallaIgual(bool insistencia)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadoAsync($"COPIA{insistencia}", insistencia, "Otro");
        await SalioAsync(e, Buzon, 0);
        await SalioAsync(e, Copia, 600);

        await ReboteAsync(e, Buzon, 5);

        (await EstadoAsync(e)).Should().Be(EstadoCartaDp.EnvioFallido, "que salga una copia no quiere decir que el organismo la tenga");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConDosBuzones_ElQueSalioTardeNoTapaElReboteDelOtro(bool insistencia)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadoAsync($"TARDE{insistencia}", insistencia, "Peticiones");
        await SalioAsync(e, Buzon, 0);
        await SalioAsync(e, Copia, 600);

        // El buzón se lee en cualquier orden: primero el rebote del que salió de último.
        await ReboteAsync(e, Copia, 605);
        (await EstadoAsync(e)).Should().Be(EstadoCartaDp.Enviada, "al otro le llegó");
        await ReboteAsync(e, Buzon, 5);

        (await EstadoAsync(e)).Should().Be(EstadoCartaDp.EnvioFallido, "ya no le llegó a ninguno");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConDosBuzones_ElQueFalloAlSalirTardeNoTapaElReboteDelOtro(bool insistencia)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadoAsync($"FALLOTARDE{insistencia}", insistencia, "Peticiones");
        await SalioAsync(e, Buzon, 0);
        await SalioAsync(e, Copia, 600, EstadoComunicacion.Fallido);

        await ReboteAsync(e, Buzon, 5);

        (await EstadoAsync(e)).Should().Be(EstadoCartaDp.EnvioFallido);
    }

    [Theory]
    [InlineData(false, -1, EstadoCartaDp.EnvioFallido)] // lo rechazó enseguida: el buzón fecha sin fracciones de segundo
    [InlineData(true, -1, EstadoCartaDp.EnvioFallido)]
    [InlineData(false, -600, EstadoCartaDp.Enviada)] // es de un envío anterior
    [InlineData(true, -600, EstadoCartaDp.Enviada)]
    public async Task UnReboteFechadoUnPocoAntesDelEnvio_EsSuyo(bool insistencia, int segundos, EstadoCartaDp queda)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadoAsync($"MARGEN{insistencia}{segundos}", insistencia, "Otro");

        (await ConRespuestasAsync(r => r.MarcarReboteAsync(e.Empresa, e.Carta, e.Insistencia, Buzon, "el buzón no existe", e.Salio.AddSeconds(segundos), Ct))).Should().Be(queda == EstadoCartaDp.EnvioFallido);

        (await EstadoAsync(e)).Should().Be(queda);
    }

    // ── El rebote no era suyo ──

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SiElReboteNoEraSuyo_VuelveAEstarEnviada_ConLasFechasQueTenia(bool insistencia)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadoAsync($"NOERA{insistencia}", insistencia, "Peticiones");
        var (carta, dps, comparendos) = await LeerAsync(e.Carta);
        var antes = await InsistenciaAsync(e);
        await ReboteAsync(e, Copia, 5);
        await ReboteAsync(e, Buzon, 6);
        (await EstadoAsync(e)).Should().Be(EstadoCartaDp.EnvioFallido);
        Api.Reloj.Ahora = e.Salio.AddDays(3);

        // Con un buzón basta: el otro sí rebotó.
        (await NoEraSuyoAsync(e, Buzon)).Should().BeTrue();

        var despues = await LeerAsync(e.Carta);
        despues.Carta.Should().BeEquivalentTo(carta, o => o.Excluding(c => c.ActualizadoEn));
        despues.Dps.Should().BeEquivalentTo(dps);
        despues.Comparendos.Select(c => (c.Id, c.EstadoGestion, c.TieneDp)).Should().BeEquivalentTo(comparendos.Select(c => (c.Id, c.EstadoGestion, c.TieneDp)));
        (await InsistenciaAsync(e)).Should().BeEquivalentTo(antes, o => o.Excluding(i => i!.ActualizadoEn));
        (await EventosAsync(e.Comparendos, insistencia ? TipoEventoTimeline.DpInsistenciaEnviada : TipoEventoTimeline.DpEnviado))
            .Where(d => d.StartsWith("El rebote no era", StringComparison.Ordinal)).Should().HaveCount(2).And.OnlyContain(d => d.Contains(e.Radicado) && d.Contains(insistencia ? "2026-11-04" : "2026-10-09"));
        (await NoEraSuyoAsync(e, Buzon)).Should().BeFalse("ya está enviada");
    }

    [Fact]
    public async Task SiElReboteNoEraSuyo_LosQueYaNoAparecenQuedanPorConfirmar()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadoAsync("YANO", false, "Otro", 3);
        await ReboteAsync(e, Buzon, 5);
        await Api.EnDbAsync(async db =>
        {
            await db.ComparendoFuentes.Where(f => f.ComparendoId == e.Comparendos[0]).ExecuteUpdateAsync(u => u.SetProperty(f => f.Presente, false), Ct);
            // El segundo lo inactivó una persona, pero sigue en la fuente.
            return await db.Comparendos.Where(c => c.Id == e.Comparendos[0] || c.Id == e.Comparendos[1])
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.Activo, false).SetProperty(c => c.InactivadoEn, Api.Reloj.Ahora)
                    .SetProperty(c => c.MotivoInactivacion, c => c.Id == e.Comparendos[0] ? MotivoInactivacion.DesaparecidoFuente : MotivoInactivacion.InactivadoOperador), Ct);
        });

        (await NoEraSuyoAsync(e, Buzon)).Should().BeTrue();

        var dps = (await LeerAsync(e.Carta)).Dps;
        e.Comparendos.Select(c => dps.Single(d => d.ComparendoId == c)).Select(d => (d.Estado, d.RespuestaSentido)).Should().Equal(
            (EstadoDp.Respondido, SentidoRespuestaOt.FavorablePorConfirmar), (EstadoDp.Enviado, null), (EstadoDp.Enviado, null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SiNuncaAlcanzoAEstarEnviada_QuedaDesdeElDiaEnQueSalioEseCorreo(bool insistencia)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadoAsync($"NUNCA{insistencia}", insistencia, "Peticiones", falla: true);
        await SalioAsync(e, Buzon, 0, EstadoComunicacion.Rebotado);
        Api.Reloj.Ahora = e.Salio.AddDays(3);

        (await NoEraSuyoAsync(e, Buzon)).Should().BeTrue();

        var (carta, dps, _) = await LeerAsync(e.Carta);
        var (enviada, desde, limite) = await InsistenciaAsync(e) is { } i ? (i.EnviadaEn, i.FechaRadicacion, i.FechaLimiteRespuestaOt) : (carta.EnviadaEn, carta.FechaRadicacion, carta.FechaLimiteRespuestaOt);
        (enviada, desde, limite).Should().Be((e.Salio, insistencia ? new DateOnly(2026, 11, 4) : Hoy, insistencia ? new DateOnly(2026, 11, 26) : new DateOnly(2026, 11, 3)));
        dps.Should().OnlyContain(d => d.Estado == EstadoDp.Enviado && d.FechaRadicacion == desde && d.FechaLimiteRespuestaOt == limite);
    }

    [Theory]
    [InlineData(false, "reintentada")]
    [InlineData(true, "reintentada")]
    [InlineData(false, "su reintento falló al armarse")]
    [InlineData(true, "su reintento falló al armarse")]
    [InlineData(false, "descartada")]
    [InlineData(true, "descartada")]
    [InlineData(false, "solo vuelve la copia")]
    [InlineData(true, "solo vuelve la copia")]
    [InlineData(false, "sigue rebotado")]
    [InlineData(true, "sigue rebotado")]
    [InlineData(false, "de otra empresa")]
    [InlineData(true, "de otra empresa")]
    public async Task SiElReboteNoEraSuyo_NoSeTocaSi(bool insistencia, string caso)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadoAsync($"NOTOCA{insistencia}{caso.Length}", insistencia, "Otro");
        var ruta = insistencia ? $"{Raiz}/cartas-dp/{e.Carta}/insistencias/{e.Insistencia}" : $"{Raiz}/cartas-dp/{e.Carta}";
        await ReboteAsync(e, Buzon, 5);
        if (caso.Contains("reint", StringComparison.Ordinal))
        {
            if (caso != "reintentada")
            {
                // Con otro buzón, el PDF se vuelve a armar.
                await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (Copia, "Peticiones"));
                Api.AlArmar[e.Radicado] = () => throw new InvalidOperationException("x");
            }

            (await e.Cliente.PostAsync($"{ruta}/reintentar", null, Ct)).EnsureSuccessStatusCode();
            await ProcesarAsync();
            Api.AlArmar.Clear();
            (await EstadoAsync(e)).Should().Be(caso == "reintentada" ? EstadoCartaDp.Enviada : EstadoCartaDp.EnvioFallido);
        }

        if (caso == "descartada")
            (await e.Cliente.PostAsJsonAsync($"{ruta}/descartar", new { motivo = "Ya no va" }, Ct)).EnsureSuccessStatusCode();
        var antes = (await LeerAsync(e.Carta), await InsistenciaAsync(e));

        (await NoEraSuyoAsync(caso == "de otra empresa" ? e with { Empresa = Guid.NewGuid() } : e, caso == "solo vuelve la copia" ? Copia : Buzon, devolver: caso != "sigue rebotado")).Should().BeFalse();

        (await LeerAsync(e.Carta), await InsistenciaAsync(e)).Should().BeEquivalentTo(antes);
    }

    // ── Ayudas ──

    private async Task<Envio> EnviadoAsync(string prefijo, bool insistencia, string usoDelSegundo, int cuantos = 2, bool falla = false)
    {
        var (empresa, cliente, ids) = await ListaAsync(prefijo, cuantos);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (Copia, usoDelSegundo));
        Fallan(falla && !insistencia);
        var (carta, radicado) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        Guid? cual = null;
        if (insistencia)
        {
            Api.Reloj.Hoy(new DateOnly(2026, 11, 4));
            Fallan(falla);
            (await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{carta}/insistencias", new { claveSolicitud = Guid.NewGuid() }, Ct)).EnsureSuccessStatusCode();
            await ProcesarAsync();
            (cual, radicado) = await Api.EnDbAsync(async db => await db.CartaDpInsistencias.Where(i => i.CartaId == carta).Select(i => new ValueTuple<Guid?, string>(i.Id, i.Radicado)).SingleAsync(Ct));
        }

        var e = new Envio(empresa, cliente, carta, cual, radicado, ids, Api.Reloj.Ahora);
        Api.Fallan.Clear();
        (await EstadoAsync(e)).Should().Be(falla ? EstadoCartaDp.EnvioFallido : EstadoCartaDp.Enviada);
        Api.Reloj.Ahora = e.Salio.AddHours(1);
        return e;
    }

    private void Fallan(bool los)
    {
        if (los)
            (Api.Fallan[Buzon], Api.Fallan[Copia]) = ("ERROR", "ERROR");
    }

    private async Task<CartaDpInsistencia?> InsistenciaAsync(Envio e) => await Api.EnDbAsync(db => db.CartaDpInsistencias.AsNoTracking().SingleOrDefaultAsync(i => i.Id == e.Insistencia, Ct));

    /// <summary>Lo que hace el buzón al desasociar el rebote: devuelve el correo de ese buzón a «Enviado» y avisa.</summary>
    private Task<bool> NoEraSuyoAsync(Envio e, string buzon, bool devolver = true) => ConRespuestasAsync(async r =>
    {
        // El del envío que rebotó, no el de un reintento.
        var correo = (await Api.EnDbAsync(db => db.Comunicaciones.AsNoTracking().Where(m => m.CartaId == e.Carta && m.CartaInsistenciaId == e.Insistencia).OrderBy(m => m.CreadoEn).ToListAsync(Ct)))
            .First(m => ServicioCorreo.Para(m.Destinatarios).Contains(buzon)).Id;
        if (devolver)
            await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.Id == correo).ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, EstadoComunicacion.Enviado), Ct));
        return await r.QuitarReboteAsync(e.Empresa, e.Carta, e.Insistencia, [correo], Ct);
    });

    private async Task<bool> ConRespuestasAsync(Func<IRespuestasCarta, Task<bool>> algo)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            var r = await algo(scope.ServiceProvider.GetRequiredService<IRespuestasCarta>());
            await db.SaveChangesAsync(Ct);
            await tx.CommitAsync(Ct);
            return r;
        });
    }

    private Task<EstadoCartaDp> EstadoAsync(Envio e) => Api.EnDbAsync(db => e.Insistencia is { } i
        ? db.CartaDpInsistencias.Where(x => x.Id == i).Select(x => x.Estado).SingleAsync(Ct) : db.CartasDp.Where(x => x.Id == e.Carta).Select(x => x.Estado).SingleAsync(Ct));

    /// <summary>El último correo de ese envío a ese buzón.</summary>
    private async Task<ComunicacionSaliente> CorreoAsync(Envio e, string buzon) =>
        (await Api.EnDbAsync(db => db.Comunicaciones.AsNoTracking().Where(m => m.CartaId == e.Carta && m.CartaInsistenciaId == e.Insistencia).OrderByDescending(m => m.CreadoEn).ToListAsync(Ct)))
        .First(m => ServicioCorreo.Para(m.Destinatarios).Contains(buzon));

    private async Task SalioAsync(Envio e, string buzon, int segundos, EstadoComunicacion estado = EstadoComunicacion.Enviado)
    {
        var (id, cuando) = ((await CorreoAsync(e, buzon)).Id, e.Salio.AddSeconds(segundos));
        (await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.Id == id).ExecuteUpdateAsync(u => u.SetProperty(m => m.EnviadoEn, cuando).SetProperty(m => m.Estado, estado), Ct))).Should().Be(1);
    }

    /// <summary>Llega el rebote de ese buzón, tantos segundos después de haber salido, y el buzón lo asocia.</summary>
    private async Task<Guid> ReboteAsync(Envio e, string buzon, int segundos)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        var correo = new CorreoEntrante
        {
            Id = Guid.CreateVersion7(), MessageId = $"<{Guid.NewGuid():N}@rebote.prueba>", Remitente = "MAILER-DAEMON@mx.flitsas.com", Asunto = "Undelivered Mail Returned to Sender", Clasificacion = ClasificacionCorreo.AcuseEntrega,
            Cuerpo = $"This is the mail system.\n\n<{buzon}>: host mx.organismo said: 550 5.1.1 <{buzon}>: Recipient address rejected: User unknown\n\nSubject: Derecho de petición {e.Radicado}\n",
            RecibidoEn = e.Salio.AddSeconds(segundos), CreadoEn = e.Salio.AddSeconds(segundos),
        };
        db.CorreosEntrantes.Add(correo);
        await db.SaveChangesAsync(Ct);
        (await scope.ServiceProvider.GetRequiredService<IAsociadorRespuesta>().AsociarAsync(correo.Id, Ct)).Estado.Should().Be(EstadoCorreoEntrante.Asociado);
        return correo.Id;
    }
}
