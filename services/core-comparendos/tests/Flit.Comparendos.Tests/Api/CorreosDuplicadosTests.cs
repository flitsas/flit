using System.Collections.Concurrent;
using System.Data.Common;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Flit.Comparendos.Api.Modulos.CambioContraventor;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>Transporte lento que cuenta los correos por destinatario; puede hacer que el primero al OT falle de forma transitoria.</summary>
public sealed class EnvioContado : IEnvioCorreo
{
    private int _caidasOt;

    public ConcurrentDictionary<string, int> Enviados { get; } = new(StringComparer.Ordinal);

    /// <summary>Lo que pasa justo cuando se entrega un correo, antes de que salga.</summary>
    public Func<Task>? AlEntregar { get; set; }

    public int DemoraMs { get; set; } = 150;

    /// <summary>Lo que pasa justo cuando un correo ya salió.</summary>
    public Action? AlSalir { get; set; }

    /// <summary>Cuántos correos a la radicación del OT fallan con «proveedor no disponible» antes de salir.</summary>
    public void CaerOt(int veces) => _caidasOt = veces;

    public async Task<ResultadoEnvioCorreo> EnviarAsync(Guid? tenantId, CorreoParaEnviar correo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(correo);
        if (AlEntregar is { } alEntregar)
            await alEntregar();
        await Task.Delay(DemoraMs, ct);
        if (correo.DestinatarioEmail.StartsWith("radicacion@", StringComparison.Ordinal) && Interlocked.Decrement(ref _caidasOt) >= 0)
            return new ResultadoEnvioCorreo("PROVEEDOR_NO_DISPONIBLE", "Sin conexión", false, null);
        Enviados.AddOrUpdate(correo.DestinatarioEmail, 1, (_, n) => n + 1);
        AlSalir?.Invoke();
        return new ResultadoEnvioCorreo(ResultadoEnvioCorreo.Enviado, null, false, Guid.NewGuid().ToString());
    }
}

/// <summary>Un corte de la base justo al confirmar, una sola vez: antes de confirmar, o después (sí confirmó, pero no alcanzó a responder).</summary>
public sealed class CorteAlConfirmar : DbTransactionInterceptor
{
    private int _antes, _despues;

    public void Preparar(bool siConfirmo) => (_antes, _despues) = siConfirmo ? (0, 1) : (1, 0);

    /// <summary>Que la prueba no pase sin que el corte haya ocurrido.</summary>
    public bool Paso => (_antes, _despues) == (0, 0);

    /// <summary>Un error que no se arregla repitiendo, mientras esté encendido.</summary>
    public bool Siempre { get; set; }

    /// <summary>Confirma y responde con un error que no se repite, una sola vez.</summary>
    public bool ConfirmaSinResponder { get; set; }

    public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (DeUnCorreo(eventData))
        {
            if (Siempre)
                throw new InvalidOperationException("Error de prueba");
            if (Interlocked.Exchange(ref _antes, 0) == 1)
                throw Corte();
        }

        return base.TransactionCommittingAsync(transaction, eventData, result, cancellationToken);
    }

    public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        if (DeUnCorreo(eventData))
        {
            if (ConfirmaSinResponder)
            {
                ConfirmaSinResponder = false;
                throw new InvalidOperationException("Error de prueba");
            }

            if (Interlocked.Exchange(ref _despues, 0) == 1)
                throw Corte();
        }

        return base.TransactionCommittedAsync(transaction, eventData, cancellationToken);
    }

    /// <summary>Los eventos de la plataforma confirman por su lado, en segundo plano: si cuentan, gastan el corte antes que el correo.</summary>
    private static bool DeUnCorreo(DbContextEventData e) => e.Context!.ChangeTracker.Entries<ComunicacionSaliente>().Any();

    private static NpgsqlException Corte() => new("Corte de prueba", new IOException());
}

public sealed class ApiConEnvioContado : ApiConFuente
{
    public EnvioContado Envio { get; } = new();

    public CorteAlConfirmar Corte { get; } = new();

    protected override void Reemplazar(IServiceCollection services)
    {
        base.Reemplazar(services);
        services.AddScoped<IEnvioCorreo>(_ => Envio);
        services.ConfigureDbContext<ComparendosDb>(o => o.AddInterceptors(Corte));
    }
}

