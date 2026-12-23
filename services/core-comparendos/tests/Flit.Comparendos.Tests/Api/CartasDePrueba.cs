using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Api.Semillas;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>Correo y compositor de mentira: qué se les pidió y qué responden. Así las pruebas no dependen del PDF de verdad (S2.2).</summary>
public sealed class ApiConCartas : ApiConFuente
{
    public ConcurrentQueue<CorreoParaEnviar> Enviados { get; } = new();

    /// <summary>Buzones que fallan; con <c>REBOTE</c>, que no existen.</summary>
    public ConcurrentDictionary<string, string> Fallan { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentQueue<SolicitudCarta> Armadas { get; } = new();
    public ConcurrentQueue<SolicitudInsistencia> Insistidas { get; } = new();

    /// <summary>Lo que pasa mientras se arma el PDF, por radicado.</summary>
    public ConcurrentDictionary<string, Func<Task>> AlArmar { get; } = new();

    /// <summary>Lo que pasa una sola vez, justo cuando la API va a leer el texto aprobado.</summary>
    public Func<Task>? AlLeerTexto { get; set; }

    /// <summary>Radicados que se arman con el compositor de verdad.</summary>
    public ConcurrentDictionary<string, bool> DeVerdad { get; } = new();

    protected override void Reemplazar(IServiceCollection services)
    {
        base.Reemplazar(services);
        services.AddScoped<IEnvioCorreo>(_ => new Envio(this));
        services.AddScoped<ITextosDp>(s => new Textos(this, ActivatorUtilities.CreateInstance<ServicioTextosDp>(s)));
        services.AddScoped<ICompositorCarta>(s => new Compositor(this, s.GetRequiredService<ITextosDp>(), ActivatorUtilities.CreateInstance<CompositorCarta>(s)));
    }

    private sealed class Envio(ApiConCartas api) : IEnvioCorreo
    {
        public Task<ResultadoEnvioCorreo> EnviarAsync(Guid? tenantId, CorreoParaEnviar correo, CancellationToken ct)
        {
            if (api.Fallan.TryGetValue(correo.DestinatarioEmail, out var r))
                return Task.FromResult(new ResultadoEnvioCorreo(r, "Status(StatusCode=Unavailable)", false, null));
            api.Enviados.Enqueue(correo);
            return Task.FromResult(new ResultadoEnvioCorreo(ResultadoEnvioCorreo.Enviado, null, false, Guid.NewGuid().ToString()));
        }
    }

    private sealed class Textos(ApiConCartas api, ITextosDp real) : ITextosDp
    {
        public async Task<TextoVigente?> VigenteAsync(Guid tenantId, CancellationToken ct)
        {
            if (api.AlLeerTexto is { } algo)
            {
                api.AlLeerTexto = null;
                await algo();
            }

            return await real.VigenteAsync(tenantId, ct);
        }
    }

    private sealed class Compositor(ApiConCartas api, ITextosDp textos, ICompositorCarta real) : ICompositorCarta
    {
        public async Task<DocumentoCarta> CartaAsync(SolicitudCarta solicitud, CancellationToken ct)
        {
            api.Armadas.Enqueue(solicitud);
            if (api.AlArmar.TryGetValue(solicitud.Radicado, out var algo))
                await algo();
            if (api.DeVerdad.ContainsKey(solicitud.Radicado))
                return await real.CartaAsync(solicitud, ct);
            return new DocumentoCarta(Encoding.UTF8.GetBytes($"%PDF {solicitud.Radicado} {solicitud.Destinatario.Correo}"),
                solicitud.TextoVersionId ?? (await textos.VigenteAsync(solicitud.TenantId, ct))!.VersionId, solicitud.Marca?.MembreteId);
        }

        public Task<CorreoCarta> CorreoCartaAsync(SolicitudCarta solicitud, CancellationToken ct) => Task.FromResult(new CorreoCarta($"Petición {solicitud.Radicado}", "<p>Hola</p>"));

        public Task<DocumentoCarta> InsistenciaAsync(SolicitudInsistencia solicitud, CancellationToken ct)
        {
            api.Insistidas.Enqueue(solicitud);
            return api.DeVerdad.ContainsKey(solicitud.Radicado) ? real.InsistenciaAsync(solicitud, ct) : CartaAsync(solicitud.Original with { Radicado = solicitud.Radicado }, ct);
        }

        public Task<CorreoCarta> CorreoInsistenciaAsync(SolicitudInsistencia solicitud, CancellationToken ct) => Task.FromResult(new CorreoCarta($"Insistencia {solicitud.Radicado}", "<p>Hola</p>"));
    }
}

/// <summary>Lo que comparten las pruebas de las cartas: una empresa lista para enviar y cómo se crean, procesan y leen sus cartas.</summary>
public abstract class PruebasDeCartas(ApiConCartas api)
{
    private protected ApiConCartas Api { get; } = api;

