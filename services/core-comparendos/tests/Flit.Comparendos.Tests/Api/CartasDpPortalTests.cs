using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Api.Semillas;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0, pieza S1.3: radicar por fuera de FLIT, descartar lo que no llegó y por dónde recibe cada organismo.</summary>
public sealed class CartasDpPortalTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    private const string Organismo = "aaaaaaaa-0001-4000-8000-000000000001";

    // ── Radicar ──

    [Theory]
    [InlineData("Portal", "en el portal del organismo")]
    [InlineData("Presencial", "en la ventanilla del organismo")]
    [InlineData("CorreoCertificado", "por correo certificado")]
    public async Task AlRadicarla_QuedaEnviadaConLaFechaRadicada_YElPlazoCorreDesdeEsaFecha(string medio, string porDonde)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await PorRadicarAsync($"RAD{medio}", 2);
        (await LeerAsync(id)).Comparendos.Should().OnlyContain(c => !c.TieneDp, "el organismo todavía no la tiene: las alertas siguen");
        Api.Reloj.Hoy(new DateOnly(2026, 10, 14));

        var r = await RadicarAsync(cliente, id, radicado: " 2026-4455 ", medio: medio);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        var ficha = await JsonAsync(r);
        ficha.GetProperty("carta").GetProperty("estado").GetString().Should().Be("Enviada");
        ficha.GetProperty("radicadoOrganismo").GetString().Should().Be("2026-4455");
        var (carta, dps, comparendos) = await LeerAsync(id);
        carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, Canal = Enum.Parse<CanalRadicacionDp>(medio), RadicadoOrganismo = "2026-4455", FechaRadicacion = Hoy, FechaLimiteRespuestaOt = new DateOnly(2026, 11, 3) });
        carta.RadicadaPor.Should().NotBeNull();
        dps.Should().HaveCount(2).And.OnlyContain(d => d.Estado == EstadoDp.Enviado && d.RadicadoOrganismo == "2026-4455" && d.FechaRadicacion == Hoy && d.FechaLimiteRespuestaOt == new DateOnly(2026, 11, 3));
        comparendos.Should().OnlyContain(c => c.TieneDp && c.EstadoGestion == EstadoGestion.DpEnviado);
        (await EventosAsync(ids, TipoEventoTimeline.DpRadicado)).Should().HaveCount(2).And.OnlyContain(d => d.Contains(porDonde) && d.Contains("2026-10-09") && d.Contains("2026-4455"));
        var soporte = await Api.EnDbAsync(db => db.Archivos.SingleAsync(a => a.Id == carta.SoporteRadicacionArchivoId, Ct));
        soporte.Should().BeEquivalentTo(new { TenantId = (Guid?)empresa, ContentType = "application/pdf" });
        Api.Enviados.Should().NotContain(c => c.Asunto.Contains(carta.Radicado), "por aquí FLIT no manda ningún correo");
    }

    [Theory]
    [InlineData("fecha", "2026-10-10", "FECHA_INVALIDA")] // mañana
    [InlineData("fecha", "2026-10-08", "FECHA_INVALIDA")] // antes de armarla
    [InlineData("fecha", "09/10/2026", "FECHA_INVALIDA")]
    [InlineData("medio", "Correo", "MEDIO_INVALIDO")]
    [InlineData("medio", "1", "MEDIO_INVALIDO")]
    [InlineData("radicado", "  ", "RADICADO_ORGANISMO_REQUERIDO")]
    [InlineData("radicado", "1234567890123456789012345678901234567890123456789012345678901", "RADICADO_ORGANISMO_REQUERIDO")]
    [InlineData("soporte", null, "SOPORTE_REQUERIDO")]
    [InlineData("soporte", "constancia.exe", "ARCHIVO_TIPO_INVALIDO")]
    public async Task Radicar_ExigeLosCuatroDatos_YSiFallaNoCambiaNada(string campo, string? valor, string codigo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _, _) = await PorRadicarAsync("DATOS", 1);

        var r = await RadicarAsync(cliente, id,
            campo == "fecha" ? valor! : "2026-10-09", campo == "radicado" ? valor! : "1", campo == "medio" ? valor! : "Portal", campo == "soporte" ? valor : "constancia.pdf");

        r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await CodigoAsync(r)).Should().Be(codigo);
        (await LeerAsync(id)).Carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.PorRadicar, RadicadoOrganismo = (string?)null });
    }

    [Fact]
    public async Task RadicarDosVecesALaVez_SoloUnaCuenta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, _) = await PorRadicarAsync("DOSVECES", 1);

        var r = await Task.WhenAll(RadicarAsync(cliente, id, radicado: "A"), RadicarAsync(cliente, id, radicado: "B"));

        r.Select(x => x.StatusCode).Should().BeEquivalentTo([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        (await EventosAsync(ids, TipoEventoTimeline.DpRadicado)).Should().ContainSingle();
        (await CodigoAsync(await RadicarAsync(cliente, id))).Should().Be("CARTA_NO_RADICABLE");
    }

    [Fact]
    public async Task UnaRadicacionMalRegistrada_SeAnula_YSeRegistraLaBuena()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids, empresa) = await PorRadicarAsync("EQUIVOCADA", 2);
        var pdf = (await LeerAsync(id)).Carta.DocumentoArchivoId;
        (await RadicarAsync(cliente, id, radicado: "DE-OTRA")).EnsureSuccessStatusCode();
        // Uno dejó de aparecer mientras se creía radicada: no fue por esta carta.
        await Api.EnDbAsync(async db =>
        {
            var dp = await db.DerechosPeticion.SingleAsync(d => d.ComparendoId == ids[0], Ct);
            (dp.RespuestaSentido, dp.RespuestaOrigen, dp.RespuestaRegistradaEn) = (SentidoRespuestaOt.FavorablePorConfirmar, OrigenRespuestaOt.AutomaticaDesaparicion, Api.Reloj.Ahora);
            return await db.SaveChangesAsync(Ct);
        });
        await RecibidoAsync(id, ids[1], porLaCarta: true, ClasificacionCorreo.AcuseEntrega, "Entregado: derecho de petición"); // tampoco prueba que la recibió el organismo
        (await FichaAsync(cliente, id)).GetProperty("puedeAnularRadicacion").GetBoolean().Should().BeTrue();

        var r = await AnularAsync(cliente, id, " Era de otra carta ");

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        (await JsonAsync(r)).GetProperty("puedeAnularRadicacion").GetBoolean().Should().BeFalse();
        var (carta, dps, comparendos) = await LeerAsync(id);
        carta.Should().BeEquivalentTo(new
        {
            Estado = EstadoCartaDp.PorRadicar, RadicadoOrganismo = (string?)null, SoporteRadicacionArchivoId = (Guid?)null, RadicadaPor = (Guid?)null, EnviadaEn = (DateTimeOffset?)null, FechaRadicacion = (DateOnly?)null,
            FechaLimiteRespuestaOt = (DateOnly?)null, DocumentoArchivoId = pdf,
        });
        dps.Should().HaveCount(2).And.OnlyContain(d => d.Estado == EstadoDp.PorRadicar && d.RadicadoOrganismo == null && d.FechaRadicacion == null && d.FechaLimiteRespuestaOt == null && d.RespuestaSentido == null);
        comparendos.Should().OnlyContain(c => !c.TieneDp && c.EstadoGestion == EstadoGestion.SinGestion);
        (await EventosAsync(ids, TipoEventoTimeline.DpPorRadicar)).Should().Contain(d => d.Contains("Se anuló la radicación DE-OTRA") && d.Contains("Era de otra carta"));
        (await Api.EnDbAsync(db => db.AuditoriasConfiguracion.AnyAsync(a => a.TenantId == empresa && a.EntidadId == id.ToString() && a.Accion == "ANULAR_RADICACION", Ct))).Should().BeTrue();

        (await RadicarAsync(cliente, id, radicado: "LA-BUENA")).EnsureSuccessStatusCode();
        (await LeerAsync(id)).Carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, RadicadoOrganismo = "LA-BUENA", FechaLimiteRespuestaOt = new DateOnly(2026, 11, 3) });
    }

    [Theory]
    [InlineData("sin motivo", "MOTIVO_REQUERIDO")]
    [InlineData("por radicar", "RADICACION_NO_ANULABLE")]
    [InlineData("por correo", "RADICACION_NO_ANULABLE")]
    [InlineData("con respuesta", "CARTA_CON_RESPUESTA")]
    [InlineData("confirmado", "CARTA_CON_RESPUESTA")]
    [InlineData("con correo del organismo", "CARTA_CON_RESPUESTA")]
    [InlineData("con correo de un comparendo", "CARTA_CON_RESPUESTA")]
    [InlineData("con insistencia", "CARTA_CON_INSISTENCIA")]
    [InlineData("de otra empresa", "NO_ENCONTRADO")]
    public async Task NoSeAnulaLaRadicacion_SiYaSirvioDeBaseParaAlgo(string caso, string codigo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        Guid id;
        HttpClient cliente;
        Guid[] ids;
        if (caso == "por correo")
        {
            (_, cliente, ids) = await ListaAsync("ANULA-CORREO", 1);
            (id, _) = await CrearAsync(cliente, ids);
            await ProcesarAsync();
        }
        else
        {
            (id, cliente, ids, _) = await PorRadicarAsync($"ANULA-{codigo[..6]}{caso.Length}", 1);
            if (caso != "por radicar")
                (await RadicarAsync(cliente, id)).EnsureSuccessStatusCode();
        }

        var antes = await LeerAsync(id);
        await Api.EnDbAsync(async db =>
        {
            if (caso == "con respuesta")
                await db.DerechosPeticion.Where(d => d.CartaId == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.RespuestaSentido, SentidoRespuestaOt.SinFondo).SetProperty(d => d.RespuestaOrigen, OrigenRespuestaOt.Operador), Ct);
            if (caso == "confirmado")
                await db.DerechosPeticion.Where(d => d.CartaId == id).ExecuteUpdateAsync(u => u.SetProperty(d => d.RespuestaSentido, SentidoRespuestaOt.Favorable).SetProperty(d => d.RespuestaOrigen, OrigenRespuestaOt.AutomaticaDesaparicion)
                    .SetProperty(d => d.ConfirmadaEn, Api.Reloj.Ahora).SetProperty(d => d.ConfirmacionMotivo, "Ya no aparece"), Ct);
            if (caso == "con insistencia")
                db.CartaDpInsistencias.Add(new CartaDpInsistencia { Id = Guid.CreateVersion7(), TenantId = antes.Carta.TenantId, CartaId = id, Numero = 1, Radicado = $"IDP-{Guid.NewGuid():N}"[..30], Estado = EstadoCartaDp.EnvioFallido, Total = 1, CreadoEn = Api.Reloj.Ahora });
            return await db.SaveChangesAsync(Ct);
        });
        if (caso.StartsWith("con correo", StringComparison.Ordinal))
            await RecibidoAsync(id, ids[0], porLaCarta: caso == "con correo del organismo", ClasificacionCorreo.Otro, "Respuesta");
        var renglones = (await LeerAsync(id)).Dps;
        if (caso == "de otra empresa")
            cliente = Api.Cliente(new UsuarioDePrueba(await ComparendosDePrueba.EmpresaAsync(Api, dp: true), Operador));
        else
            (await FichaAsync(cliente, id)).GetProperty("puedeAnularRadicacion").GetBoolean().Should().Be(caso == "sin motivo", "la ficha solo ofrece lo que va a funcionar");

        var r = await AnularAsync(cliente, id, caso == "sin motivo" ? "  " : "Me equivoqué");

        (await CodigoAsync(r)).Should().Be(codigo);
        if (caso == "confirmado")
            (await r.Content.ReadAsStringAsync(Ct)).Should().Contain("Anula primero la confirmaci");
        var (carta, dps, _) = await LeerAsync(id);
        carta.Should().BeEquivalentTo(antes.Carta);
        dps.Should().BeEquivalentTo(renglones, "ni el sentido ni quién lo confirmó se pierden");
    }

    [Fact]
    public async Task UnaCartaFallidaPorCorreo_NoSeRadicaAMano()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _) = await FallidaAsync("FALLOCORREO", 1);

        (await CodigoAsync(await RadicarAsync(cliente, id))).Should().Be("CARTA_NO_RADICABLE");
    }

    [Fact]
    public async Task UnaCartaAnterior_SiElOrganismoYaNoRecibePorCorreo_QuedaPorRadicarConSuMismoPdf()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("ANTERIOR", 1, viejos: true);
        var id = await AnteriorFallidaAsync(empresa, cliente, ids[0]);
        var antes = (await LeerAsync(id)).Carta;
        await CanalAsync(CanalRadicacionDp.Portal);
        Task PagadoAsync(bool pagado) => Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.Pagado, pagado), Ct));
        await PagadoAsync(true);
        (await CodigoAsync(await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct))).Should().Be("COMPARENDO_PAGADO");
        await PagadoAsync(false);

        var r = await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        await Api.App.Services.GetRequiredService<DespachadorCorreos>().DespacharPendientesAsync(Ct);

        var (carta, dps, comparendos) = await LeerAsync(id);
        carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.PorRadicar, Canal = CanalRadicacionDp.Portal, antes.Radicado, antes.DocumentoArchivoId, MotivoFallo = (string?)null });
        dps.Should().ContainSingle().Which.Estado.Should().Be(EstadoDp.PorRadicar);
        comparendos.Should().OnlyContain(c => !c.TieneDp);
        Api.Enviados.Should().NotContain(c => c.Asunto.Contains(carta.Radicado));
    }

    // ── Descartar ──

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Descartar_SueltaLosComparendos_YLaFichaSigueAbriendo(bool porCorreo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids) = porCorreo ? await FallidaAsync("DESCARTAC", 2) : Sin(await PorRadicarAsync("DESCARTAP", 2));
        var valor = (await LeerAsync(id)).Carta.ValorTotal;

        var r = await DescartarAsync(cliente, id, "  La dirección estaba mal  ");

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        var ficha = await JsonAsync(await cliente.GetAsync($"{Raiz}/cartas-dp/{id}", Ct));
        var fila = ficha.GetProperty("carta");
        fila.GetProperty("estado").GetString().Should().Be("Descartada");
        fila.GetProperty("total").GetInt32().Should().Be(2);
        fila.GetProperty("valorTotal").GetDecimal().Should().Be(valor!.Value);
        ficha.GetProperty("comparendos").GetArrayLength().Should().Be(0);
        ficha.GetProperty("motivoFallo").GetString().Should().Be("La dirección estaba mal");
        ficha.GetProperty("reintentable").GetBoolean().Should().BeFalse();
        if (!porCorreo)
            (await cliente.GetAsync($"{Raiz}/cartas-dp/{id}/documento.pdf", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await Api.EnDbAsync(db => db.DerechosPeticion.CountAsync(d => ids.Contains(d.ComparendoId), Ct))).Should().Be(0);
        (await Api.EnDbAsync(db => db.Comparendos.Where(c => ids.Contains(c.Id)).ToListAsync(Ct))).Should().OnlyContain(c => !c.TieneDp && c.EstadoGestion == EstadoGestion.SinGestion);
        (await EventosAsync(ids, TipoEventoTimeline.DpDescartado)).Should().HaveCount(2).And.OnlyContain(d => d.Contains("La dirección estaba mal."));
        var auditoria = await Api.EnDbAsync(db => db.AuditoriasConfiguracion.SingleAsync(a => a.Entidad == "carta_dp" && a.EntidadId == id.ToString(), Ct));
        auditoria.Accion.Should().Be("DESCARTAR");
        auditoria.Cambios.Should().Contain("-1").And.Contain("-2", "después ya no se sabe qué comparendos llevaba");

        // Quedan libres de verdad: caben en otra carta.
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"));
        var (otra, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        (await LeerAsync(otra)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
    }

    [Fact]
    public async Task UnaCartaQueYaHabiaCambiadoLaGestion_AlDescartarlaLaDevuelve()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids) = await FallidaAsync("REBOTADA", 1);
        // Como queda si el correo salió y rebotó después.
        await Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.EstadoGestion, EstadoGestion.DpEnviado), Ct));

        (await DescartarAsync(cliente, id)).EnsureSuccessStatusCode();

        (await Api.EnDbAsync(db => db.Comparendos.SingleAsync(c => c.Id == ids[0], Ct))).Should().BeEquivalentTo(new { TieneDp = false, EstadoGestion = EstadoGestion.SinGestion });
    }

    [Theory]
    [InlineData(EstadoCartaDp.EnPreparacion)]
    [InlineData(EstadoCartaDp.Enviando)]
    [InlineData(EstadoCartaDp.Enviada)]
    [InlineData(EstadoCartaDp.Descartada)]
    public async Task NoSeDescarta_LoQueElOrganismoTieneOPuedeTener(EstadoCartaDp estado)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids) = await FallidaAsync($"NO{estado}", 1);
        await Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, estado).SetProperty(c => c.TomadaEn, Api.Reloj.Ahora), Ct));

        var r = await DescartarAsync(cliente, id);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodigoAsync(r)).Should().Be("CARTA_NO_DESCARTABLE");
        (await Api.EnDbAsync(db => db.DerechosPeticion.CountAsync(d => ids.Contains(d.ComparendoId), Ct))).Should().Be(1);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("LARGO")]
    public async Task Descartar_ExigeElMotivo(string? motivo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _) = await FallidaAsync("SINMOTIVO", 1);

        var r = await DescartarAsync(cliente, id, motivo == "LARGO" ? new string('x', RadicacionCartas.MaximoMotivo + 1) : motivo);

        r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await CodigoAsync(r)).Should().Be("MOTIVO_REQUERIDO");
    }

    [Fact]
    public async Task ConUnCorreoEnCola_NoSeDescarta_YDescartadaYaNoSaleDesdeElCentroDeMensajes()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, _) = await FallidaAsync("ENCOLA", 1);
        var empresa = (await LeerAsync(id)).Carta.TenantId;
        var correo = await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.CartaId == id).Select(m => m.Id).SingleAsync(Ct));
        Task PonerAsync(EstadoComunicacion estado) => Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.Id == correo).ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, estado), Ct));

        await PonerAsync(EstadoComunicacion.Pendiente);
        (await CodigoAsync(await DescartarAsync(cliente, id))).Should().Be("CORREO_EN_COLA");
        await PonerAsync(EstadoComunicacion.Fallido);
        (await DescartarAsync(cliente, id)).EnsureSuccessStatusCode();

        var r = await Mensajes(empresa).PostAsync($"{Raiz}/mensajes/{correo}/reintentar", null, Ct);
        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodigoAsync(r)).Should().Be("CARTA_DESCARTADA");
        (await Api.EnDbAsync(db => db.Comunicaciones.SingleAsync(m => m.Id == correo, Ct))).Estado.Should().Be(EstadoComunicacion.Fallido);
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Descartada);
    }

    [Theory]
    [InlineData(true, ClasificacionCorreo.Otro, "Respuesta")]
    [InlineData(false, ClasificacionCorreo.Otro, "Respuesta")]
    [InlineData(false, ClasificacionCorreo.Otro, "Undeliverable: su solicitud")] // lo dice el asunto, pero no es un aviso del servidor
    public async Task SiElOrganismoYaEscribioSobreLaCarta_NoSeDescarta(bool porLaCarta, ClasificacionCorreo clasificacion, string asunto)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids) = await FallidaAsync("CONTESTO", 1);
        await RecibidoAsync(id, ids[0], porLaCarta, clasificacion, asunto);

        var r = await DescartarAsync(cliente, id);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CodigoAsync(r)).Should().Be("CARTA_CON_RESPUESTA");
        (await LeerAsync(id)).Dps.Should().ContainSingle();
    }

    [Theory]
    [InlineData("Undeliverable: derecho de petición")]
    [InlineData("Entregado: derecho de petición")] // puede ser el de una copia
    public async Task UnAvisoDelServidorDeCorreo_NoImpideDescartar_YSeQuedaConLaCarta(string asunto)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids) = await FallidaAsync("REBOTADA", 1);
        var correo = await RecibidoAsync(id, ids[0], porLaCarta: false, ClasificacionCorreo.AcuseEntrega, asunto);

        (await DescartarAsync(cliente, id)).EnsureSuccessStatusCode();

        var (carta, dps, _) = await LeerAsync(id);
        (carta.Estado, dps.Count).Should().Be((EstadoCartaDp.Descartada, 0));
        (await Api.EnDbAsync(db => db.CorreosEntrantes.AsNoTracking().SingleAsync(m => m.Id == correo, Ct))).Should()
            .BeEquivalentTo(new { CartaId = id, DerechoPeticionId = (Guid?)null, ComparendoId = (Guid?)null, Estado = EstadoCorreoEntrante.Asociado });
        await CrearAsync(cliente, ids);
    }

    [Fact]
    public async Task ReintentarYDescartarALaVez_GanaUnaSola()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, cliente, ids) = await FallidaAsync("CARRERA", 1);

        var r = await Task.WhenAll(cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct), DescartarAsync(cliente, id));

        r.Count(x => x.IsSuccessStatusCode).Should().Be(1, string.Join(" · ", await Task.WhenAll(r.Select(x => x.Content.ReadAsStringAsync(Ct)))));
        var estado = (await LeerAsync(id)).Carta.Estado;
        estado.Should().Be(r[0].IsSuccessStatusCode ? EstadoCartaDp.EnPreparacion : EstadoCartaDp.Descartada);
        (await Api.EnDbAsync(db => db.DerechosPeticion.CountAsync(d => ids.Contains(d.ComparendoId), Ct))).Should().Be(estado == EstadoCartaDp.Descartada ? 0 : 1);
    }

    [Fact]
    public async Task OtraEmpresa_NiRadicaNiDescartaLoAjeno_YHaceFaltaElPermiso()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (id, _, _, empresa) = await PorRadicarAsync("AJENA", 1);
        var ajeno = Api.Cliente(new UsuarioDePrueba(await ComparendosDePrueba.EmpresaAsync(Api, dp: true), Operador));
        var lector = Api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.DpGenerar]));

        (await RadicarAsync(ajeno, id)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await DescartarAsync(ajeno, id)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        foreach (var sinPermiso in new[] { lector, Super })
        {
            (await RadicarAsync(sinPermiso, id)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await DescartarAsync(sinPermiso, id)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.PorRadicar);
    }

    // ── Canal por organismo ──

    [Fact]
    public async Task ElCanalQueGuardaUnaPersona_MandaEnLasCartas_YLaSemillaNoLoPisa()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("CANAL", 1);

        var r = await GuardarAsync(Datos(canal: "Portal", enlace: " https://tramites.movilidad.test/pqr ", instrucciones: "Elige «Peticiones».", nombre: "Secretaría de Prueba", comprobado: true));

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        var dto = await JsonAsync(r);
        dto.GetProperty("enlacePortal").GetString().Should().Be("https://tramites.movilidad.test/pqr");
        dto.GetProperty("comprobadoEn").GetString().Should().Be("2026-10-09");
        dto.GetProperty("tieneDirectorio").GetBoolean().Should().BeTrue();
        await Api.EnDbAsync(async db =>
        {
            await CanalesDpSemilla.SembrarAsync(db, Api.Reloj.Ahora, conCorreos: true, Ct);
            return await db.SaveChangesAsync(Ct);
        });
        (await FilaAsync()).Should().BeEquivalentTo(new { Canal = CanalRadicacionDp.Portal, Origen = "MANUAL", EnlacePortal = "https://tramites.movilidad.test/pqr", NombreOficial = "Secretaría de Prueba" });
        var auditoria = await Api.EnDbAsync(db => db.AuditoriasConfiguracion.Where(a => a.Entidad == "organismo_canal_dp").OrderByDescending(a => a.RegistradoEn).ThenByDescending(a => a.Id).FirstAsync(Ct));
        auditoria.EntidadId.Should().Be(Organismo);
        auditoria.Cambios.Should().Contain("tramites.movilidad.test");

        var carta = (await JsonAsync(await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/preparar", new { comparendoIds = ids }, Ct))).GetProperty("cartas")[0];
        carta.GetProperty("canal").GetString().Should().Be("Portal");

        // Guardar lo mismo no cambia nada; dejar de darlo por comprobado borra la fecha.
        var registros = await Api.EnDbAsync(db => db.AuditoriasConfiguracion.CountAsync(Ct));
        var igual = Datos(canal: "Portal", enlace: "https://tramites.movilidad.test/pqr", instrucciones: "Elige «Peticiones».", nombre: "Secretaría de Prueba", comprobado: true);
        (await GuardarAsync(igual)).EnsureSuccessStatusCode();
        (await Api.EnDbAsync(db => db.AuditoriasConfiguracion.CountAsync(Ct))).Should().Be(registros);
        (await GuardarAsync(igual with { Comprobado = false })).EnsureSuccessStatusCode();
        (await FilaAsync()).ComprobadoEn.Should().BeNull();
    }

    [Fact]
    public async Task ElCanal_ValidaAntesDeGuardar()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        await ListaAsync("VALIDA", 1);
        await Api.EnDbAsync(db => db.OrganismosTransito.Where(o => o.Id == Guid.Parse(Organismo)).ExecuteUpdateAsync(u => u.SetProperty(o => o.CorreosRadicacion, new List<string>()), Ct));
        var antes = await FilaAsync();
        var casos = new (DatosCanalOrganismo Datos, string Codigo)[]
        {
            (Datos(canal: "Paloma"), "CANAL_INVALIDO"),
            (Datos(canal: "0"), "CANAL_INVALIDO"),
            (Datos(canal: "Portal"), "PORTAL_SIN_ENLACE"),
            (Datos(canal: "Portal", enlace: "javascript:alert(1)"), "ENLACE_INVALIDO"),
            (Datos(canal: "Portal", enlace: "portal.movilidad.test"), "ENLACE_INVALIDO"),
            (Datos(), "CANAL_SIN_CORREO"),
            (Datos(correos: [("judicial@movilidad.test", "NotificacionesJudiciales")]), "CANAL_SIN_CORREO"),
            (Datos(correos: [("no es correo", "Peticiones")]), "CORREO_INVALIDO"),
            (Datos(correos: [("pqr@movilidad.test", "Otro")]), "USO_INVALIDO"),
            (Datos(correos: [("pqr@movilidad.test", "Peticiones"), ("PQR@movilidad.test", "Comparendos")]), "CORREO_REPETIDO"),
            (Datos(correos: [.. Enumerable.Range(1, 21).Select(i => ($"pqr{i}@movilidad.test", "Peticiones"))]), "DEMASIADOS_CORREOS"),
            (Datos(correos: [("pqr@movilidad.test", "Peticiones")], instrucciones: new string('x', 1001)), "TEXTO_MUY_LARGO"),
        };

        foreach (var (datos, codigo) in casos)
        {
            var r = await GuardarAsync(datos);
            r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, codigo);
            (await CodigoAsync(r)).Should().Be(codigo);
        }

        // El judicial del catálogo tampoco sirve al guardar el canal a mano: hay que decir dónde reciben peticiones.
        await Api.EnDbAsync(db => db.OrganismosTransito.Where(o => o.Id == Guid.Parse(Organismo)).ExecuteUpdateAsync(u => u.SetProperty(o => o.CorreosRadicacion, new List<string> { "judicial@movilidad.test" }), Ct));
        (await CodigoAsync(await GuardarAsync(Datos()))).Should().Be("CANAL_SIN_CORREO");

        (await FilaAsync()).Should().BeEquivalentTo(antes);
        (await GuardarAsync(Datos(correos: [("PQR@movilidad.test ", "Peticiones")]))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await FilaAsync()).Correos.Should().Contain("pqr@movilidad.test");
        (await GuardarAsync(Datos(canal: "Presencial"), organismo: Guid.NewGuid().ToString())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await GuardarAsync(Datos(canal: "Presencial"), Api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), Operador)))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ── Apoyo ──

    private async Task<(Guid Id, HttpClient Cliente, Guid[] Comparendos, Guid Empresa)> PorRadicarAsync(string prefijo, int cuantos)
    {
        var (empresa, cliente, ids) = await ListaAsync(prefijo, cuantos);
        await CanalAsync(CanalRadicacionDp.Portal);
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.PorRadicar);
        return (id, cliente, ids, empresa);
    }

    private static (Guid Id, HttpClient Cliente, Guid[] Comparendos) Sin((Guid Id, HttpClient Cliente, Guid[] Comparendos, Guid Empresa) x) => (x.Id, x.Cliente, x.Comparendos);

    private static async Task<HttpResponseMessage> RadicarAsync(HttpClient cliente, Guid carta, string fecha = "2026-10-09", string radicado = "1", string medio = "Portal", string? soporte = "constancia.pdf")
    {
        using var form = new MultipartFormDataContent { { new StringContent(fecha), "fecha" }, { new StringContent(radicado), "radicadoOrganismo" }, { new StringContent(medio), "medio" } };
        if (soporte is not null)
            form.Add(new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.4 constancia")), "soporte", soporte);
        return await cliente.PostAsync($"{Raiz}/cartas-dp/{carta}/radicar", form, Ct);
    }

    /// <summary>Un correo que el buzón ya asoció a la carta, o a uno de sus comparendos como hace hoy.</summary>
    private async Task<Guid> RecibidoAsync(Guid carta, Guid comparendo, bool porLaCarta, ClasificacionCorreo clasificacion, string asunto)
    {
        var dp = (await LeerAsync(carta)).Dps.Single(d => d.ComparendoId == comparendo);
        var id = Guid.CreateVersion7();
        await Api.EnDbAsync(async db =>
        {
            db.CorreosEntrantes.Add(new CorreoEntrante
            {
                Id = id, MessageId = $"<{id}@movilidad.test>", Remitente = Buzon, Asunto = asunto, RecibidoEn = Api.Reloj.Ahora, CreadoEn = Api.Reloj.Ahora, Clasificacion = clasificacion,
                Estado = EstadoCorreoEntrante.Asociado, TenantId = dp.TenantId, CartaId = porLaCarta ? carta : null, DerechoPeticionId = porLaCarta ? null : dp.Id, ComparendoId = porLaCarta ? null : comparendo,
            });
            return await db.SaveChangesAsync(Ct);
        });
        return id;
    }

    private static Task<HttpResponseMessage> AnularAsync(HttpClient cliente, Guid carta, string motivo) => cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{carta}/radicacion/anular", new { motivo }, Ct);

    private static async Task<JsonElement> FichaAsync(HttpClient cliente, Guid carta) => await cliente.GetFromJsonAsync<JsonElement>($"{Raiz}/cartas-dp/{carta}", Ct);

    private static Task<HttpResponseMessage> DescartarAsync(HttpClient cliente, Guid carta, string? motivo = "Ya no va") =>
        cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{carta}/descartar", new { motivo }, Ct);

    private Task<HttpResponseMessage> GuardarAsync(DatosCanalOrganismo d, HttpClient? cliente = null, string organismo = Organismo) =>
        (cliente ?? Super).PutAsJsonAsync($"{Raiz}/admin/canales-dp/{organismo}", d, Ct);

    private Task<OrganismoCanalDp> FilaAsync() => Api.EnDbAsync(db => db.OrganismosCanalDp.AsNoTracking().SingleAsync(x => x.OrganismoTransitoId == Guid.Parse(Organismo), Ct));

    private static DatosCanalOrganismo Datos(string canal = "Correo", (string Correo, string Uso)[]? correos = null, string? enlace = null, string? instrucciones = null, string? nombre = null, bool comprobado = false) =>
        new(canal, [.. (correos ?? []).Select(c => new CorreoOrganismoDto(c.Correo, c.Uso))], enlace, instrucciones, null, nombre, null, comprobado);
}
