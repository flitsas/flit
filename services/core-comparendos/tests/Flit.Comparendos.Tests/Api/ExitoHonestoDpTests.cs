using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.DerechosPeticion;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Modulos.Ingesta;
using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// Frente 2 · éxito honesto del DP (HU #15030, #15031, #15032): desaparece → por confirmar (salvo pago o traslado),
/// confirmación automática y manual, reaparición y pago revierten, la respuesta del organismo reemplaza a la automática y
/// las cifras separan lo confirmado de lo por confirmar.
/// </summary>
public sealed class ExitoHonestoDpTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Base = "/api/v1/comparendos";
    private static readonly DateOnly Dia0 = new(2026, 10, 9);

    private sealed record Escenario(Guid Empresa, string Nit, Guid ComparendoId, Guid DpId);

    /// <summary>Empresa con DP, un comparendo ingresado por SIMIT y su DP enviado (sembrado, como en IngestaTests).</summary>
    private async Task<Escenario> PrepararAsync(string numero, decimal valor = 604100m)
    {
        api.Reloj.Hoy(Dia0);
        var empresa = await EmpresaAsync(api, dp: true, reportes: true);
        var nit = $"8{Random.Shared.Next(10000000, 99999999)}";
        (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar])).PostAsJsonAsync($"{Base}/monitoreo/nits", new { numero = nit })).EnsureSuccessStatusCode();
        Presente(nit, numero, valor);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);
        var id = await api.EnDbAsync(db => db.Comparendos.Where(c => c.TenantId == empresa).Select(c => c.Id).SingleAsync());
        var dpId = Guid.NewGuid();
        await api.EnDbAsync(async db =>
        {
            db.DerechosPeticion.Add(new DerechoPeticion
            {
                Id = dpId, TenantId = empresa, ComparendoId = id, TipologiaId = Guid.NewGuid(), PlantillaVersionId = Guid.NewGuid(),
                Radicado = $"DP-2026-{Random.Shared.Next(999999):D6}", OrganismoTransitoId = Guid.NewGuid(), DocumentoArchivoId = Guid.NewGuid(),
                EstadoLegalAlRadicar = "EnTiempo", Estado = EstadoDp.Enviado, FechaRadicacion = Dia0.AddDays(-4), ValorAlRadicar = valor,
                EnviadoPor = Guid.NewGuid(), CreadoEn = DateTimeOffset.UtcNow,
            });
            await db.Comparendos.Where(x => x.Id == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.EstadoGestion, EstadoGestion.DpEnviado).SetProperty(x => x.TieneDp, true));
            await db.SaveChangesAsync();
        });
        return new Escenario(empresa, nit, id, dpId);
    }

    private void Presente(string nit, string numero, decimal valor = 604100m) =>
        api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([Item(numero, valor: valor)]);

    private void Ausente(string nit) => api.Fuente.Respuestas[$"SimitNit:{nit}"] = () => RespuestaFuente.Exitosa([]);

    private async Task CicloAsync(Escenario e, Disparo disparo = Disparo.Programado)
    {
        api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(1);
        await api.ConfigurarConsultasAsync();
        await using var scope = api.App.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CicloDeIngesta>()
            .EjecutarAsync(CanalIngesta.SimitNit, disparo, e.Empresa, null, CancellationToken.None);
    }

    private async Task DesaparecerAsync(Escenario e)
    {
        Ausente(e.Nit);
        await CicloAsync(e);
    }

    private Task<DerechoPeticion> DpAsync(Escenario e) => api.EnDbAsync(db => db.DerechosPeticion.AsNoTracking().SingleAsync(d => d.Id == e.DpId));

    private Task<Comparendo> ComparendoAsync(Escenario e) => api.EnDbAsync(db => db.Comparendos.AsNoTracking().SingleAsync(c => c.Id == e.ComparendoId));

    private Task<List<TipoEventoTimeline>> EventosAsync(Escenario e) =>
        api.EnDbAsync(db => db.Timeline.Where(t => t.ComparendoId == e.ComparendoId).Select(t => t.Tipo).ToListAsync());

    private async Task<ConfirmacionDp.Resultado> ConfirmarAsync(Escenario e)
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ConfirmacionDp>().ConfirmarAsync(e.Empresa, CancellationToken.None);
    }

    private static MultipartFormDataContent Respuesta(string sentido, string fecha = "2026-10-09")
    {
        var pdf = new ByteArrayContent("%PDF-1.4 respuesta"u8.ToArray());
        pdf.Headers.ContentType = new("application/pdf");
        return new MultipartFormDataContent
        {
            { new StringContent("OT-2026-77"), "radicadoOt" }, { new StringContent(fecha), "fecha" }, { new StringContent(sentido), "sentido" }, { pdf, "archivo", "respuesta.pdf" },
        };
    }

    [Fact]
    public async Task AC1_Desaparece_QuedaPorConfirmar_YReaparece_VuelveAEsperarRespuesta()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-0001");

        await DesaparecerAsync(e);
        var dp = await DpAsync(e);
        (dp.Estado, dp.RespuestaSentido, dp.RespuestaOrigen).Should().Be((EstadoDp.Respondido, SentidoRespuestaOt.FavorablePorConfirmar, OrigenRespuestaOt.AutomaticaDesaparicion));
        (await ComparendoAsync(e)).EstadoGestion.Should().Be(EstadoGestion.RespuestaOt);
        var eventos = await EventosAsync(e);
        eventos.Should().Contain(TipoEventoTimeline.DpFavorablePorConfirmar).And.NotContain(TipoEventoTimeline.DpFavorableAutomatico);

        api.Reloj.Hoy(Dia0.AddDays(1));
        Presente(e.Nit, "FH-0001");
        await CicloAsync(e);
        dp = await DpAsync(e);
        (dp.Estado, dp.RespuestaSentido, dp.RespuestaOrigen, dp.RespuestaFecha, dp.RespuestaRegistradaEn).Should().Be((EstadoDp.Enviado, (SentidoRespuestaOt?)null, (OrigenRespuestaOt?)null, (DateOnly?)null, (DateTimeOffset?)null));
        var c = await ComparendoAsync(e);
        (c.Activo, c.EstadoGestion).Should().Be((true, EstadoGestion.DpEnviado));
        (await EventosAsync(e)).Should().Contain(TipoEventoTimeline.DpRevertidoReaparicion);
    }

    [Fact]
    public async Task AC2_Excepcion_ConPagoRegistrado_DesapareceYElDpSigueEnviado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0002");
        var cliente = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.PagosRegistrar]));
        var form = new MultipartFormDataContent { { new StringContent("BC"), "tipo" }, { new StringContent("604100"), "valor" }, { new StringContent("2026-10-08"), "fecha" } };
        (await cliente.PostAsync($"{Base}/comparendos/{e.ComparendoId}/pago", form, ct)).EnsureSuccessStatusCode();

        await DesaparecerAsync(e);
        var dp = await DpAsync(e);
        (dp.Estado, dp.RespuestaSentido).Should().Be((EstadoDp.Enviado, (SentidoRespuestaOt?)null), "lo pagado no es un éxito del DP");
    }

    [Fact]
    public async Task AC2_Excepcion_ConTrasladoAceptado_ElDpSigueEnviado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-0003");
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == e.ComparendoId).ExecuteUpdateAsync(u => u.SetProperty(c => c.EstadoCambioContraventor, EstadoCambioContraventor.AceptadoOt)));

        await DesaparecerAsync(e);
        (await DpAsync(e)).Estado.Should().Be(EstadoDp.Enviado);
    }

    [Fact]
    public async Task AC3_Confirmacion_TerceraProgramadaMismoDia_LuegoReapareceYRevierte()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-0004");
        await DesaparecerAsync(e);

        (await ConfirmarAsync(e)).Confirmados.Should().Be(0, "primera consulta");
        await CicloAsync(e);
        (await ConfirmarAsync(e)).Confirmados.Should().Be(0, "segunda consulta");
        await CicloAsync(e);
        // Se confirmó inmediatamente al persistir el tercer cierre, sin esperar al trabajo diario.
        var dp = await DpAsync(e);
        dp.RespuestaSentido.Should().Be(SentidoRespuestaOt.Favorable);
        dp.RespuestaOrigen.Should().Be(OrigenRespuestaOt.AutomaticaDesaparicion);
        dp.ConfirmadaEn.Should().NotBeNull();
        dp.ConfirmadaPor.Should().BeNull("lo confirmó el sistema");
        dp.ConfirmacionMotivo.Should().Be(ConfirmacionDp.MotivoConfirmacion);
        (await EventosAsync(e)).Count(t => t == TipoEventoTimeline.DpConfirmado).Should().Be(1);
        (await ConfirmarAsync(e)).Confirmados.Should().Be(0);
        (await EventosAsync(e)).Should().Contain(TipoEventoTimeline.DpConfirmado);

        api.Reloj.Hoy(Dia0.AddDays(5));
        Presente(e.Nit, "FH-0004");
        await CicloAsync(e);
        dp = await DpAsync(e);
        (dp.Estado, dp.RespuestaSentido, dp.ConfirmadaEn).Should().Be((EstadoDp.Enviado, (SentidoRespuestaOt?)null, (DateTimeOffset?)null), "confirmado automático también revierte");
    }

    [Fact]
    public async Task AC3_ElDetalleMuestraLaFrecuenciaYCuantasConsultasLleva()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0093");
        async Task<JsonElement> Dp() => (await api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.BandejaVer]))
            .GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", ct)).GetProperty("dp");

        (await Dp()).GetProperty("confirmacion").ValueKind.Should().Be(JsonValueKind.Null, "todavía no está por confirmar");

        await DesaparecerAsync(e);
        var conf = (await Dp()).GetProperty("confirmacion");
        conf.GetProperty("consultas").GetInt32().Should().Be(1);
        conf.GetProperty("necesarias").GetInt32().Should().Be(3);
        conf.GetProperty("detenida").GetBoolean().Should().BeFalse();
        var agenda = await api.EnDbAsync(db => db.ConfiguracionConsultaCanales.AsNoTracking()
            .SingleAsync(k => k.TenantId == e.Empresa && k.Canal == CanalIngesta.SimitNit, ct));
        conf.GetProperty("frecuencia").GetString().Should().Be(agenda.Agenda().Describir());

        await CicloAsync(e);
        (await Dp()).GetProperty("confirmacion").GetProperty("consultas").GetInt32().Should().Be(2);
        await CicloAsync(e, Disparo.Manual);
        (await Dp()).GetProperty("confirmacion").GetProperty("consultas").GetInt32().Should().Be(2, "la manual no suma");

        await CicloAsync(e);
        (await Dp()).GetProperty("confirmacion").ValueKind.Should().Be(JsonValueKind.Null, "ya quedó confirmado");
    }

    [Fact]
    public async Task AC3_ManualesNoSuman_YReaparicionReinicia()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-0090");
        Ausente(e.Nit);
        await CicloAsync(e, Disparo.Manual);
        await CicloAsync(e, Disparo.Manual);
        await CicloAsync(e, Disparo.Manual);
        (await ConfirmarAsync(e)).Confirmados.Should().Be(0);
        await CicloAsync(e);
        await CicloAsync(e);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar);
        Presente(e.Nit, "FH-0090");
        await CicloAsync(e);
        await DesaparecerAsync(e);
        await CicloAsync(e);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar);
        await CicloAsync(e);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.Favorable);
    }

    [Theory]
    [InlineData("manual", false)]
    [InlineData("fallida", false)]
    [InlineData("parcial", false)]
    [InlineData("abierta", false)]
    [InlineData("sinCierreLog", false)]
    [InlineData("otraEmpresa", false)]
    [InlineData("otraClave", false)]
    [InlineData("otroCanal", false)]
    [InlineData("otroMunicipio", false)]
    [InlineData("repetida", false)]
    [InlineData("cicloParcial", true)]
    public async Task AC3_SoloCuentaEvidenciaVerificableDeLaMismaClave(string caso, bool confirma)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-0092");
        await DesaparecerAsync(e);
        await api.EnDbAsync(async db =>
        {
            var log = await db.LogMigracion.AsNoTracking().Where(l => l.TenantId == e.Empresa).OrderByDescending(l => l.InicioEn).FirstAsync();
            var compartido = Guid.NewGuid();
            for (var i = 0; i < 2; i++)
            {
                var compartirCiclo = caso is "repetida" or "abierta";
                var cicloId = compartirCiclo ? compartido : Guid.NewGuid();
                if (i == 0 || !compartirCiclo)
                    db.CiclosIngesta.Add(new CicloIngesta { Id = cicloId, Canal = log.Canal,
                        Disparo = caso == "manual" ? Disparo.Manual : Disparo.Programado,
                        InicioEn = api.Reloj.Ahora, FinEn = caso == "abierta" ? null : api.Reloj.Ahora,
                        Resultado = caso == "abierta" ? ResultadoCiclo.EnCurso : ResultadoCiclo.Parcial });
                db.LogMigracion.Add(new LogMigracion { Id = Guid.NewGuid(), CicloId = cicloId,
                    TenantId = caso == "otraEmpresa" ? Guid.NewGuid() : e.Empresa,
                    Canal = caso == "otroCanal" ? CanalIngesta.MunicipalNit : log.Canal,
                    IdentificacionMonitoreadaId = caso == "otraClave" ? null : log.IdentificacionMonitoreadaId,
                    MunicipioCodigo = caso == "otroMunicipio" ? "05001" : null,
                    InicioEn = api.Reloj.Ahora, FinEn = caso == "sinCierreLog" ? null : api.Reloj.Ahora,
                    Resultado = caso == "fallida" ? ResultadoCiclo.Fallido : caso == "parcial" ? ResultadoCiclo.Parcial : ResultadoCiclo.Exitoso });
            }
            await db.SaveChangesAsync();
        });
        (await ConfirmarAsync(e)).Confirmados.Should().Be(confirma ? 1 : 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AC3_RecuperacionesSimultaneas_UnSoloEvento(bool manual)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-0091");
        await DesaparecerAsync(e);
        await CicloAsync(e);
        // Tercera evidencia conservada: simula un cierre persistido cuyo hook se interrumpió.
        await api.EnDbAsync(async db =>
        {
            var log = await db.LogMigracion.AsNoTracking().Where(l => l.TenantId == e.Empresa).OrderByDescending(l => l.InicioEn).FirstAsync();
            var ciclo = new CicloIngesta { Id = Guid.NewGuid(), Canal = log.Canal, Disparo = Disparo.Programado,
                InicioEn = api.Reloj.Ahora, FinEn = api.Reloj.Ahora, Resultado = ResultadoCiclo.Exitoso };
            db.CiclosIngesta.Add(ciclo);
            db.LogMigracion.Add(new LogMigracion { Id = Guid.NewGuid(), CicloId = ciclo.Id, TenantId = e.Empresa,
                Canal = log.Canal, IdentificacionMonitoreadaId = log.IdentificacionMonitoreadaId,
                InicioEn = api.Reloj.Ahora, FinEn = api.Reloj.Ahora, Resultado = ResultadoCiclo.Exitoso });
            await db.SaveChangesAsync();
        });
        async Task ConfirmarManualAsync()
        {
            var cliente = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpResponder]));
            var r = await cliente.PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/confirmar", new { motivo = "Verificado con el organismo" });
            r.StatusCode.Should().BeOneOf(HttpStatusCode.NoContent, HttpStatusCode.Conflict);
        }
        await Task.WhenAll(new Task[] { ConfirmarAsync(e), manual ? ConfirmarManualAsync() : ConfirmarAsync(e) });
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.Favorable);
        (await EventosAsync(e)).Count(t => t == TipoEventoTimeline.DpConfirmado).Should().Be(1);
    }

    [Theory]
    [InlineData("referencia")]
    [InlineData("coactivo")]
    public async Task AC3_Confirmacion_NoConfirmaConPagoEnCursoOCoactivo(string senal)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync($"FH-1{senal.Length:D3}");
        await DesaparecerAsync(e);
        await api.EnDbAsync(db => senal switch
        {
            "referencia" => db.Comparendos.Where(c => c.Id == e.ComparendoId).ExecuteUpdateAsync(u => u.SetProperty(c => c.ReferenciaPago, "REF-1")),
            "coactivo" => db.Comparendos.Where(c => c.Id == e.ComparendoId).ExecuteUpdateAsync(u => u.SetProperty(c => c.NumeroCoactivo, "070")),
            _ => db.Comparendos.Where(c => c.Id == e.ComparendoId).ExecuteUpdateAsync(u => u.SetProperty(c => c.NumeroCoactivo, "070")),
        });
        api.Reloj.Hoy(Dia0.AddDays(4));
        await CicloAsync(e);
        await CicloAsync(e);

        // Con evidencia de sobra: lo que lo detiene tiene que ser la guarda, no la falta de consultas.
        var dp = await DpAsync(e);
        var evidencia = await api.EnDbAsync(db => ConfirmacionDp.ConsultasQueCuentanAsync(db, e.ComparendoId, e.Empresa, dp.RespuestaRegistradaEn!.Value, CancellationToken.None));
        evidencia.Should().Contain(x => x.Cantidad >= ConfirmacionDp.ConsultasMinimas);
        (await ConfirmarAsync(e)).Should().Be(new ConfirmacionDp.Resultado(0, 0, 1));
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar);
        var detalle = await api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.BandejaVer]))
            .GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", TestContext.Current.CancellationToken);
        detalle.GetProperty("dp").GetProperty("confirmacion").GetProperty("detenida").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task AC3_Confirmacion_TrasladoAceptadoDespues_RevierteElDp()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-1T01");
        await DesaparecerAsync(e);
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == e.ComparendoId)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.EstadoCambioContraventor, EstadoCambioContraventor.AceptadoOt)));
        api.Reloj.Hoy(Dia0.AddDays(4));
        await CicloAsync(e);

        (await ConfirmarAsync(e)).Confirmados.Should().Be(0);
        var dp = await DpAsync(e);
        dp.Estado.Should().Be(EstadoDp.Enviado);
        dp.RespuestaSentido.Should().BeNull();
    }

    [Fact]
    public async Task AC3_Confirmacion_NumeroDeCoactivoConCarteraQueYaNoEsCoactiva_SiConfirma()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-1C01");
        await DesaparecerAsync(e);
        await api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == e.ComparendoId).ExecuteUpdateAsync(u => u
            .SetProperty(c => c.NumeroCoactivo, "070").SetProperty(c => c.EstadoCartera, "Pendiente")));
        api.Reloj.Hoy(Dia0.AddDays(4));
        await CicloAsync(e);

        await CicloAsync(e);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.Favorable, "misma regla de coactivo que la ingesta");
    }

    [Fact]
    public async Task AC4_ConfirmacionManual_ConPermiso_QuedaConQuienYMotivo_SinPermiso403()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0005");
        await DesaparecerAsync(e);

        var sinPermiso = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.BandejaVer]));
        (await sinPermiso.PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/confirmar", new { motivo = "x" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var gestora = new UsuarioDePrueba(e.Empresa, [Permisos.DpResponder]);
        var cliente = api.Cliente(gestora);
        (await cliente.PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/confirmar", new { motivo = " " }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var r = await cliente.PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/confirmar", new { motivo = "El organismo confirmó por teléfono" }, ct);
        r.StatusCode.Should().Be(HttpStatusCode.NoContent, await r.Content.ReadAsStringAsync(ct));

        var dp = await DpAsync(e);
        (dp.RespuestaSentido, dp.ConfirmadaPor, dp.ConfirmacionMotivo).Should().Be((SentidoRespuestaOt.Favorable, gestora.Id, "El organismo confirmó por teléfono"));
        (await cliente.PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/confirmar", new { motivo = "otra vez" }, ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task AC6_Pago_RevierteElFavorableAutomatico()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0006");
        await DesaparecerAsync(e);

        var cliente = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.PagosRegistrar]));
        var form = new MultipartFormDataContent { { new StringContent("PC"), "tipo" }, { new StringContent("604100"), "valor" }, { new StringContent("2026-10-09"), "fecha" } };
        (await cliente.PostAsync($"{Base}/comparendos/{e.ComparendoId}/pago", form, ct)).EnsureSuccessStatusCode();

        var dp = await DpAsync(e);
        (dp.Estado, dp.RespuestaSentido).Should().Be((EstadoDp.Enviado, (SentidoRespuestaOt?)null));
        (await ComparendoAsync(e)).EstadoGestion.Should().Be(EstadoGestion.DpEnviado);
        (await EventosAsync(e)).Should().Contain(TipoEventoTimeline.DpRevertidoPago);
    }

    [Fact]
    public async Task AC6_CargaMasiva_RevierteElFavorableAutomatico()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0010");
        await DesaparecerAsync(e);

        var xlsx = PagosTests.Libro(["Tipo pago", "Placa", "Número comparendo", "Valor", "Fecha pago"], ["BC", "ABC124", "FH-0010", "604100", "2026-10-08"]);
        var form = new MultipartFormDataContent { { new ByteArrayContent(xlsx), "archivo", "pagos.xlsx" } };
        var r = await api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.PagosCargarMasivo])).PostAsync($"{Base}/pagos/cargas", form, ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(ct));

        (await DpAsync(e)).Estado.Should().Be(EstadoDp.Enviado);
        (await EventosAsync(e)).Should().Contain(TipoEventoTimeline.DpRevertidoPago);
    }

    [Fact]
    public async Task AC4_ConfirmacionManual_DpEnviadoOSinPorConfirmar_409()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0011");
        var cliente = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpResponder]));
        (await cliente.PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/confirmar", new { motivo = "sin respuesta aún" }, ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DpAsync(e)).Estado.Should().Be(EstadoDp.Enviado);
    }

    [Fact]
    public async Task HU15031_RespuestaDelOrganismo_ReemplazaALaAutomatica_YLuegoEsInmodificable()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0007");
        await DesaparecerAsync(e);
        var cliente = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpResponder, Permisos.BandejaVer]));

        var antes = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", ct);
        antes.GetProperty("dp").GetProperty("puedeRegistrarRespuesta").GetBoolean().Should().BeTrue();
        antes.GetProperty("dp").GetProperty("respuesta").GetProperty("sentido").GetString().Should().Be("FavorablePorConfirmar");
        antes.GetProperty("estadoProceso").GetString().Should().Be("RespuestaPorConfirmar");
        antes.GetProperty("dp").TryGetProperty("verificacionPagoAl", out _).Should().BeTrue();

        (await cliente.PostAsync($"{Base}/comparendos/{e.ComparendoId}/dp/respuesta", Respuesta("FavorablePorConfirmar"), ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var r = await cliente.PostAsync($"{Base}/comparendos/{e.ComparendoId}/dp/respuesta", Respuesta("Desfavorable"), ct);
        r.StatusCode.Should().Be(HttpStatusCode.NoContent, await r.Content.ReadAsStringAsync(ct));
        var dp = await DpAsync(e);
        (dp.RespuestaSentido, dp.RespuestaOrigen, dp.ConfirmadaEn).Should().Be((SentidoRespuestaOt.Desfavorable, OrigenRespuestaOt.Operador, (DateTimeOffset?)null));

        var despues = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", ct);
        despues.GetProperty("dp").GetProperty("puedeRegistrarRespuesta").GetBoolean().Should().BeFalse();
        (await cliente.PostAsync($"{Base}/comparendos/{e.ComparendoId}/dp/respuesta", Respuesta("Favorable"), ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Lo que registró una persona no lo revierte la reaparición.
        api.Reloj.Hoy(Dia0.AddDays(1));
        Presente(e.Nit, "FH-0007");
        await CicloAsync(e);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.Desfavorable);
    }

    [Fact]
    public async Task HU15031_SobrecargaConArchivoGuardado_ValidaEmpresaYTipo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0008");
        await DesaparecerAsync(e);
        var (ajeno, imagen, propio) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await api.EnDbAsync(async db =>
        {
            db.Archivos.AddRange(
                new Archivo { Id = ajeno, TenantId = Guid.NewGuid(), Referencia = "x/a", Dominio = "correo", NombreOriginal = "a.pdf", ContentType = "application/pdf", CreadoEn = DateTimeOffset.UtcNow },
                new Archivo { Id = imagen, TenantId = e.Empresa, Referencia = "x/b", Dominio = "correo", NombreOriginal = "b.png", ContentType = "image/png", CreadoEn = DateTimeOffset.UtcNow },
                new Archivo { Id = propio, TenantId = e.Empresa, Referencia = "x/c", Dominio = "correo", NombreOriginal = "c.pdf", ContentType = "application/pdf", CreadoEn = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(ct);
        });

        async Task Registrar(Guid archivo)
        {
            await using var scope = api.App.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<Flit.Comparendos.Api.Persistence.ComparendosDb>();
            var c = await db.Comparendos.SingleAsync(x => x.Id == e.ComparendoId, ct);
            var dp = await db.DerechosPeticion.SingleAsync(x => x.Id == e.DpId, ct);
            await scope.ServiceProvider.GetRequiredService<ServicioDp>()
                .RegistrarRespuestaAsync(c, dp, "OT-9", Dia0, SentidoRespuestaOt.Favorable, archivo, new Actor(ActorTipo.Usuario, Guid.NewGuid(), "Gestora"), ct);
            await db.SaveChangesAsync(ct);
        }

        (await FluentActions.Awaiting(() => Registrar(ajeno)).Should().ThrowAsync<ReglaException>()).Which.Codigo.Should().Be("PDF_REQUERIDO");
        (await FluentActions.Awaiting(() => Registrar(imagen)).Should().ThrowAsync<ReglaException>()).Which.Codigo.Should().Be("PDF_REQUERIDO");
        await Registrar(propio);
        var dp = await DpAsync(e);
        (dp.RespuestaSentido, dp.RespuestaOrigen, dp.RespuestaArchivoId).Should().Be((SentidoRespuestaOt.Favorable, OrigenRespuestaOt.Operador, propio));
    }

    [Fact]
    public async Task HU15032_Cifras_SoloConfirmado_YPorConfirmarAparte_YBandeja()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0009", valor: 200m);
        await DesaparecerAsync(e);
        // Otro DP de la misma empresa, favorable confirmado por una persona (100) y otro desfavorable.
        await api.EnDbAsync(async db =>
        {
            foreach (var (sentido, valor) in new[] { (SentidoRespuestaOt.Favorable, 100m), (SentidoRespuestaOt.Desfavorable, 50m) })
            {
                var cid = Guid.NewGuid();
                db.Comparendos.Add(new Comparendo { Id = cid, TenantId = e.Empresa, Numero = $"X{valor}", NumeroNormalizado = $"X{valor}", Activo = true, EstadoGestion = EstadoGestion.RespuestaOt, CreadoEn = DateTimeOffset.UtcNow, UltimoEventoEn = DateTimeOffset.UtcNow });
                db.DerechosPeticion.Add(new DerechoPeticion
                {
                    Id = Guid.NewGuid(), TenantId = e.Empresa, ComparendoId = cid, TipologiaId = Guid.NewGuid(), PlantillaVersionId = Guid.NewGuid(), Radicado = $"DP-{valor}",
                    OrganismoTransitoId = Guid.NewGuid(), DocumentoArchivoId = Guid.NewGuid(), EstadoLegalAlRadicar = "EnTiempo", Estado = EstadoDp.Respondido,
                    RespuestaSentido = sentido, RespuestaOrigen = OrigenRespuestaOt.Operador, RespuestaFecha = Dia0, ValorAlRadicar = valor, EnviadoPor = Guid.NewGuid(), CreadoEn = DateTimeOffset.UtcNow,
                });
            }

            await db.SaveChangesAsync(ct);
        });

        await using (var scope = api.App.Services.CreateAsyncScope())
        {
            var k = await scope.ServiceProvider.GetRequiredService<ServicioReportes>().KpisAsync(new Alcance(e.Empresa, null, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)), ct);
            (k.DpFavorables, k.DpDesfavorables, k.TasaExitoDp, k.AhorroAcumulado).Should().Be((1, 1, 0.5m, 100m), "solo lo confirmado");
            (k.DpPorConfirmar, k.AhorroPorConfirmar).Should().Be((1, 200m));
            // §2.5: el por confirmar (inactivo) SÍ es deuda; el desfavorable activo también; el favorable confirmado no.
            (k.ComparendosConDeuda, k.DeudaActivaTotal).Should().Be((2, 200m));
        }

        var cliente = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.BandejaVer]));
        var porConfirmar = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos?resultadoDp=PorConfirmar&activos=todos", ct);
        var favorables = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos?resultadoDp=Favorable&activos=todos", ct);
        porConfirmar.ToString().Should().Contain(e.ComparendoId.ToString());
        favorables.ToString().Should().NotContain(e.ComparendoId.ToString());

        // Embudo de gestión del Inicio: el por confirmar (inactivo) tiene su paso, con la misma cifra que la bandeja al abrirlo.
        await using (var scope = api.App.Services.CreateAsyncScope())
        {
            var op = await scope.ServiceProvider.GetRequiredService<ServicioReportes>().OperacionAsync(
                new Alcance(e.Empresa, null, DateOnly.MinValue, DateOnly.MaxValue), false, scope.ServiceProvider.GetRequiredService<ConsultaBandeja>(), ct);
            op.Gestion.Pasos.Single(p => p.EstadoProceso == "RespuestaPorConfirmar").Cantidad
                .Should().Be(porConfirmar.GetProperty("total").GetInt32());
        }
    }

    [Fact]
    public async Task HU15032_Cuadre_FichaDePlacaYDeudaDeKpis_CuentanElPorConfirmarInactivo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0012", valor: 300m);
        await DesaparecerAsync(e);
        (await ComparendoAsync(e)).Activo.Should().BeFalse();

        await using var scope = api.App.Services.CreateAsyncScope();
        var reportes = scope.ServiceProvider.GetRequiredService<ServicioReportes>();
        var alcance = new Alcance(e.Empresa, null, DateOnly.MinValue, DateOnly.MaxValue);
        var k = await reportes.KpisAsync(alcance, ct);
        var ficha = await reportes.FichaPlacaAsync(alcance, "ABC124", 1, ct);
        (k.ComparendosConDeuda, k.DeudaActivaTotal).Should().Be((1, 300m));
        ficha!.Pendientes.Should().Be(new Monto(k.ComparendosConDeuda, k.DeudaActivaTotal), "la ficha de placa cuadra con la deuda de los KPIs");
        var dinero = await reportes.DineroAsync(alcance, scope.ServiceProvider.GetRequiredService<ConsultaBandeja>(), ct);
        (dinero.Exigible.Cantidad + dinero.NoExigible.Cantidad).Should().Be(k.ComparendosConDeuda);

        // Al confirmarse deja de ser deuda en las tres.
        await api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.Id == e.DpId).ExecuteUpdateAsync(u => u.SetProperty(d => d.RespuestaSentido, SentidoRespuestaOt.Favorable)));
        (await reportes.KpisAsync(alcance, ct)).ComparendosConDeuda.Should().Be(0);
        (await reportes.FichaPlacaAsync(alcance, "ABC124", 1, ct))!.Pendientes.Cantidad.Should().Be(0);
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("NO PAGADO", null, false)]
    [InlineData("Sin pago", null, false)]
    [InlineData("Pendiente de pago", "Pendiente de pago", false)]
    [InlineData("PAGADO", null, true)]
    [InlineData(null, "Acuerdo de pago", true)]
    [InlineData(null, "Cobro coactivo", false)]
    public void HayPagoEnCurso_RevisaNegacionesAntes(string? estadoPago, string? estadoCartera, bool esperado) =>
        RespuestaAutomaticaDp.HayPagoEnCurso(new Comparendo { EstadoPago = estadoPago, EstadoCartera = estadoCartera }).Should().Be(esperado);

    [Fact]
    public void EstadoProceso_PorConfirmar_VaAntesDeNoEncontrado_SalvoInactivadoPorUsuario()
    {
        var desaparecido = new Comparendo { Activo = false, MotivoInactivacion = MotivoInactivacion.DesaparecidoFuente, EstadoGestion = EstadoGestion.RespuestaOt };
        ConsultaBandeja.EstadoProceso(desaparecido, SentidoRespuestaOt.FavorablePorConfirmar).Should().Be("RespuestaPorConfirmar");
        ConsultaBandeja.EstadoProceso(desaparecido, SentidoRespuestaOt.Favorable).Should().Be("NoEncontrado");
        var porUsuario = new Comparendo { Activo = false, MotivoInactivacion = MotivoInactivacion.InactivadoOperador };
        ConsultaBandeja.EstadoProceso(porUsuario, SentidoRespuestaOt.FavorablePorConfirmar).Should().Be("Inactivado");
    }
}
