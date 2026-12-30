using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Infraestructura.Archivos;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.DerechosPeticion;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Modulos.Marca;
using Flit.Comparendos.Api.Modulos.Ocr;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Modulos.Trabajos;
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
public sealed class ApiConCartas : ApiConProductos
{
    public ConcurrentQueue<CorreoParaEnviar> Enviados { get; } = new();

    /// <summary>Buzones que fallan; con <c>REBOTE</c>, que no existen.</summary>
    public ConcurrentDictionary<string, string> Fallan { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentQueue<SolicitudCarta> Armadas { get; } = new();
    public ConcurrentQueue<SolicitudInsistencia> Insistidas { get; } = new();

    /// <summary>Lo que pasa mientras se arma el PDF, por radicado.</summary>
    public ConcurrentDictionary<string, Func<Task>> AlArmar { get; } = new();

    /// <summary>Lo mismo para todas, sin saber antes el radicado (el envío automático lo asigna solo).</summary>
    public Func<SolicitudCarta, Task>? AlArmarTodas { get; set; }

    /// <summary>Lo que pasa una sola vez, justo cuando la API va a leer el texto aprobado.</summary>
    public Func<Task>? AlLeerTexto { get; set; }

    /// <summary>Lo que pasa una sola vez, justo cuando la API va a leer el membrete: ya revisó los comparendos y todavía no crea la carta.</summary>
    public Func<Task>? AlLeerMarca { get; set; }

    /// <summary>Lo que pasa cada vez que un correo se entrega al transporte.</summary>
    public Action? AlEnviar { get; set; }

    /// <summary>Lo que pasa mientras el almacén guarda un archivo, con el tipo del archivo.</summary>
    public Func<string, Task>? AlGuardar { get; set; }

    public CorteAlConfirmar Corte { get; } = new();

    /// <summary>Lo que devuelve la lectura del PDF de un correo, por su id. Sin registrar, se lee como en el modo simulado.</summary>
    public ProveedorLecturaDePrueba Lectura { get; } = new();

    /// <summary>Radicados que se arman con el compositor de verdad.</summary>
    public ConcurrentDictionary<string, bool> DeVerdad { get; } = new();

    protected override void Reemplazar(IServiceCollection services)
    {
        base.Reemplazar(services);
        services.AddScoped<IEnvioCorreo>(_ => new Envio(this));
        services.AddScoped<ILectorRespuestaDp>(_ => new Lector(this));
        services.ConfigureDbContext<ComparendosDb>(o => o.AddInterceptors(Corte));
        services.AddScoped<IAlmacenArchivos>(s => new Almacen(this, new AlmacenEnBase(s.GetRequiredService<ComparendosDb>())));
        services.AddScoped<ITextosDp>(s => new Textos(this, ActivatorUtilities.CreateInstance<ServicioTextosDp>(s)));
        services.AddScoped<IMarcaEmpresa>(s => new Marca(this, s.GetRequiredService<MarcaEmpresa>()));
        services.AddScoped<ICompositorCarta>(s => new Compositor(this, s.GetRequiredService<ITextosDp>(), ActivatorUtilities.CreateInstance<CompositorCarta>(s)));
    }

    private sealed class Lector(ApiConCartas api) : ILectorRespuestaDp
    {
        public bool Disponible => true;

        public Task<ResultadoLecturaRespuesta> LeerAsync(EntradaLecturaRespuesta entrada, CancellationToken ct) =>
            api.Lectura.PorMarcador.ContainsKey(entrada.CorreoId.ToString()) ? new LectorRespuestaDp(api.Lectura, "modelo-prueba").LeerAsync(entrada, ct) : new LectorRespuestaSimulado().LeerAsync(entrada, ct);
    }

    private sealed class Envio(ApiConCartas api) : IEnvioCorreo
    {
        public Task<ResultadoEnvioCorreo> EnviarAsync(Guid? tenantId, CorreoParaEnviar correo, CancellationToken ct)
        {
            api.AlEnviar?.Invoke();
            if (api.Fallan.TryGetValue(correo.DestinatarioEmail, out var r))
                return Task.FromResult(new ResultadoEnvioCorreo(r, "Status(StatusCode=Unavailable)", false, null));
            api.Enviados.Enqueue(correo);
            return Task.FromResult(new ResultadoEnvioCorreo(ResultadoEnvioCorreo.Enviado, null, false, Guid.NewGuid().ToString()));
        }
    }

    private sealed class Almacen(ApiConCartas api, IAlmacenArchivos real) : IAlmacenArchivos
    {
        public async Task<ArchivoGuardado> GuardarAsync(Guid empresaId, string tipo, string nombre, string contentType, byte[] contenido, CancellationToken ct)
        {
            if (api.AlGuardar is { } algo)
                await algo(tipo);
            return await real.GuardarAsync(empresaId, tipo, nombre, contentType, contenido, ct);
        }

        public Task<byte[]?> LeerAsync(string referencia, CancellationToken ct) => real.LeerAsync(referencia, ct);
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

    private sealed class Marca(ApiConCartas api, IMarcaEmpresa real) : IMarcaEmpresa
    {
        public async Task<MarcaVigente> VigenteAsync(Guid tenantId, CancellationToken ct)
        {
            if (api.AlLeerMarca is { } algo)
            {
                api.AlLeerMarca = null;
                await algo();
            }

            return await real.VigenteAsync(tenantId, ct);
        }

        public Task<MarcaVigente> DeVersionAsync(Guid tenantId, Guid? membreteId, CancellationToken ct) => real.DeVersionAsync(tenantId, membreteId, ct);
    }

    private sealed class Compositor(ApiConCartas api, ITextosDp textos, ICompositorCarta real) : ICompositorCarta
    {
        public async Task<DocumentoCarta> CartaAsync(SolicitudCarta solicitud, CancellationToken ct)
        {
            api.Armadas.Enqueue(solicitud);
            if (api.AlArmarTodas is { } siempre)
                await siempre(solicitud);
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

    /// <summary>Quien reenvía cartas desde el Centro de Mensajes.</summary>
    private protected HttpClient Mensajes(Guid empresa) => Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.AvisosEnviar, Permisos.DpEnviar, Permisos.DpEnviarMasivo]));

    /// <summary>Como lo hace una persona desde el detalle.</summary>
    private protected async Task InactivarAsync(Guid empresa, Guid comparendo) =>
        (await Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ComparendoInactivar])).PostAsJsonAsync($"{Raiz}/comparendos/{comparendo}/inactivar", new { motivo = "La empresa no sigue con él" }, Ct)).EnsureSuccessStatusCode();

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
        (await Super.PatchAsJsonAsync($"{Raiz}/admin/organismos/aaaaaaaa-0001-4000-8000-000000000001", new { correosRadicacion = new[] { Buzon } }, Ct)).EnsureSuccessStatusCode();
        await using var scope = Api.App.Services.CreateAsyncScope();
        var pdf = await scope.ServiceProvider.GetRequiredService<RegistroArchivos>().GuardarAsync(empresa, "derecho_peticion", "anterior.pdf", "application/pdf", "%PDF-1.4"u8.ToArray(), Ct, null);
        await scope.ServiceProvider.GetRequiredService<ComparendosDb>().SaveChangesAsync(Ct);
        // Su tipología ya no se ofrece: así quedó en la base, y así se reintenta.
        return await Api.EnDbAsync(async db =>
        {
            var dci = await db.Tipologias.Where(t => t.Codigo == "DCI").Select(t => t.Id).SingleAsync(Ct);
            db.TipologiasEmpresa.Add(new TipologiaEmpresa { TenantId = empresa, TipologiaId = dci, Habilitada = true, CreadoEn = Api.Reloj.Ahora });
            var c = await db.Comparendos.SingleAsync(x => x.Id == comparendo, Ct);
            (c.TieneDp, c.Gestionado) = (true, true);
            var (id, radicado, creado) = (Guid.CreateVersion7(), $"DCI-{Guid.NewGuid():N}"[..20], Api.Reloj.Ahora.AddDays(-1));
            // Como lo dejó la migración: una carta de un comparendo con el mismo id.
            db.CartasDp.Add(new CartaDp
            {
                Id = id, TenantId = empresa, Radicado = radicado, PropietarioDocumento = NitGestora, OrganismoTransitoId = c.OrganismoTransitoId!.Value, TipologiaId = dci, Total = 1,
                Estado = EstadoCartaDp.EnvioFallido, MotivoFallo = "Falló", CorreosDestino = [Buzon], DocumentoArchivoId = pdf, CreadoEn = creado,
            });
            await db.SaveChangesAsync(Ct);
            db.DerechosPeticion.Add(new DerechoPeticion
            {
                Id = id, CartaId = id, Orden = 1, TenantId = empresa, ComparendoId = comparendo, TipologiaId = dci, Radicado = radicado, OrganismoTransitoId = c.OrganismoTransitoId!.Value, DocumentoArchivoId = pdf,
                Estado = EstadoDp.EnvioFallido, CorreosDestino = [Buzon], EnviadoPor = Guid.NewGuid(), CreadoEn = creado,
            });
            await db.SaveChangesAsync(Ct);
            return id;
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

    /// <summary>Mientras corre <paramref name="algo"/>, el texto de FLIT está sin aprobar.</summary>
    private protected async Task SinTextoAprobadoAsync(Func<Task> algo)
    {
        Task PonerAsync(EstadoTextoDp de, EstadoTextoDp a) => Api.EnDbAsync(db => db.TextosDpVersion.Where(v => v.TenantId == null && v.Estado == de).ExecuteUpdateAsync(u => u.SetProperty(v => v.Estado, a), Ct));
        await PonerAsync(EstadoTextoDp.Aprobada, EstadoTextoDp.Borrador);
        try
        {
            await algo();
        }
        finally
        {
            await PonerAsync(EstadoTextoDp.Borrador, EstadoTextoDp.Aprobada);
        }
    }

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
    private protected Task TerminarAsync(Guid correo, Func<Task> antesDeConfirmar, EstadoComunicacion estado = EstadoComunicacion.Enviado) => Task.Run(async () =>
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            var m = await db.Comunicaciones.SingleAsync(x => x.Id == correo, Ct);
            m.Estado = estado;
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

    private protected async Task FirmaAsync(Guid empresa, Guid representante)
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
        using var firma = new MultipartFormDataContent { { new ByteArrayContent(Convert.FromBase64String(png)) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } }, "archivo", "firma.png" } };
        (await Api.Cliente(new UsuarioDePrueba(empresa, Operador)).PostAsync($"{Raiz}/representantes/{representante}/documentos/firma", firma, Ct)).EnsureSuccessStatusCode();
    }

    private protected async Task AlertasAsync(Guid empresa) =>
        (await Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ConfiguracionEditar])).PutAsJsonAsync($"{Raiz}/configuracion/correo", new { canalCorreo = "FlitSmtp", correosAlertaOperativa = new[] { "alertas@gestora.test" } }, Ct)).EnsureSuccessStatusCode();

    private protected Task CorrerAsync(Guid? empresa) => CorrerConAsync(empresa, Ct);

    private protected async Task CorrerConAsync(Guid? empresa, CancellationToken ct)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var ejecutor = scope.ServiceProvider.GetServices<IEjecutorTrabajo>().OfType<EnvioAutomaticoDp>().Single();
        await ejecutor.EjecutarAsync(new SolicitudTrabajo(TipoTrabajo.EnvioAutomaticoDp, Disparo.Programado, empresa), ct);
    }

    /// <summary>El último resumen que se le envió a la empresa, tal como se lee.</summary>
    private protected async Task<string> ResumenAsync(Guid empresa)
    {
        var archivo = await Api.EnDbAsync(db => db.Comunicaciones.Where(c => c.TenantId == empresa && c.Tipo == TipoComunicacion.ResumenEnvioAutomaticoDp).OrderByDescending(c => c.CreadoEn).Select(c => c.CuerpoHtmlArchivoId).FirstAsync(Ct));
        await using var scope = Api.App.Services.CreateAsyncScope();
        return WebUtility.HtmlDecode(Encoding.UTF8.GetString((await scope.ServiceProvider.GetRequiredService<RegistroArchivos>().LeerAsync(archivo, Ct))!.Value.Contenido));
    }

    private protected Task<CartaDpInsistencia> InsistenciaAsync(Guid carta) => Api.EnDbAsync(db => db.CartaDpInsistencias.AsNoTracking().Where(i => i.CartaId == carta).OrderByDescending(i => i.Numero).FirstAsync(Ct));

    /// <summary>Registra lo que contestó el organismo, con el PDF de un correo o con uno propio.</summary>
    private protected async Task ResponderAsync(Guid empresa, Guid carta, (Guid Comparendo, string Sentido)[] renglones, string radicado = "OT-1", Guid? archivo = null, DateOnly? fecha = null)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var pdf = archivo ?? await PdfRecibidoAsync(empresa);
        await scope.ServiceProvider.GetRequiredService<IRespuestasCarta>().RegistrarAsync(empresa, carta, new RespuestaCarta(fecha ?? Hoy, radicado, pdf, [.. renglones.Select(r => new RespuestaRenglon(r.Comparendo, r.Sentido))]), Actor.Sistema, Ct);
        await scope.ServiceProvider.GetRequiredService<ComparendosDb>().SaveChangesAsync(Ct);
    }

    private protected async Task<Guid> PdfRecibidoAsync(Guid empresa)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var id = await scope.ServiceProvider.GetRequiredService<RegistroArchivos>().GuardarAsync(empresa, "correo_entrante", "r.pdf", "application/pdf", Encoding.ASCII.GetBytes($"%PDF-1.4 {Guid.NewGuid()}"), Ct);
        await scope.ServiceProvider.GetRequiredService<ComparendosDb>().SaveChangesAsync(Ct);
        return id;
    }

    /// <summary>Un correo del organismo que el buzón ya asoció. Devuelve su PDF.</summary>
    private protected async Task<Guid> RecibidoAsync(Guid empresa, Guid carta, ClasificacionCorreo clasificacion, SentidoRespuestaOt? sugerido, bool conPdf = true, DerechoPeticion? dp = null, Guid? insistencia = null, string datos = "{}")
    {
        var archivo = await PdfRecibidoAsync(empresa);
        await Api.EnDbAsync(async db =>
        {
            var id = Guid.CreateVersion7();
            db.CorreosEntrantes.Add(new CorreoEntrante
            {
                Id = id, MessageId = $"<{id}@movilidad.test>", Remitente = Buzon, Asunto = "Respuesta", RecibidoEn = Api.Reloj.Ahora, CreadoEn = Api.Reloj.Ahora, AsociadoEn = Api.Reloj.Ahora, Clasificacion = clasificacion, SentidoSugerido = sugerido,
                Estado = EstadoCorreoEntrante.Asociado, TenantId = empresa, CartaId = carta, CartaInsistenciaId = insistencia, DerechoPeticionId = dp?.Id, ComparendoId = dp?.ComparendoId, DatosExtraidos = datos,
            });
            if (conPdf)
                db.CorreoEntranteAdjuntos.Add(new CorreoEntranteAdjunto { Id = Guid.CreateVersion7(), CorreoId = id, ArchivoId = archivo, Nombre = "r.pdf", ContentType = "application/pdf", TamanoBytes = 1, Sha256 = new string('0', 64) });
            return await db.SaveChangesAsync(Ct);
        });
        return archivo;
    }
}
