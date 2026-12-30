using System.Net.Http.Json;
using Flit.Comparendos.Api.Modulos.Buzon.Asociacion;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.DerechosPeticion;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Modulos.Ocr;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// DP 2.0: la insistencia que envía el sistema. Sale a los tres días hábiles de vencido el plazo, una sola vez por carta, con su propio
/// interruptor, y solo si FLIT sabe de verdad que el organismo no contestó.
/// </summary>
public sealed class InsistenciaAutomaticaDpTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>, IAsyncLifetime
{
    private static readonly Guid Organismo = Guid.Parse("aaaaaaaa-0001-4000-8000-000000000001");

    /// <summary>La carta llegó el 09/10/2026 y vence el martes 03/11/2026: el tercer día hábil es el viernes 6.</summary>
    private static readonly DateOnly Vence = new(2026, 11, 3), Segundo = new(2026, 11, 5), Tercero = new(2026, 11, 6), Siguiente = new(2026, 11, 9);

    public async ValueTask InitializeAsync()
    {
        if (Api.Omitir is not null)
            return;
        (Api.AlArmarTodas, Api.AlLeerMarca, Api.AlEnviar, Api.Corte.Siempre) = (null, null, null, false);
        Api.Fallan.Clear();
        // Un correo suelto que dejó otra prueba también frenaría a esta.
        await Api.EnDbAsync(db => db.CorreosEntrantes.ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, EstadoCorreoEntrante.Descartado), Ct));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    // ── Herramientas ──

    private sealed record Lista(Guid Empresa, HttpClient Cliente, Guid Carta, string Radicado, Guid[] Ids);

    /// <summary>Una carta ya enviada por una persona, de una empresa con la insistencia automática encendida.</summary>
    private async Task<Lista> EnviadaAsync(string prefijo, int cuantos = 2, bool encendida = true, bool conFirma = true)
    {
        var (empresa, cliente, ids) = await ListaAsync(prefijo, cuantos);
        await AdmiteAsync(true);
        await AlertasAsync(empresa);
        if (conFirma)
            await FirmaAsync(empresa, await Api.EnDbAsync(db => db.RepresentantesLegales.Where(r => r.TenantId == empresa).Select(r => r.Id).SingleAsync(Ct)));
        if (encendida)
            await ConfigurarAsync(empresa, new { insistenciaActiva = true });
        var (id, radicado) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        (await LeerAsync(id)).Carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, FechaLimiteRespuestaOt = Vence });
        return new Lista(empresa, cliente, id, radicado, ids);
    }

    /// <summary>Varias cartas vencidas de la misma empresa, en el orden en que le toca a cada una.</summary>
    private async Task<(Guid Empresa, HttpClient Cliente, List<(Guid Id, string Radicado, Guid[] Ids)> Cartas)> VariasAsync(string prefijo, int cartas, int porCarta = 1)
    {
        var (empresa, cliente, ids) = await ListaAsync(prefijo, cartas * porCarta);
        await AdmiteAsync(true);
        await AlertasAsync(empresa);
        await FirmaAsync(empresa, await Api.EnDbAsync(db => db.RepresentantesLegales.Where(r => r.TenantId == empresa).Select(r => r.Id).SingleAsync(Ct)));
        await ConfigurarAsync(empresa, new { insistenciaActiva = true });
        var lista = new List<(Guid, string, Guid[])>();
        foreach (var suyos in ids.Chunk(porCarta))
        {
            var (id, radicado) = await CrearAsync(cliente, suyos);
            lista.Add((id, radicado, suyos));
            Api.Reloj.Ahora = Api.Reloj.Ahora.AddSeconds(1);
        }

        await ProcesarAsync();
        return (empresa, cliente, lista);
    }

    private async Task AdmiteAsync(bool admite) =>
        (await Super.PatchAsJsonAsync($"{Raiz}/admin/organismos/{Organismo}", new { correosRadicacion = new[] { Buzon }, admiteDpPorCorreo = admite }, Ct)).EnsureSuccessStatusCode();

    private async Task ConfigurarAsync(Guid empresa, object cambio)
    {
        var r = await Super.PutAsJsonAsync($"{Raiz}/admin/empresas/{empresa}/envio-automatico-dp", cambio, Ct);
        r.IsSuccessStatusCode.Should().BeTrue(await r.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>La corrida de ese día, con el buzón leído esa mañana.</summary>
    private async Task CorrerElAsync(DateOnly dia, Guid empresa)
    {
        await DiaAsync(dia);
        await CorrerAsync(empresa);
    }

    private async Task DiaAsync(DateOnly dia)
    {
        Api.Reloj.Hoy(dia);
        await LeidoAsync(Api.Reloj.Ahora, null);
    }

    private Task<int> LeidoAsync(DateTimeOffset? en, string? error) => Api.EnDbAsync(async db =>
    {
        var estado = await db.BuzonEstado.SingleOrDefaultAsync(Ct);
        if (estado is null)
            db.BuzonEstado.Add(estado = new BuzonEstado());
        (estado.UltimaLecturaEn, estado.UltimoError) = (en, error);
        return await db.SaveChangesAsync(Ct);
    });

    private Task<List<CartaDpInsistencia>> InsistenciasAsync(Guid empresa) =>
        Api.EnDbAsync(db => db.CartaDpInsistencias.AsNoTracking().Where(i => i.TenantId == empresa).OrderBy(i => i.CreadoEn).ToListAsync(Ct));

    private Task<int> ResumenesAsync(Guid empresa) => Api.EnDbAsync(db => db.Comunicaciones.CountAsync(c => c.TenantId == empresa && c.Tipo == TipoComunicacion.ResumenEnvioAutomaticoDp, Ct));

    private Task<int> CorreosAsync(Guid empresa) => Api.EnDbAsync(db => db.Comunicaciones.CountAsync(c => c.TenantId == empresa && c.Tipo == TipoComunicacion.InsistenciaDpOt, Ct));

    /// <summary>Un correo que el buzón recibió y todavía no es de ninguna empresa.</summary>
    private Task<int> SueltoAsync(string remitente, EstadoCorreoEntrante estado, ClasificacionCorreo clasificacion = ClasificacionCorreo.SinClasificar, bool conPdf = false, TimeSpan hace = default, string? enlace = null, params Guid[] candidatos) => Api.EnDbAsync(async db =>
    {
        var id = Guid.CreateVersion7();
        db.CorreosEntrantes.Add(new CorreoEntrante
        {
            Id = id, MessageId = $"<{id}@movilidad.test>", Remitente = remitente, Asunto = "Asunto secreto", RecibidoEn = Api.Reloj.Ahora.AddDays(3), CreadoEn = Api.Reloj.Ahora - hace, Estado = estado, Clasificacion = clasificacion,
            DatosExtraidos = AsociadorRespuesta.Datos([], null, null, "Motivo secreto", candidatos, hostDescarga: enlace),
        });
        if (conPdf)
            db.CorreoEntranteAdjuntos.Add(new CorreoEntranteAdjunto { Id = Guid.CreateVersion7(), CorreoId = id, ArchivoId = await db.Archivos.Select(f => f.Id).FirstAsync(Ct), Nombre = "r.pdf", ContentType = "application/pdf", TamanoBytes = 1, Sha256 = new string('a', 64) });
        return await db.SaveChangesAsync(Ct);
    });

    private static string Leido(TipoRespuestaLeida tipo) => AsociadorRespuesta.Datos([], new(null, null, null, null, null, tipo, null, null), null, null, []);

    // ── Cuándo sale ──

    [Fact]
    public async Task SaleAlTercerDiaHabil_PorLosQueEsperan_YNuncaUnaSegundaVez()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("SALE", 3);
        await ResponderAsync(x.Empresa, x.Carta, [(x.Ids[0], "Favorable"), (x.Ids[1], "SinFondo")]);

        await CorrerElAsync(Segundo, x.Empresa);
        (await InsistenciasAsync(x.Empresa)).Should().BeEmpty("solo van dos días hábiles");
        await CorrerElAsync(Tercero, x.Empresa);

        var i = (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Subject;
        i.Should().BeEquivalentTo(new { CartaId = x.Carta, Numero = (short)1, Total = 2, EnvioAutomatico = true, Estado = EstadoCartaDp.Enviada, FechaRadicacion = (DateOnly?)Tercero, Canal = CanalRadicacionDp.Correo });
        i.CreadoPor.Should().BeNull("no la envió una persona");
        Api.Enviados.Where(c => c.Asunto == $"Insistencia {i.Radicado}").Select(c => c.DestinatarioEmail).Should().Equal(Buzon);
        (await EventosAsync(x.Ids, TipoEventoTimeline.DpInsistenciaEnviada)).Should().HaveCount(2);
        (await ResumenesAsync(x.Empresa)).Should().Be(0, "salió bien: no hay nada que pedirle a nadie");
        var ficha = (await x.Cliente.GetFromJsonAsync<System.Text.Json.JsonElement>($"{Raiz}/cartas-dp/{x.Carta}", Ct)).GetProperty("insistencias").EnumerateArray().Single();
        ficha.GetProperty("envioAutomatico").GetBoolean().Should().BeTrue();

        // El organismo volvió a dejar vencer el plazo: la siguiente la decide una persona.
        await CorrerElAsync(i.FechaLimiteRespuestaOt!.Value.AddDays(30), x.Empresa);
        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle();
    }

    [Fact]
    public async Task LosFestivosNoCuentan()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("FESTIVO");
        var jueves = new DateOnly(2026, 11, 12);
        await Api.EnDbAsync(async db => await db.CartasDp.Where(c => c.Id == x.Carta).ExecuteUpdateAsync(u => u.SetProperty(c => c.FechaLimiteRespuestaOt, jueves), Ct)
            + await db.DerechosPeticion.Where(d => d.CartaId == x.Carta).ExecuteUpdateAsync(u => u.SetProperty(d => d.FechaLimiteRespuestaOt, jueves), Ct));

        // Viernes 13, fin de semana, lunes 16 festivo y martes 17: van dos.
        await CorrerElAsync(new DateOnly(2026, 11, 17), x.Empresa);
        (await InsistenciasAsync(x.Empresa)).Should().BeEmpty();
        await CorrerElAsync(new DateOnly(2026, 11, 18), x.Empresa);
        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle();
    }

    [Fact]
    public async Task SiUnoVenceDespues_EsperaAlUltimo_PorqueSoloHayUna()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("ULTIMO");
        await Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.CartaId == x.Carta && d.ComparendoId == x.Ids[0]).ExecuteUpdateAsync(u => u.SetProperty(d => d.FechaLimiteRespuestaOt, Vence.AddDays(1)), Ct));

        await CorrerElAsync(Tercero, x.Empresa);
        (await InsistenciasAsync(x.Empresa)).Should().BeEmpty();
        (await ResumenesAsync(x.Empresa)).Should().Be(0, "todavía no toca");
        await CorrerElAsync(Siguiente, x.Empresa);
        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Which.Total.Should().Be(2);
    }

    // ── Los interruptores ──

    [Theory]
    [InlineData(false, false, 0, 0)]
    [InlineData(true, false, 0, 1)]
    [InlineData(false, true, 1, 0)]
    [InlineData(true, true, 1, 1)]
    public async Task CadaInterruptorEnciendeSoloLoSuyo(bool cartas, bool insistencias, int insistidas, int nuevas)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync($"INT{(cartas ? 1 : 0)}{(insistencias ? 1 : 0)}", encendida: false);
        await PendienteAsync(x.Empresa, $"NUE{(cartas ? 1 : 0)}{(insistencias ? 1 : 0)}");
        await ConfigurarAsync(x.Empresa, new { activo = cartas, insistenciaActiva = insistencias });

        await CorrerElAsync(Tercero, x.Empresa);

        (await InsistenciasAsync(x.Empresa)).Should().HaveCount(insistidas);
        (await AutomaticasAsync(x.Empresa)).Should().Be(nuevas);
    }

    [Fact]
    public async Task ElTopeEsUnoSolo_YPrimeroSalenLasInsistencias()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("TOPE");
        await PendienteAsync(x.Empresa, "TOPENUEVO");
        await ConfigurarAsync(x.Empresa, new { activo = true, topeDiario = 1 });

        await CorrerElAsync(Tercero, x.Empresa);
        ((await InsistenciasAsync(x.Empresa)).Count, await AutomaticasAsync(x.Empresa)).Should().Be((1, 0));
        await CorrerAsync(x.Empresa);
        (await AutomaticasAsync(x.Empresa)).Should().Be(0, "el tope del día ya se usó");
        await CorrerElAsync(Siguiente, x.Empresa);
        ((await InsistenciasAsync(x.Empresa)).Count, await AutomaticasAsync(x.Empresa)).Should().Be((1, 1));
    }

    [Fact]
    public async Task SiElTopeYaSeUso_LaInsistenciaEsperaAlOtroDia()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("SINCUPO", encendida: false);
        await PendienteAsync(x.Empresa, "SINCUPONUEVO");
        await ConfigurarAsync(x.Empresa, new { activo = true, topeDiario = 1 });
        await CorrerElAsync(Tercero, x.Empresa);
        (await AutomaticasAsync(x.Empresa)).Should().Be(1);

        await ConfigurarAsync(x.Empresa, new { insistenciaActiva = true });
        await CorrerAsync(x.Empresa);
        (await InsistenciasAsync(x.Empresa)).Should().BeEmpty();
        await CorrerElAsync(Siguiente, x.Empresa);
        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle();
    }

    [Fact]
    public async Task ApagarlaMientrasCorre_LaDetiene_AunqueLasCartasSigan()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("APAGAR");
        await ConfigurarAsync(x.Empresa, new { activo = true });
        Api.AlLeerMarca = () => ConfigurarAsync(x.Empresa, new { insistenciaActiva = false });

        await CorrerElAsync(Tercero, x.Empresa);

        Api.AlLeerMarca.Should().BeNull("se apagó cuando ya la estaba armando");
        (await InsistenciasAsync(x.Empresa)).Should().BeEmpty();
    }

    [Fact]
    public async Task VariasCorridasALaVez_EnvianUnaSola()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("ALAVEZ");
        await DiaAsync(Tercero);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CorrerAsync(x.Empresa)));

        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle();
        (await CorreosAsync(x.Empresa)).Should().Be(1);
    }

    [Fact]
    public async Task SoloTocaALaEmpresaQueLaTieneEncendida()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var apagada = await EnviadaAsync("AJENA", encendida: false);
        var suya = await EnviadaAsync("SUYA");

        await DiaAsync(Tercero);
        await CorrerAsync(null);

        (await InsistenciasAsync(suya.Empresa)).Should().ContainSingle();
        (await InsistenciasAsync(apagada.Empresa)).Should().BeEmpty();
        (await ResumenesAsync(apagada.Empresa)).Should().Be(0);
    }

    // ── Cuándo no insiste y lo decide una persona ──

    [Theory]
    [InlineData("por registrar", "nadie la ha registrado")]
    [InlineData("registrada a medias", "hay comparendos sin su respuesta registrada")]
    [InlineData("salió por el correo de la empresa", "no salió por el correo de FLIT")]
    [InlineData("se radicó por fuera", "no salió por el correo de FLIT")]
    [InlineData("acuse con PDF sin asociar", "todavía no está asociado")]
    [InlineData("acuse con un enlace al PDF", "todavía no está asociado")]
    [InlineData("acuse con un enlace al PDF, con candidato", "todavía no está asociado")]
    [InlineData("parecía un acuse y no se leyó", "no reconoció como respuesta")]
    [InlineData("parecía un acuse y contesta", "no reconoció como respuesta")]
    [InlineData("buzón con correos atrasados", "no pudo leer hoy completo el buzón")]
    [InlineData("en estudio", "en estudio o que amplió el plazo")]
    [InlineData("no reconocido", "no reconoció como respuesta")]
    [InlineData("sin asociar, con candidato", "todavía no está asociado")]
    [InlineData("sin asociar, no se pudo leer", "todavía no está asociado")]
    [InlineData("acaba de llegar", "todavía no está asociado")]
    [InlineData("desde un dominio aprendido", "todavía no está asociado")]
    [InlineData("buzón sin leer hoy", "no pudo leer hoy completo el buzón")]
    [InlineData("buzón leído a medias", "no pudo leer hoy completo el buzón")]
    [InlineData("sin firma", "no tiene su firma cargada")]
    [InlineData("organismo sin marca", "no recibe insistencias automáticas")]
    [InlineData("organismo por portal", "no recibe insistencias automáticas")]
    [InlineData("contestan a la empresa", "un correo de la empresa que FLIT no lee")]
    public async Task SiNoEsSeguroQueNoContestaron_NoSale_YElResumenDiceQueHacer(string caso, string motivo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync($"FRENO{caso.Length}{motivo.Length}", conFirma: caso != "sin firma");
        var dominio = $"pqrs{Guid.NewGuid():N}.test";
        await DiaAsync(Tercero);
        await (caso switch
        {
            "registrada a medias" => ContestaronTodoYSeRegistroUnoAsync(x),
            "salió por el correo de la empresa" => Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == x.Carta).ExecuteUpdateAsync(u => u.SetProperty(m => m.CanalCorreo, CanalCorreo.EmpresaApi), Ct)),
            "se radicó por fuera" => Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == x.Carta).ExecuteUpdateAsync(u => u.SetProperty(c => c.Canal, CanalRadicacionDp.Portal), Ct)),
            "acuse con PDF sin asociar" => SueltoAsync("pqrs@movilidad.test", EstadoCorreoEntrante.SinAsociar, ClasificacionCorreo.AcuseRadicacion, conPdf: true),
            "acuse con un enlace al PDF" => SueltoAsync("pqrs@movilidad.test", EstadoCorreoEntrante.SinAsociar, ClasificacionCorreo.AcuseRadicacion, enlace: "descargas.test"),
            "acuse con un enlace al PDF, con candidato" => SueltoAsync("otro@mensajeria.test", EstadoCorreoEntrante.SinAsociar, ClasificacionCorreo.AcuseRadicacion, enlace: "descargas.test", candidatos: (await LeerAsync(x.Carta)).Dps[0].Id),
            "parecía un acuse y no se leyó" => RecibidoAsync(x.Empresa, x.Carta, ClasificacionCorreo.AcuseRadicacion, null),
            "parecía un acuse y contesta" => RecibidoAsync(x.Empresa, x.Carta, ClasificacionCorreo.AcuseRadicacion, null, datos: Leido(TipoRespuestaLeida.Fondo)),
            "buzón con correos atrasados" => SueltoAsync("alguien@otraentidad.test", EstadoCorreoEntrante.Pendiente, hace: TimeSpan.FromMinutes(31)),
            "por registrar" => RecibidoAsync(x.Empresa, x.Carta, ClasificacionCorreo.RespuestaFondo, SentidoRespuestaOt.Favorable),
            "en estudio" => RecibidoAsync(x.Empresa, x.Carta, ClasificacionCorreo.EnEstudio, null),
            "no reconocido" => RecibidoAsync(x.Empresa, x.Carta, ClasificacionCorreo.Otro, null),
            "sin asociar, con candidato" => SueltoAsync("otro@mensajeria.test", EstadoCorreoEntrante.SinAsociar, ClasificacionCorreo.Otro, candidatos: (await LeerAsync(x.Carta)).Dps[0].Id),
            "sin asociar, no se pudo leer" => SueltoAsync("pqrs@movilidad.test", EstadoCorreoEntrante.SinAsociar),
            "acaba de llegar" => SueltoAsync("pqrs@movilidad.test", EstadoCorreoEntrante.Pendiente),
            "desde un dominio aprendido" => Api.EnDbAsync(async db =>
            {
                db.OrganismosTransitoDominio.Add(new OrganismoTransitoDominio { Id = Guid.CreateVersion7(), OrganismoTransitoId = Organismo, Dominio = dominio, CreadoEn = Api.Reloj.Ahora });
                await db.SaveChangesAsync(Ct);
                await SueltoAsync($"no-responder@{dominio}", EstadoCorreoEntrante.SinAsociar);
                return 0;
            }),
            "buzón sin leer hoy" => LeidoAsync(Api.Reloj.Ahora.AddDays(-1), null),
            "buzón leído a medias" => LeidoAsync(Api.Reloj.Ahora, "Algunas carpetas del buzón no se pudieron leer completas; se reintentará."),
            "organismo sin marca" => AdmiteAsync(false),
            "organismo por portal" => CanalAsync(CanalRadicacionDp.Portal),
            "contestan a la empresa" => CambiarCorreoDeRespuestaAsync(x),
            _ => Task.CompletedTask,
        });

        await CorrerAsync(x.Empresa);

        (await InsistenciasAsync(x.Empresa)).Should().BeEmpty();
        (await CorreosAsync(x.Empresa)).Should().Be(0);
        (await ResumenAsync(x.Empresa)).Should().Contain(x.Radicado).And.Contain(motivo).And.NotContain("secreto", "un correo sin asociar no es de ninguna empresa");
    }

    [Theory]
    [InlineData(EstadoComunicacion.Entregado)]
    [InlineData(EstadoComunicacion.Abierto)]
    public async Task SiElOrganismoAbrioLaCartaYNoContesto_TambienInsiste(EstadoComunicacion estado)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync($"ABRIO{(int)estado}");
        await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == x.Carta).ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, estado), Ct));

        await CorrerElAsync(Tercero, x.Empresa);

        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle();
    }

    [Theory]
    [InlineData("de otro remitente")]
    [InlineData("aviso del servidor de correo")]
    [InlineData("descartado")]
    [InlineData("acuse de radicación")]
    [InlineData("acuse de radicación sin PDF")]
    [InlineData("acuse de radicación sin asociar")]
    [InlineData("acuse de radicación sin asociar, con candidato")]
    [InlineData("acaba de llegar de otro remitente")]
    public async Task UnCorreoQueNoEsSuRespuesta_NoLaFrena(string caso)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync($"PASA{caso.Length}");
        await DiaAsync(Tercero);
        Task llega = caso switch
        {
            "de otro remitente" => SueltoAsync("alguien@otraentidad.test", EstadoCorreoEntrante.SinAsociar),
            "aviso del servidor de correo" => SueltoAsync("postmaster@movilidad.test", EstadoCorreoEntrante.SinAsociar, ClasificacionCorreo.AcuseEntrega),
            "descartado" => SueltoAsync("pqrs@movilidad.test", EstadoCorreoEntrante.Descartado),
            "acuse de radicación sin asociar" => SueltoAsync("pqrs@movilidad.test", EstadoCorreoEntrante.SinAsociar, ClasificacionCorreo.AcuseRadicacion),
            "acuse de radicación sin asociar, con candidato" => SueltoAsync("pqrs@movilidad.test", EstadoCorreoEntrante.SinAsociar, ClasificacionCorreo.AcuseRadicacion, candidatos: (await LeerAsync(x.Carta)).Dps[0].Id),
            "acaba de llegar de otro remitente" => SueltoAsync("alguien@otraentidad.test", EstadoCorreoEntrante.Pendiente, hace: TimeSpan.FromMinutes(5)),
            "acuse de radicación sin PDF" => RecibidoAsync(x.Empresa, x.Carta, ClasificacionCorreo.AcuseRadicacion, null, conPdf: false),
            _ => RecibidoAsync(x.Empresa, x.Carta, ClasificacionCorreo.AcuseRadicacion, null, datos: Leido(TipoRespuestaLeida.AcuseRadicacion)),
        };
        await llega;

        await CorrerAsync(x.Empresa);

        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle();
    }

    [Theory]
    [InlineData("contestada")]
    [InlineData("pagados")]
    [InlineData("pagados y con un correo por leer")]
    [InlineData("inactivos")]
    [InlineData("ya insistió una persona")]
    [InlineData("una persona descartó la suya")]
    [InlineData("anterior a las cartas")]
    public async Task SiYaNoHayQueInsistirOAlguienSeEncargo_NoSaleNiAvisa(string caso)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync($"NADA{caso.Length}{caso[0]}");
        await DiaAsync(new DateOnly(2026, 11, 4));
        var deUnaPersona = caso is "ya insistió una persona" or "una persona descartó la suya" ? 1 : 0;
        if (caso == "contestada")
            await ResponderAsync(x.Empresa, x.Carta, [(x.Ids[0], "Favorable"), (x.Ids[1], "Desfavorable")]);
        if (caso == "pagados y con un correo por leer")
            await RecibidoAsync(x.Empresa, x.Carta, ClasificacionCorreo.Otro, null, conPdf: false);
        if (caso.StartsWith("pagados", StringComparison.Ordinal))
            await Api.EnDbAsync(db => db.Comparendos.Where(c => x.Ids.Contains(c.Id)).ExecuteUpdateAsync(u => u.SetProperty(c => c.Pagado, true), Ct));
        if (caso == "inactivos")
        {
            foreach (var id in x.Ids)
                await InactivarAsync(x.Empresa, id);
        }

        if (caso == "anterior a las cartas")
            await Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == x.Carta).ExecuteUpdateAsync(u => u.SetProperty(c => c.DatosDocumento, (string?)null), Ct));
        if (deUnaPersona == 1)
        {
            if (caso == "una persona descartó la suya")
                Api.Fallan[Buzon] = "ERROR";
            (await x.Cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{x.Carta}/insistencias", new { claveSolicitud = Guid.NewGuid() }, Ct)).EnsureSuccessStatusCode();
            await ProcesarAsync();
            Api.Fallan.Clear();
            if (caso == "una persona descartó la suya")
                (await x.Cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{x.Carta}/insistencias/{(await InsistenciaAsync(x.Carta)).Id}/descartar", new { motivo = "Ya no va" }, Ct)).EnsureSuccessStatusCode();
        }

        await CorrerElAsync(Tercero, x.Empresa);

        (await InsistenciasAsync(x.Empresa)).Select(i => i.EnvioAutomatico).Should().Equal(Enumerable.Repeat(false, deUnaPersona));
        (await ResumenesAsync(x.Empresa)).Should().Be(0);
    }

    // ── Si algo falla ──

    [Fact]
    public async Task SiSeCaeAlArmarla_AlOtroDiaSeReintentaLaMisma()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("REINTENTO");
        Api.AlArmarTodas = _ => throw new InvalidOperationException("detalle técnico");
        await CorrerElAsync(Tercero, x.Empresa);
        var fallida = (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Subject;
        fallida.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        (await ResumenAsync(x.Empresa)).Should().Contain(x.Radicado).And.NotContain("detalle técnico");

        Api.AlArmarTodas = null;
        await CorrerElAsync(Siguiente, x.Empresa);

        var i = (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Subject;
        (i.Id, i.Radicado, i.Estado, i.FechaRadicacion).Should().Be((fallida.Id, fallida.Radicado, EstadoCartaDp.Enviada, Siguiente));
        (await CorreosAsync(x.Empresa)).Should().Be(1);
    }

    [Fact]
    public async Task SiSeCaeYLuegoElOrganismoEscribe_ElReintentoTambienSeFrena()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("REFRENO");
        Api.AlArmarTodas = _ => throw new InvalidOperationException("se cayó");
        await CorrerElAsync(Tercero, x.Empresa);
        Api.AlArmarTodas = null;
        await DiaAsync(Siguiente);
        await RecibidoAsync(x.Empresa, x.Carta, ClasificacionCorreo.EnEstudio, null);

        await CorrerAsync(x.Empresa);

        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Which.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        (await CorreosAsync(x.Empresa)).Should().Be(0);
        (await ResumenAsync(x.Empresa)).Should().Contain("en estudio o que amplió el plazo");
    }

    [Fact]
    public async Task LaQueAlcanzoATenerCorreo_NoSeReintentaSola()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("CONCORREO");
        Api.Fallan[Buzon] = "ERROR";
        await CorrerElAsync(Tercero, x.Empresa);
        Api.Fallan.Clear();
        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Which.Estado.Should().Be(EstadoCartaDp.EnvioFallido);

        await CorrerElAsync(Siguiente, x.Empresa);

        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Which.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        (await CorreosAsync(x.Empresa)).Should().Be(1);
        (await ResumenAsync(x.Empresa)).Should().Contain(x.Radicado).And.Contain("La insistencia no salió");
    }

    [Theory]
    [InlineData(ClasificacionCorreo.EnEstudio, "en estudio o que amplió el plazo")]
    [InlineData(ClasificacionCorreo.RespuestaFondo, "nadie la ha registrado")]
    public async Task SiElOrganismoEscribeMientrasSeArma_NoSale(ClasificacionCorreo clasificacion, string motivo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync($"JUSTO{clasificacion}"[..9]);
        Api.AlArmarTodas = _ => RecibidoAsync(x.Empresa, x.Carta, clasificacion, null);

        await CorrerElAsync(Tercero, x.Empresa);

        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Which.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        (await CorreosAsync(x.Empresa)).Should().Be(0);
        (await ResumenAsync(x.Empresa)).Should().Contain(motivo);
    }

    [Fact]
    public async Task LasQueFallanSiempre_NoDetienenALasNuevas_YElResumenDiceCualesQuedaron()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, _, cartas) = await VariasAsync("SIEMPRE", EnvioAutomaticoDp.MaxErroresConsecutivos + 2);
        Api.AlArmarTodas = _ => throw new InvalidOperationException("detalle técnico");
        await CorrerElAsync(Tercero, empresa);
        var malas = await InsistenciasAsync(empresa);
        malas.Select(i => i.CartaId).Should().Equal(cartas.Take(EnvioAutomaticoDp.MaxErroresConsecutivos).Select(c => c.Id), "a las cinco seguidas se detiene");
        (await ResumenAsync(empresa)).Should().ContainAll(cartas.Select(c => c.Radicado)).And.Contain("se detuvo por errores").And.Contain("Quedó para la siguiente corrida");

        var suyos = malas.Select(i => i.Radicado).ToHashSet();
        Api.AlArmarTodas = s => suyos.Contains(s.Radicado) ? throw new InvalidOperationException("detalle técnico") : Task.CompletedTask;
        await CorrerElAsync(Siguiente, empresa);

        (await InsistenciasAsync(empresa)).Where(i => i.Estado == EstadoCartaDp.Enviada).Select(i => i.CartaId).Should().Equal(cartas.TakeLast(2).Select(c => c.Id));
        (await ResumenAsync(empresa)).Should().NotContain("detalle técnico").And.NotContain("se detuvo por errores");
    }

    [Fact]
    public async Task LosErroresDeLosReintentos_NoSeSumanALosDeLasNuevas()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        const int Fallidas = EnvioAutomaticoDp.MaxErroresConsecutivos - 1;
        var (empresa, _, cartas) = await VariasAsync("SUMA", Fallidas + 2);
        await ConfigurarAsync(empresa, new { topeDiario = Fallidas });
        Api.AlArmarTodas = _ => throw new InvalidOperationException("se cayó");
        await CorrerElAsync(Tercero, empresa);
        await ConfigurarAsync(empresa, new { topeDiario = 50 });
        var van = 0;
        Api.AlArmarTodas = _ => ++van <= Fallidas + 1 ? throw new InvalidOperationException("se cayó") : Task.CompletedTask;

        await CorrerElAsync(Siguiente, empresa);

        (await InsistenciasAsync(empresa)).Where(i => i.Estado == EstadoCartaDp.Enviada).Select(i => i.CartaId).Should().Equal(cartas[^1].Id);
    }

    [Fact]
    public async Task SiUnaCartaVencidaNoSePuedeRevisar_SalenLasDemas()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, _, cartas) = await VariasAsync("DANADA", 2);
        await Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == cartas[0].Id).ExecuteUpdateAsync(u => u.SetProperty(c => c.PeticionarioSnapshot, "[]"), Ct));

        await CorrerElAsync(Tercero, empresa);

        (await InsistenciasAsync(empresa)).Should().ContainSingle().Which.CartaId.Should().Be(cartas[1].Id);
        (await ResumenAsync(empresa)).Should().Contain(cartas[0].Radicado).And.Contain("Ocurrió un error al insistir").And.NotContain(cartas[1].Radicado);
    }

    [Fact]
    public async Task SiLaInsistenciaSeCaeEntera_IgualSalenLasCartasNuevasYElResumen()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("ENTERA");
        Api.AlArmarTodas = _ => throw new InvalidOperationException("se cayó");
        await CorrerElAsync(Tercero, x.Empresa);
        Api.AlArmarTodas = null;
        await PendienteAsync(x.Empresa, "ENTERANUEVO");
        await ConfigurarAsync(x.Empresa, new { activo = true });

        await using (await SinPoderTocarAsync((await InsistenciasAsync(x.Empresa)).Single().Id))
            await CorrerElAsync(Siguiente, x.Empresa);

        (await AutomaticasAsync(x.Empresa)).Should().Be(1);
        (await ResumenAsync(x.Empresa)).Should().Contain("La insistencia automática se detuvo por errores");
    }

    [Fact]
    public async Task SiUnaPersonaInsisteMientrasCorre_NoSaleOtraPorLosDemas()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, cartas) = await VariasAsync("PERSONA", 2, porCarta: 2);
        // Mientras se arma la de la primera, alguien insiste por un solo comparendo de la segunda.
        Api.AlArmarTodas = async _ =>
        {
            Api.AlArmarTodas = null;
            (await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{cartas[1].Id}/insistencias", new { claveSolicitud = Guid.NewGuid(), comparendoIds = new[] { cartas[1].Ids[0] } }, Ct)).EnsureSuccessStatusCode();
            await ProcesarAsync();
        };

        await CorrerElAsync(Tercero, empresa);

        (await InsistenciasAsync(empresa)).Select(i => (i.CartaId, i.EnvioAutomatico, i.Total)).Should().BeEquivalentTo([(cartas[0].Id, true, 2), (cartas[1].Id, false, 1)]);
    }

    [Fact]
    public async Task SiSeInterrumpe_LaColaNoLaEnvia_YLaSiguienteCorridaVuelveAMirarTodo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("CORTADA");
        Api.AlArmarTodas = _ => throw new InvalidOperationException("se cayó");
        await CorrerElAsync(Tercero, x.Empresa);
        Api.AlArmarTodas = null;
        // Como queda si la API se apaga mientras la arma.
        await Api.EnDbAsync(db => db.CartaDpInsistencias.Where(i => i.TenantId == x.Empresa).ExecuteUpdateAsync(u => u.SetProperty(i => i.Estado, EstadoCartaDp.EnPreparacion).SetProperty(i => i.TomadaEn, Api.Reloj.Ahora.AddHours(-1)), Ct));

        await ProcesarAsync();

        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Which.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.EnvioFallido, EnvioAutomatico = true });
        (await CorreosAsync(x.Empresa)).Should().Be(0, "nadie volvió a mirar si contestaron");
        await CorrerElAsync(Siguiente, x.Empresa);
        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Which.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    [Fact]
    public async Task LaQueReintentaUnaPersona_YaEsSuya_YNoLaFrenaLoQueElSistemaNoDecide()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("SUYAYA");
        Api.AlArmarTodas = _ => throw new InvalidOperationException("se cayó");
        await CorrerElAsync(Tercero, x.Empresa);
        Api.AlArmarTodas = null;
        await SueltoAsync("pqrs@movilidad.test", EstadoCorreoEntrante.SinAsociar);

        (await x.Cliente.PostAsync($"{Raiz}/cartas-dp/{x.Carta}/insistencias/{(await InsistenciaAsync(x.Carta)).Id}/reintentar", null, Ct)).EnsureSuccessStatusCode();
        await ProcesarAsync();

        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Which.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, EnvioAutomatico = false });
    }

    [Fact]
    public async Task LosReintentosCuentanEnElTope_YApagarlaTambienLosDetiene()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, _, cartas) = await VariasAsync("CUPO", 4);
        Api.AlArmarTodas = _ => throw new InvalidOperationException("se cayó");
        await ConfigurarAsync(empresa, new { topeDiario = 3 });
        await CorrerElAsync(Tercero, empresa);
        (await InsistenciasAsync(empresa)).Should().HaveCount(3);
        Api.AlArmarTodas = null;

        // Hay cupo para dos: salen dos de las que fallaron, y la que falta y la nueva esperan.
        await ConfigurarAsync(empresa, new { topeDiario = 2 });
        await CorrerElAsync(Siguiente, empresa);
        (await ResumenAsync(empresa)).Should().Contain("</b> carta: Quedó para la siguiente corrida: se llegó al tope de hoy");
        await CorrerAsync(empresa);
        (await InsistenciasAsync(empresa)).Select(i => i.Estado).Should().BeEquivalentTo([EstadoCartaDp.Enviada, EstadoCartaDp.Enviada, EstadoCartaDp.EnvioFallido]);

        await ConfigurarAsync(empresa, new { topeDiario = 50 });
        await DiaAsync(Siguiente.AddDays(1));
        Api.AlArmarTodas = _ => ConfigurarAsync(empresa, new { insistenciaActiva = false });
        await CorrerAsync(empresa);
        (await InsistenciasAsync(empresa)).Should().HaveCount(3, "la que ya iba termina; la nueva no sale").And.OnlyContain(i => i.Estado == EstadoCartaDp.Enviada);
        (await InsistenciasAsync(empresa)).Should().NotContain(i => i.CartaId == cartas[3].Id);
    }

    [Fact]
    public async Task ApagadaMientrasReintenta_NoReintentaLasDemas()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, _, _) = await VariasAsync("APAGAREINTENTO", 2);
        Api.AlArmarTodas = _ => throw new InvalidOperationException("se cayó");
        await CorrerElAsync(Tercero, empresa);
        await DiaAsync(Siguiente);
        Api.AlArmarTodas = _ => ConfigurarAsync(empresa, new { insistenciaActiva = false });

        await CorrerAsync(empresa);

        (await InsistenciasAsync(empresa)).Select(i => i.Estado).Should().BeEquivalentTo([EstadoCartaDp.Enviada, EstadoCartaDp.EnvioFallido]);
    }

    [Fact]
    public async Task SiElCorreoQuedoEnCola_NoDiceQueFallo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("ENCOLA");
        await DiaAsync(Tercero);
        Api.AlEnviar = () => Api.Corte.Siempre = true;
        await CorrerAsync(x.Empresa);
        (Api.AlEnviar, Api.Corte.Siempre) = (null, false);

        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Which.Estado.Should().Be(EstadoCartaDp.Enviando);
        (await ResumenesAsync(x.Empresa)).Should().Be(0, "el correo salió: solo falta anotarlo");
    }

    [Fact]
    public async Task SiElOrganismoEscribeAntesDeQueSalgaElCorreo_NoSale_YUnaPersonaPuedeMandarloIgual()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var x = await EnviadaAsync("ANTESDE");
        await DiaAsync(Tercero);
        Api.Fallan[Buzon] = "PROVEEDOR_NO_DISPONIBLE";
        await CorrerAsync(x.Empresa);
        Api.Fallan.Clear();
        var correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(c => c.TenantId == x.Empresa && c.Tipo == TipoComunicacion.InsistenciaDpOt).Select(c => new { c.Id, c.Estado }).SingleAsync(Ct));
        correo.Estado.Should().Be(EstadoComunicacion.Pendiente, "se reintenta solo en unos minutos");
        await SueltoAsync("pqrs@movilidad.test", EstadoCorreoEntrante.SinAsociar);
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(2);

        await using (var scope = Api.App.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<DespachadorCorreos>().DespacharAsync(correo.Id, Ct)).Should().Be(EstadoComunicacion.Fallido);
        (await Api.EnDbAsync(db => db.Comunicaciones.Where(c => c.Id == correo.Id).Select(c => c.MotivoFallo).SingleAsync(Ct))).Should().Contain("todavía no está asociado");
        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Which.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        var radicado = (await InsistenciaAsync(x.Carta)).Radicado;
        Api.Enviados.Should().NotContain(c => c.Asunto == $"Insistencia {radicado}");

        (await Mensajes(x.Empresa).PostAsync($"{Raiz}/mensajes/{correo.Id}/reintentar", null, Ct)).EnsureSuccessStatusCode();
        (await InsistenciasAsync(x.Empresa)).Should().ContainSingle().Which.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, EnvioAutomatico = false });
    }

    // ── Ayudas ──

    /// <summary>La base rechaza cualquier cambio en esa insistencia, hasta que se suelte lo que devuelve.</summary>
    private async Task<IAsyncDisposable> SinPoderTocarAsync(Guid insistencia)
    {
        const string Quitar = "DROP TRIGGER IF EXISTS prueba_no_toca ON comparendos.carta_dp_insistencia; DROP FUNCTION IF EXISTS comparendos.prueba_no_toca();";
        await SqlAsync($"""
            {Quitar}
            CREATE FUNCTION comparendos.prueba_no_toca() RETURNS trigger LANGUAGE plpgsql AS $f$ BEGIN RAISE EXCEPTION 'Falla de prueba.'; END $f$;
            CREATE TRIGGER prueba_no_toca BEFORE UPDATE ON comparendos.carta_dp_insistencia FOR EACH ROW WHEN (NEW.id = '{insistencia}') EXECUTE FUNCTION comparendos.prueba_no_toca();
            """);
        return new AlSoltar(() => SqlAsync(Quitar));
    }

    private Task<int> SqlAsync(string sql) => Api.EnDbAsync(db => db.Database.ExecuteSqlRawAsync(sql, Ct));

    private sealed class AlSoltar(Func<Task> algo) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await algo();
    }

    /// <summary>El organismo contestó toda la carta en un correo, y la gestora registró la respuesta de un solo comparendo.</summary>
    private async Task ContestaronTodoYSeRegistroUnoAsync(Lista x)
    {
        var pdf = await RecibidoAsync(x.Empresa, x.Carta, ClasificacionCorreo.RespuestaFondo, null);
        await ResponderAsync(x.Empresa, x.Carta, [(x.Ids[0], "Desfavorable")], archivo: pdf, fecha: Tercero);
    }

    private Task<int> AutomaticasAsync(Guid empresa) => Api.EnDbAsync(db => db.CartasDp.CountAsync(c => c.TenantId == empresa && c.EnvioAutomatico, Ct));

    /// <summary>Un comparendo sin derecho de petición, por el que el envío automático armaría una carta.</summary>
    private Task<Dictionary<string, Guid>> PendienteAsync(Guid empresa, string prefijo) =>
        IngresarAsync(Api, empresa, [Item($"{prefijo}-1", fotomulta: false) with { FechaImposicion = new DateOnly(2025, 6, 1), FechaNotificacion = new DateOnly(2025, 6, 5) }]);

    /// <summary>La carta le dijo al organismo que contestara a un correo de la empresa.</summary>
    private Task<int> CambiarCorreoDeRespuestaAsync(Lista x) => Api.EnDbAsync(async db =>
    {
        var carta = await db.CartasDp.SingleAsync(c => c.Id == x.Carta, Ct);
        carta.PeticionarioSnapshot = DatosCongelados.AJson(DatosCongelados.Leer<PeticionarioCongelado>(carta.PeticionarioSnapshot) with { CorreoRespuesta = "juridica@gestora.test" });
        return await db.SaveChangesAsync(Ct);
    });
}