    private protected const string Raiz = "/api/v1/comparendos";
    private protected const string Buzon = "radicacion@movilidad.test";
    private protected const string Copia = "archivo@movilidad.test";
    private protected static readonly DateOnly Hoy = new(2026, 10, 9);
    private protected static readonly string[] SinMasivo = [Permisos.BandejaVer, Permisos.DpGenerar, Permisos.DpEnviar, Permisos.DpResponder, Permisos.RepresentantesGestionar, Permisos.MensajesVer];
    private protected static readonly string[] Operador = [.. SinMasivo, Permisos.DpEnviarMasivo];

    private protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    private protected HttpClient Super => Api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    /// <summary>Una empresa lista para enviar, con sus comparendos, ante un organismo que recibe por correo.</summary>
    private protected async Task<(Guid Empresa, HttpClient Cliente, Guid[] Comparendos)> ListaAsync(string prefijo, int cuantos, bool conRepresentante = true, bool viejos = false)
    {
        Api.Reloj.Hoy(Hoy);
        Api.Fallan.Clear();
        // Lo que haya dejado a medias otra prueba no se mezcla con esta.
        await ProcesarAsync();
        var empresa = await EmpresaAsync(Api, dp: true);
        var cliente = Api.Cliente(new UsuarioDePrueba(empresa, Operador));
        if (conRepresentante)
        {
            (await cliente.PostAsJsonAsync($"{Raiz}/representantes", new
            {
                alcance = "Empresa", tipoDocumento = "CC", numeroDocumento = "52123456", nombres = "Persona de Prueba", correo = "rl@gestora.test", cargo = "Representante legal",
                direccionNotificacion = "Calle 100 # 9A-45", permisoEnvioDp = true, permisoCambioContraventor = true,
            }, Ct)).EnsureSuccessStatusCode();
        }

        await IngresarAsync(Api, empresa, [.. Enumerable.Range(1, cuantos).Select(i => viejos
            ? Item($"{prefijo}-{i}", fotomulta: false) with { FechaImposicion = new DateOnly(2025, 6, 1), FechaNotificacion = new DateOnly(2025, 6, 5) }
            : Item($"{prefijo}-{i}"))]);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"));
        return (empresa, cliente, await Api.EnDbAsync(db => db.Comparendos.Where(c => c.TenantId == empresa).OrderBy(c => c.NumeroNormalizado).Select(c => c.Id).ToArrayAsync(Ct)));
    }

    private protected async Task<(Guid Id, HttpClient Cliente, Guid[] Comparendos)> FallidaAsync(string prefijo, int cuantos)
    {
        var (_, cliente, ids) = await ListaAsync(prefijo, cuantos);
        Api.Fallan[Buzon] = "ERROR";
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        Api.Fallan.Clear();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        return (id, cliente, ids);
    }

    /// <summary>Un derecho de petición de antes de DP 2.0 cuyo correo falló, con la carta que le puso la migración.</summary>
    private protected async Task<Guid> AnteriorFallidaAsync(Guid empresa, HttpClient cliente, Guid comparendo)
    {
        var dci = await Api.EnDbAsync(db => db.Tipologias.Where(t => t.Codigo == "DCI").Select(t => t.Id).SingleAsync(Ct));
        (await Super.PutAsJsonAsync($"{Raiz}/admin/empresas/{empresa}/tipologias/{dci}", new { habilitada = true }, Ct)).EnsureSuccessStatusCode();
        (await Super.PatchAsJsonAsync($"{Raiz}/admin/organismos/aaaaaaaa-0001-4000-8000-000000000001", new { correosRadicacion = new[] { Buzon } }, Ct)).EnsureSuccessStatusCode();
        Api.Fallan[Buzon] = "ERROR";
        var enviado = await cliente.PostAsJsonAsync($"{Raiz}/comparendos/{comparendo}/dp", new { tipologiaId = dci }, Ct);
        enviado.IsSuccessStatusCode.Should().BeTrue(await enviado.Content.ReadAsStringAsync(Ct));
        Api.Fallan.TryRemove(Buzon, out string? _);
        // Como lo dejó la migración: una carta de un comparendo con el mismo id.
        return await Api.EnDbAsync(async db =>
        {
            var d = await db.DerechosPeticion.SingleAsync(x => x.ComparendoId == comparendo, Ct);
            d.Estado.Should().Be(EstadoDp.EnvioFallido);
            db.CartasDp.Add(new CartaDp
            {
                Id = d.Id, TenantId = empresa, Radicado = d.Radicado, PropietarioDocumento = NitGestora, OrganismoTransitoId = d.OrganismoTransitoId, TipologiaId = dci, Total = 1,
                Estado = EstadoCartaDp.EnvioFallido, MotivoFallo = "Falló", CorreosDestino = [.. d.CorreosDestino], DocumentoArchivoId = d.DocumentoArchivoId, CreadoEn = d.CreadoEn,
            });
            await db.SaveChangesAsync(Ct);
            d.CartaId = d.Id;
            await db.SaveChangesAsync(Ct);
            return d.Id;
        });
    }