/// <summary>Bug #14270 (CC-02): una solicitud de cambio de contraventor mandaba dos veces el correo al OT y dos avisos 4.</summary>
public sealed class CorreosDuplicadosTests(ApiConEnvioContado api) : IClassFixture<ApiConEnvioContado>
{
    [Fact]
    public async Task DespachosSimultaneos_DelMismoCorreo_EnvianUnaSolaVez()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (comparendo, ot) = await SolicitudConOtCaidoAsync("CCD-1", "doble@example.test", ct);
        var despachador = api.App.Services.GetRequiredService<DespachadorCorreos>();
        var antes = api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test");

        // La llamada directa (el botón) y el ciclo del despachador compiten por el mismo correo.
        await Task.WhenAll(despachador.DespacharAsync(ot, ct), despachador.DespacharAsync(ot, ct), despachador.DespacharPendientesAsync(ct));
        await despachador.DespacharPendientesAsync(ct);

        api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test").Should().Be(antes + 1);
        api.Envio.Enviados.GetValueOrDefault("doble@example.test").Should().Be(1);
        var intentos = await api.EnDbAsync(db => db.ComunicacionIntentos.Where(i => i.ComunicacionId == ot).OrderBy(i => i.Numero).Select(i => i.Numero).ToListAsync(ct));
        intentos.Should().Equal(1, 2);
        (await api.EnDbAsync(db => db.Comunicaciones.CountAsync(c => c.ComparendoId == comparendo && c.Tipo == TipoComunicacion.Aviso4, ct))).Should().Be(1);
    }

    [Fact]
    public async Task ReaccionesSimultaneas_AlMismoCorreoDelOt_CreanUnSoloAviso4()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (comparendo, ot) = await SolicitudConOtCaidoAsync("CCD-2", "reaccion@example.test", ct);

        // Dos caminos cierran a la vez el mismo correo al OT como enviado y reaccionan.
        async Task ReaccionarAsync()
        {
            await using var scope = api.App.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
            var reaccion = scope.ServiceProvider.GetServices<IReaccionCorreo>().OfType<ReaccionCambioContraventor>().Single();
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var c = await db.Comunicaciones.SingleAsync(x => x.Id == ot, ct);
                c.Estado = EstadoComunicacion.Enviado;
                await reaccion.AlTerminarAsync(c, new ResultadoEnvioCorreo(ResultadoEnvioCorreo.Enviado, null, false, null), ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            });
        }

        await Task.WhenAll(ReaccionarAsync(), ReaccionarAsync());

        (await api.EnDbAsync(db => db.AvisosConductor.CountAsync(a => a.ComparendoId == comparendo && a.TipoAviso == TipoAviso.Aviso4, ct))).Should().Be(1);
        (await api.EnDbAsync(db => db.Comunicaciones.CountAsync(c => c.ComparendoId == comparendo && c.Tipo == TipoComunicacion.Aviso4, ct))).Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SiLaBaseSeCaeAlAnotarElEnvio_ElOtNoLoRecibeOtraVez_YSaleUnSoloAviso4(bool siConfirmo)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var conductor = $"corte{siConfirmo}@example.test".ToLowerInvariant();
        var (comparendo, ot) = await SolicitudConOtCaidoAsync($"CCD-3{(siConfirmo ? 1 : 0)}", conductor, ct);
        var antes = api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test");
        var despachador = api.App.Services.GetRequiredService<DespachadorCorreos>();

        api.Corte.Preparar(siConfirmo);
        (await despachador.DespacharAsync(ot, ct)).Should().Be(EstadoComunicacion.Enviado);
        api.Corte.Paso.Should().BeTrue();
        // Pasó la concesión de 10 minutos: si no quedó anotado, el ciclo lo manda otra vez.
        api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(11);
        await despachador.DespacharPendientesAsync(ct);
        await despachador.DespacharPendientesAsync(ct);

        api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test").Should().Be(antes + 1);
        api.Envio.Enviados.GetValueOrDefault(conductor).Should().Be(1);
        (await api.EnDbAsync(db => db.ComunicacionIntentos.Where(i => i.ComunicacionId == ot).OrderBy(i => i.Numero).Select(i => i.Numero).ToListAsync(ct))).Should().Equal(1, 2);
        (await api.EnDbAsync(db => db.Comunicaciones.CountAsync(c => c.ComparendoId == comparendo && c.Tipo == TipoComunicacion.Aviso4, ct))).Should().Be(1);
        (await api.EnDbAsync(db => db.AvisosConductor.CountAsync(a => a.ComparendoId == comparendo && a.TipoAviso == TipoAviso.Aviso4, ct))).Should().Be(1);
    }

    /// <summary>REX (cierre): si anotar falla del todo, el correo salía otra vez cada 10 minutos, y los demás de la tanda no salían.</summary>
    [Fact]
    public async Task SiNoSePuedeAnotar_NoSaleOtraVez_NoFrenaALosDemas_YSeAnotaCuandoSePueda()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var despachador = api.App.Services.GetRequiredService<DespachadorCorreos>();
        while (await despachador.DespacharPendientesAsync(ct) > 0)
        {
            // Lo que dejaron otras pruebas no cuenta.
        }

        Guid[] correos = [(await SolicitudConOtCaidoAsync("CCD-7", "anota1@example.test", ct)).ComunicacionOt, (await SolicitudConOtCaidoAsync("CCD-8", "anota2@example.test", ct)).ComunicacionOt];
        var antes = api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test");
        Task<List<ComunicacionSaliente>> LeerAsync() => api.EnDbAsync(db => db.Comunicaciones.AsNoTracking().Where(c => correos.Contains(c.Id)).ToListAsync(ct));
        var salieron = api.Reloj.Ahora;

        api.Corte.Siempre = true;
        try
        {
            for (var vez = 0; vez < 3; vez++)
            {
                await despachador.DespacharPendientesAsync(ct);
                api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test").Should().Be(antes + 2, "salen los dos, una sola vez");
                (await LeerAsync()).Should().OnlyContain(c => c.Estado == EstadoComunicacion.Pendiente);
                api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(11);
            }
        }
        finally
        {
            api.Corte.Siempre = false;
        }

        await despachador.DespacharPendientesAsync(ct);
        await despachador.DespacharPendientesAsync(ct);

        api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test").Should().Be(antes + 2);
        (await LeerAsync()).Should().OnlyContain(c => c.Estado == EstadoComunicacion.Enviado && c.EnviadoEn == salieron, "queda con la hora en que salió");
        api.Envio.Enviados.GetValueOrDefault("anota1@example.test").Should().Be(1, "lo que dependía de ese correo se hace al anotarlo");
        api.Envio.Enviados.GetValueOrDefault("anota2@example.test").Should().Be(1);
    }

    /// <summary>REX: el fallo quedó anotado, pero la base no alcanzó a responder. El siguiente intento tiene que enviar, no repetir la anotación.</summary>
    [Fact]
    public async Task SiElFalloSiQuedoAnotado_ElSiguienteIntentoEnviaDeVerdad()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (_, ot) = await SolicitudConOtCaidoAsync("CCD-9", "vuelta@example.test", ct);
        var despachador = api.App.Services.GetRequiredService<DespachadorCorreos>();
        var antes = api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test");
        api.Envio.CaerOt(1);
        api.Corte.ConfirmaSinResponder = true;

        await FluentActions.Awaiting(() => despachador.DespacharAsync(ot, ct)).Should().ThrowAsync<InvalidOperationException>();
        (await api.EnDbAsync(db => db.Comunicaciones.SingleAsync(c => c.Id == ot, ct))).CantidadReintentos.Should().Be(2, "el fallo sí quedó anotado");
        api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(11);

        (await despachador.DespacharAsync(ot, ct)).Should().Be(EstadoComunicacion.Enviado);
        api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test").Should().Be(antes + 1);
        (await api.EnDbAsync(db => db.ComunicacionIntentos.CountAsync(i => i.ComunicacionId == ot, ct))).Should().Be(3);
    }

    /// <summary>Quien lo pidió cierra la página mientras el correo sale, o cuando ya había salido.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SiSeCancelaMientrasSale_ODespues_QuedaAnotado_YElOtNoLoRecibeOtraVez(bool mientrasSale)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var (comparendo, ot) = await SolicitudConOtCaidoAsync($"CCD-4{(mientrasSale ? 1 : 0)}", $"cancela{(mientrasSale ? 1 : 0)}@example.test", ct);
        var antes = api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test");
        var despachador = api.App.Services.GetRequiredService<DespachadorCorreos>();

        // Cancelar antes sigue sirviendo: no sale nada.
        await FluentActions.Awaiting(() => despachador.DespacharAsync(ot, new CancellationToken(true))).Should().ThrowAsync<OperationCanceledException>();
        api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test").Should().Be(antes);

        using var pagina = new CancellationTokenSource();
        if (mientrasSale)
            api.Envio.AlEntregar = pagina.CancelAsync;
        else
            api.Envio.AlSalir = pagina.Cancel;
        try
        {
            (await despachador.DespacharAsync(ot, pagina.Token)).Should().Be(EstadoComunicacion.Enviado);
        }
        finally
        {
            (api.Envio.AlEntregar, api.Envio.AlSalir) = (null, null);
        }

        pagina.IsCancellationRequested.Should().BeTrue();
        api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(11);
        await despachador.DespacharPendientesAsync(ct);
        await despachador.DespacharPendientesAsync(ct);

        (await api.EnDbAsync(db => db.Comunicaciones.SingleAsync(c => c.Id == ot, ct))).Estado.Should().Be(EstadoComunicacion.Enviado);
        api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test").Should().Be(antes + 1);
        (await api.EnDbAsync(db => db.Comunicaciones.CountAsync(c => c.ComparendoId == comparendo && c.Tipo == TipoComunicacion.Aviso4, ct))).Should().Be(1);
    }

    /// <summary>El servidor se apaga con dos correos tomados: termina el que está saliendo, y el otro sale una sola vez cuando vence la marca.</summary>
    [Fact]
    public async Task SiElServidorSeApaga_TerminaElQueEstaSaliendo_YElOtroSaleDespuesUnaSolaVez()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var despachador = api.App.Services.GetRequiredService<DespachadorCorreos>();
        while (await despachador.DespacharPendientesAsync(ct) > 0)
        {
            // Lo que dejaron otras pruebas no puede ser el correo que está saliendo.
        }

        Guid[] correos = [(await SolicitudConOtCaidoAsync("CCD-5", "apaga1@example.test", ct)).ComunicacionOt, (await SolicitudConOtCaidoAsync("CCD-6", "apaga2@example.test", ct)).ComunicacionOt];
        var antes = api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test");
        int Salieron() => api.Envio.Enviados.GetValueOrDefault("radicacion@movilidad.test") - antes;
        Task<List<EstadoComunicacion>> EstadosAsync() => api.EnDbAsync(db => db.Comunicaciones.Where(c => correos.Contains(c.Id)).Select(c => c.Estado).ToListAsync(ct));

        var saliendo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.Envio.AlEntregar = () =>
        {
            saliendo.TrySetResult();
            return Task.CompletedTask;
        };
        using (var servidor = new DespachadorCorreos(api.App.Services.GetRequiredService<IServiceScopeFactory>(), api.Reloj, NullLogger<DespachadorCorreos>.Instance))
        {
            await servidor.StartAsync(ct);
            await saliendo.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
            await servidor.StopAsync(ct);
        }

        api.Envio.AlEntregar = null;
        Salieron().Should().Be(1);
        (await EstadosAsync()).Should().BeEquivalentTo([EstadoComunicacion.Enviado, EstadoComunicacion.Pendiente]);

        // El servidor vuelve: mientras dure la marca no lo toca nadie.
        await despachador.DespacharPendientesAsync(ct);
        Salieron().Should().Be(1);
        api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(11);
        await despachador.DespacharPendientesAsync(ct);
        await despachador.DespacharPendientesAsync(ct);
        Salieron().Should().Be(2);
        (await EstadosAsync()).Should().AllBeEquivalentTo(EstadoComunicacion.Enviado);
    }

    /// <summary>Solicitud de cambio cuyo correo al OT quedó PENDIENTE por una caída transitoria; el reloj ya pasó la espera.</summary>
    private async Task<(Guid Comparendo, Guid ComunicacionOt)> SolicitudConOtCaidoAsync(string numero, string correoConductor, CancellationToken ct)
    {
        api.Reloj.Hoy(new DateOnly(2026, 10, 9));
        var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));
        (await super.PatchAsJsonAsync("/api/v1/comparendos/admin/organismos/aaaaaaaa-0001-4000-8000-000000000001", new { correosRadicacion = new[] { "radicacion@movilidad.test" } }, ct)).EnsureSuccessStatusCode();
        var empresa = await EmpresaAsync(api, cambio: true);
        var id = (await IngresarAsync(api, empresa, propietarioEsElNit: true, Item(numero))).Values.Single();
        var cliente = api.Cliente(new UsuarioDePrueba(empresa,
            [Permisos.BandejaVer, Permisos.ContraventorAsignar, Permisos.ContraventorDocumentos, Permisos.CambioContraventorSolicitar, Permisos.RepresentantesGestionar]));
        (await cliente.PutAsJsonAsync($"/api/v1/comparendos/comparendos/{id}/contraventor", new
        {
            tipoDocumento = "CC", numeroDocumento = "1020304050", nombres = "Juan Pérez", correo = correoConductor, declaracionTratamientoDatos = true,
        }, ct)).EnsureSuccessStatusCode();
        foreach (var tipo in new[] { "Cedula", "Licencia" })
        {
            using var pdf = new MultipartFormDataContent { { new ByteArrayContent("%PDF-1.4"u8.ToArray()) { Headers = { ContentType = new MediaTypeHeaderValue("application/pdf") } }, "archivo", "d.pdf" } };
            (await cliente.PostAsync($"/api/v1/comparendos/comparendos/{id}/documentos?tipo={tipo}", pdf, ct)).EnsureSuccessStatusCode();
        }

        await RepresentanteDelNitAsync(api, cliente, empresa, ct);
        api.Envio.CaerOt(1);
        (await cliente.PostAsync($"/api/v1/comparendos/comparendos/{id}/cambio-contraventor", null, ct)).EnsureSuccessStatusCode();
        var ot = await api.EnDbAsync(db => db.Comunicaciones.Where(c => c.ComparendoId == id && c.Tipo == TipoComunicacion.CambioContraventorOt).Select(c => c.Id).SingleAsync(ct));
        (await api.EnDbAsync(db => db.Comunicaciones.SingleAsync(c => c.Id == ot, ct))).Estado.Should().Be(EstadoComunicacion.Pendiente);
        api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(2);
        return (id, ot);
    }
}

/// <summary>Lo mismo con una carta, que al cerrarse cuenta lo que pasó en cada uno de sus comparendos.</summary>
public sealed class CorreoDeCartaSinRepetirTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task SiLaBaseSeCaeAlAnotarElEnvio_CadaComparendoLoCuentaUnaVez(bool siConfirmo, bool falla)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync($"CORTE{(siConfirmo ? 1 : 0)}{(falla ? 1 : 0)}", 2);
        var (id, radicado) = await CrearAsync(cliente, ids);
        if (falla)
            Api.Fallan[Buzon] = "ERROR";
        var salidas = 0;
        Api.AlEnviar = () =>
        {
            if (++salidas == 1)
                Api.Corte.Preparar(siConfirmo);
        };

        await ProcesarAsync();
        Api.Corte.Paso.Should().BeTrue();
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(11);
        await Api.App.Services.GetRequiredService<DespachadorCorreos>().DespacharPendientesAsync(Ct);
        Api.AlEnviar = null;

        salidas.Should().Be(1, "el correo ya había salido");
        Api.Enviados.Count(c => c.Asunto.Contains(radicado, StringComparison.Ordinal)).Should().Be(falla ? 0 : 1);
        var (carta, dps, _) = await LeerAsync(id);
        carta.Estado.Should().Be(falla ? EstadoCartaDp.EnvioFallido : EstadoCartaDp.Enviada);
        dps.Should().HaveCount(2).And.OnlyContain(d => d.Estado == (falla ? EstadoDp.EnvioFallido : EstadoDp.Enviado));
        (await EventosAsync(ids, falla ? TipoEventoTimeline.DpEnvioFallido : TipoEventoTimeline.DpEnviado)).Should().HaveCount(2, "uno por comparendo");
        (await Api.EnDbAsync(db => db.ComunicacionIntentos.CountAsync(i => db.Comunicaciones.Any(m => m.Id == i.ComunicacionId && m.CartaId == id), Ct))).Should().Be(1);
    }
}