    private protected Task CanalAsync(CanalRadicacionDp canal, params (string Correo, string Uso)[] correos) => Api.EnDbAsync(async db =>
    {
        var bogota = Guid.Parse("aaaaaaaa-0001-4000-8000-000000000001");
        var fila = await db.OrganismosCanalDp.SingleOrDefaultAsync(o => o.OrganismoTransitoId == bogota, Ct);
        if (fila is null)
            db.OrganismosCanalDp.Add(fila = new OrganismoCanalDp { OrganismoTransitoId = bogota, CreadoEn = Api.Reloj.Ahora });
        (fila.Canal, fila.EnlacePortal) = (canal, canal == CanalRadicacionDp.Portal ? "https://portal.movilidad.test" : null);
        fila.Correos = JsonSerializer.Serialize(correos.Select(c => new { correo = c.Correo, uso = c.Uso }));
        await db.SaveChangesAsync(Ct);
    });

    private protected static Task<HttpResponseMessage> EnviarAsync(HttpClient cliente, Guid[] ids, Guid? solicitud = null, string[]? claves = null, Guid? tipologia = null) =>
        cliente.PostAsJsonAsync($"{Raiz}/cartas-dp", new { claveSolicitud = solicitud ?? Guid.NewGuid(), comparendoIds = ids, claves, tipologiaId = tipologia }, Ct);

    private protected static async Task<(Guid Id, string Radicado)> CrearAsync(HttpClient cliente, Guid[] ids)
    {
        var r = await EnviarAsync(cliente, ids);
        r.StatusCode.Should().Be(HttpStatusCode.Accepted, await r.Content.ReadAsStringAsync(Ct));
        var carta = (await JsonAsync(r)).GetProperty("cartas").EnumerateArray().Single();
        return (carta.GetProperty("id").GetGuid(), carta.GetProperty("radicado").GetString()!);
    }

    private protected async Task ProcesarAsync()
    {
        while (await Api.App.Services.GetRequiredService<ProcesadorCartas>().ProcesarSiguienteAsync(Ct))
        {
        }
    }

    /// <summary>Lo que hace el despachador al cerrar un correo; <paramref name="antesDeConfirmar"/> corre con la transacción abierta.</summary>
    private protected Task TerminarAsync(Guid correo, Func<Task> antesDeConfirmar) => Task.Run(async () =>
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            var m = await db.Comunicaciones.SingleAsync(x => x.Id == correo, Ct);
            m.Estado = EstadoComunicacion.Enviado;
            foreach (var reaccion in scope.ServiceProvider.GetServices<IReaccionCorreo>())
                await reaccion.AlTerminarAsync(m, new ResultadoEnvioCorreo(ResultadoEnvioCorreo.Enviado, null, false, null), Ct);
            await db.SaveChangesAsync(Ct);
            await antesDeConfirmar();
            await tx.CommitAsync(Ct);
        });
    }, Ct);

    private protected Task<(CartaDp Carta, List<DerechoPeticion> Dps, List<Comparendo> Comparendos)> LeerAsync(Guid carta) => Api.EnDbAsync(async db =>
    {
        var dps = await db.DerechosPeticion.AsNoTracking().Where(d => d.CartaId == carta).OrderBy(d => d.Orden).ToListAsync(Ct);
        var ids = dps.Select(d => d.ComparendoId).ToList();
        return (await db.CartasDp.AsNoTracking().SingleAsync(c => c.Id == carta, Ct), dps, await db.Comparendos.AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync(Ct));
    });

    private protected Task<List<string>> EventosAsync(Guid[] comparendos, TipoEventoTimeline tipo) =>
        Api.EnDbAsync(db => db.Timeline.Where(e => comparendos.Contains(e.ComparendoId) && e.Tipo == tipo).Select(e => e.Descripcion).ToListAsync(Ct));

    private protected static async Task<JsonElement> JsonAsync(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private protected static async Task<string?> CodigoAsync(HttpResponseMessage r) => (await JsonAsync(r)).GetProperty("code").GetString();
}
