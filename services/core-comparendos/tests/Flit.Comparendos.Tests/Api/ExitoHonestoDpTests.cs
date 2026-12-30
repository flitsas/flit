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
using FluentAssertions.Execution;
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SiUnaPersonaRegistraLaRespuestaDuranteLaConsulta_LaConsultaNoLaPisa(bool desaparece)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var numero = desaparece ? "FH-0051" : "FH-0052";
        var e = await PrepararAsync(numero);
        if (!desaparece)
        {
            await DesaparecerAsync(e);
            Presente(e.Nit, numero);
        }
        else
        {
            Ausente(e.Nit);
        }

        Task? ciclo = null;
        await api.EnDbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM comparendos.comparendo c JOIN comparendos.derecho_peticion d ON d.comparendo_id = c.id WHERE c.id = {e.ComparendoId} FOR UPDATE OF c, d", ct);
            ciclo = CicloAsync(e);
            var esperando = 0;
            for (var i = 0; i < 200 && esperando == 0; i++)
            {
                await Task.Delay(50, ct);
                esperando = await api.EnDbAsync(otra => otra.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").SingleAsync(ct));
            }

            esperando.Should().BePositive("la consulta llegó a este comparendo mientras la persona guardaba");
            await db.DerechosPeticion.Where(d => d.Id == e.DpId).ExecuteUpdateAsync(u => u.SetProperty(d => d.Estado, EstadoDp.Respondido).SetProperty(d => d.RespuestaSentido, SentidoRespuestaOt.Desfavorable)
                .SetProperty(d => d.RespuestaOrigen, OrigenRespuestaOt.Operador).SetProperty(d => d.RespuestaRadicadoOt, "OT-9"), ct);
            await tx.CommitAsync(ct);
            return true;
        }));
        await ciclo!;

        (await DpAsync(e)).Should().BeEquivalentTo(new { Estado = EstadoDp.Respondido, RespuestaSentido = SentidoRespuestaOt.Desfavorable, RespuestaOrigen = OrigenRespuestaOt.Operador, RespuestaRadicadoOt = "OT-9" });
        (await ComparendoAsync(e)).Activo.Should().Be(!desaparece, "lo demás de la consulta sí se guarda");
    }

    /// <summary>Cuatro comparendos con derecho de petición que la misma consulta va a cambiar: desde cinco los dejaría en revisión.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LaConsultaTomaLosComparendosEnElOrdenDeLasCartas_YNoSeTrabaConQuienGestionaUna(bool desaparecen)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var prefijo = desaparecen ? "FH-006" : "FH-007";
        var e = await PrepararAsync($"{prefijo}1");
        var numeros = Enumerable.Range(1, 4).Select(n => $"{prefijo}{n}").ToList();
        api.Fuente.Respuestas[$"SimitNit:{e.Nit}"] = () => RespuestaFuente.Exitosa([.. numeros.Select(n => Item(n))]);
        await CicloAsync(e);
        var ids = await api.EnDbAsync(async db =>
        {
            var modelo = await db.DerechosPeticion.AsNoTracking().SingleAsync(d => d.Id == e.DpId, ct);
            foreach (var id in await db.Comparendos.Where(c => c.TenantId == e.Empresa && c.Id != e.ComparendoId).Select(c => c.Id).ToListAsync(ct))
            {
                db.DerechosPeticion.Add(new DerechoPeticion
                {
                    Id = Guid.NewGuid(), TenantId = e.Empresa, ComparendoId = id, Radicado = $"DP-2026-{Guid.NewGuid():N}"[..20], OrganismoTransitoId = modelo.OrganismoTransitoId,
                    EstadoLegalAlRadicar = "EnTiempo", Estado = EstadoDp.Enviado, FechaRadicacion = modelo.FechaRadicacion, CreadoEn = DateTimeOffset.UtcNow,
                });
            }

            await db.SaveChangesAsync(ct);
            return await db.Comparendos.Where(c => c.TenantId == e.Empresa).OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(ct);
        });
        ids.Should().HaveCount(4);
        if (desaparecen)
        {
            // Se guardan otra vez, de uno en uno y al revés de sus ids: así los lee la consulta.
            var fotos = await api.EnDbAsync(db => db.ComparendoFuentes.AsNoTracking().Where(f => f.TenantId == e.Empresa).OrderByDescending(f => f.ComparendoId).ToListAsync(ct));
            fotos.Should().HaveCount(4);
            await api.EnDbAsync(db => db.ComparendoFuentes.Where(f => f.TenantId == e.Empresa).ExecuteDeleteAsync(ct));
            foreach (var foto in fotos)
            {
                await api.EnDbAsync(db =>
                {
                    db.ComparendoFuentes.Add(foto);
                    return db.SaveChangesAsync(ct);
                });
            }

            Ausente(e.Nit);
        }
        else
        {
            await DesaparecerAsync(e);
            // Vuelven en el orden contrario al de sus ids.
            var alReves = await api.EnDbAsync(db => db.Comparendos.Where(c => c.TenantId == e.Empresa).OrderByDescending(c => c.Id).Select(c => c.Numero).ToListAsync(ct));
            api.Fuente.Respuestas[$"SimitNit:{e.Nit}"] = () => RespuestaFuente.Exitosa([.. alReves.Select(n => Item(n))]);
        }

        Task? ciclo = null;
        await api.EnDbAsync(db => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM comparendos.comparendo c JOIN comparendos.derecho_peticion d ON d.comparendo_id = c.id WHERE c.id = {ids[0]} FOR UPDATE OF c, d", ct);
            ciclo = CicloAsync(e);
            var esperando = 0;
            for (var i = 0; i < 200 && esperando == 0; i++)
            {
                await Task.Delay(50, ct);
                esperando = await api.EnDbAsync(otra => otra.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'").SingleAsync(ct));
            }

            esperando.Should().BePositive("la consulta espera el primero");
            // Si la consulta ya tuviera alguno de los demás, esto fallaría en vez de esperar.
            var libres = await db.Database.SqlQuery<Guid>($"SELECT c.id AS \"Value\" FROM comparendos.comparendo c JOIN comparendos.derecho_peticion d ON d.comparendo_id = c.id WHERE c.id = ANY({ids}) ORDER BY c.id FOR UPDATE OF c, d SKIP LOCKED").ToListAsync(ct);
            libres.Should().HaveCount(4, "mientras espera no tiene ninguno tomado");
            await tx.CommitAsync(ct);
            return true;
        }));
        await ciclo!;

        (await api.EnDbAsync(db => db.Comparendos.CountAsync(c => c.TenantId == e.Empresa && c.Activo, ct))).Should().Be(desaparecen ? 0 : 4);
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
    [InlineData("referenciaProveedor", false)]
    [InlineData("coberturaPendiente", false)]
    [InlineData("desaparicionMasiva", false)]
    [InlineData("coberturaDeOtraRevision", false)]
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
                    ConsultaDeReferenciaProveedor = caso == "referenciaProveedor",
                    DesaparicionMasivaPendiente = caso == "desaparicionMasiva",
                    CoberturaProveedor = caso switch
                    {
                        "coberturaPendiente" => CoberturaCambioProveedor.Pendiente,
                        "coberturaDeOtraRevision" => CoberturaCambioProveedor.SoloRevisionActual,
                        _ => null,
                    },
                    RevisionProveedor = caso == "coberturaDeOtraRevision" ? Guid.NewGuid() : null,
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
    [InlineData(5, true)]
    [InlineData(4, false)]
    public async Task MismoProveedor_DesaparicionTotal_RespetaElUmbral(int cantidad, bool retenida)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string numero = "FH-41001";
        var e = await PrepararAsync(numero);
        await AgregarPresentesAsync(e, cantidad - 1, numero);
        var enlace = await CrearEnlaceAsync(e);

        Ausente(e.Nit);
        var log = await CicloConLogAsync(e);

        log.Resultado.Should().Be(ResultadoCiclo.Exitoso);
        log.DesaparicionMasivaPendiente.Should().Be(retenida);
        log.CantidadInactivadas.Should().Be(retenida ? 0 : cantidad);
        log.CantidadDpFavorableAutomatico.Should().Be(retenida ? 0 : 1);
        (await api.EnDbAsync(db => db.ComparendoFuentes.CountAsync(f => f.TenantId == e.Empresa && f.Presente))).Should().Be(retenida ? cantidad : 0);
        (await ComparendoAsync(e)).Activo.Should().Be(retenida);
        (await DpAsync(e)).Estado.Should().Be(retenida ? EstadoDp.Enviado : EstadoDp.Respondido);
        (await api.EnDbAsync(db => db.PortalEnlaces.AnyAsync(p => p.Id == enlace && p.RevocadoEn != null))).Should().Be(!retenida);
    }

    [Fact]
    public async Task DesaparicionMasiva_ReaparicionParcialMantieneElRestoEnRevision()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string numero = "FH-41002";
        var e = await PrepararAsync(numero);
        await AgregarPresentesAsync(e, 4, numero);

        Presente(e.Nit, "FH-41003");
        var apertura = await CicloConLogAsync(e);
        apertura.ComparendosEnRevisionPorAusencia.Should().HaveCount(5);
        var repetida = await CicloConLogAsync(e);
        repetida.DesaparicionMasivaPendiente.Should().BeTrue("repetir un comparendo nuevo no recupera ninguno del grupo original");
        repetida.ComparendosEnRevisionPorAusencia.Should().BeNull("la revisión ya está abierta en el primer log");

        Responder(e, "FH-41003", "FH-42000");
        var parcial = await CicloConLogAsync(e);
        parcial.DesaparicionMasivaPendiente.Should().BeTrue();
        parcial.CantidadInactivadas.Should().Be(0);
        (await EnRevisionAsync(apertura.Id)).Should().HaveCount(4);
        (await ComparendoAsync(e)).Activo.Should().BeTrue();
        (await DpAsync(e)).Estado.Should().Be(EstadoDp.Enviado);

        Responder(e, "FH-41003", "FH-42000", "FH-42001", "FH-42002");
        (await CicloConLogAsync(e)).CantidadInactivadas.Should().Be(0, "quedar por debajo del umbral no libera la revisión");
        (await EnRevisionAsync(apertura.Id)).Should().HaveCount(2);

        Responder(e, "FH-41003", numero, "FH-42000", "FH-42001", "FH-42002", "FH-42003");
        var completa = await CicloConLogAsync(e);
        completa.DesaparicionMasivaPendiente.Should().BeFalse();
        completa.CantidadInactivadas.Should().Be(0);
        (await EnRevisionAsync(apertura.Id)).Should().BeNull();
    }

    [Fact]
    public async Task DesaparicionMasiva_AceptarSoloAutorizaLosQueEstabanEnLaRevision()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string numero = "FH-41007";
        var e = await PrepararAsync(numero);
        await AgregarPresentesAsync(e, 4, numero);

        Presente(e.Nit, "FH-41008");
        var apertura = await CicloConLogAsync(e);
        await AceptarAsync(apertura.Id);

        Ausente(e.Nit);
        var aplicada = await CicloConLogAsync(e);
        aplicada.CantidadInactivadas.Should().Be(5);
        aplicada.DesaparicionMasivaPendiente.Should().BeTrue("queda un ausente que nadie ha revisado");
        aplicada.ComparendosEnRevisionPorAusencia.Should().HaveCount(1);
        (await EnRevisionAsync(apertura.Id)).Should().BeNull();
        (await ActivoAsync(e, "FH-41008")).Should().BeTrue();

        (await CicloConLogAsync(e)).CantidadInactivadas.Should().Be(0, "tampoco se inactiva en la corrida siguiente");
        (await ActivoAsync(e, "FH-41008")).Should().BeTrue();

        await AceptarAsync(aplicada.Id);
        var final = await CicloConLogAsync(e);
        final.CantidadInactivadas.Should().Be(1);
        final.DesaparicionMasivaPendiente.Should().BeFalse();
        (await ActivoAsync(e, "FH-41008")).Should().BeFalse();
    }

    [Fact]
    public async Task DesaparicionMasiva_AceptadoQueReapareceNoSeInactiva()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string numero = "FH-41009";
        var e = await PrepararAsync(numero);
        await AgregarPresentesAsync(e, 4, numero);

        Ausente(e.Nit);
        var apertura = await CicloConLogAsync(e);
        await AceptarAsync(apertura.Id);

        Responder(e, numero);
        var aplicada = await CicloConLogAsync(e);
        aplicada.CantidadInactivadas.Should().Be(4);
        aplicada.DesaparicionMasivaPendiente.Should().BeFalse();
        (await ActivoAsync(e, numero)).Should().BeTrue();
        (await EnRevisionAsync(apertura.Id)).Should().BeNull();
    }

    [Fact]
    public async Task DesaparicionMasiva_CambioDeProveedorNoLiberaLaRevisionAbierta()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string numero = "FH-41010";
        var e = await PrepararAsync(numero);
        await AgregarPresentesAsync(e, 4, numero);

        Ausente(e.Nit);
        var apertura = await CicloConLogAsync(e);
        apertura.ComparendosEnRevisionPorAusencia.Should().HaveCount(5);
        await GuardarProveedorAsync(e.Empresa, "smartcloud");

        Responder(e, numero);
        var referencia = await CicloConLogAsync(e);
        referencia.ConsultaDeReferenciaProveedor.Should().BeTrue();

        var reabierta = await CicloConLogAsync(e);
        reabierta.CantidadInactivadas.Should().Be(0, "nadie aceptó la revisión abierta con el proveedor anterior");
        reabierta.DesaparicionMasivaPendiente.Should().BeTrue();
        reabierta.ComparendosEnRevisionPorAusencia.Should().HaveCount(4);
        (await EnRevisionAsync(apertura.Id)).Should().BeNull();

        await AceptarAsync(reabierta.Id);
        (await CicloConLogAsync(e)).CantidadInactivadas.Should().Be(4);
    }

    private void Responder(Escenario e, params string[] numeros)
    {
        var items = numeros.Select(n => Item(n)).ToList();
        api.Fuente.Respuestas[$"SimitNit:{e.Nit}"] = () => RespuestaFuente.Exitosa(items);
    }

    private Task<Guid[]?> EnRevisionAsync(Guid logId) =>
        api.EnDbAsync(db => db.LogMigracion.Where(l => l.Id == logId).Select(l => l.ComparendosEnRevisionPorAusencia).SingleAsync());

    private Task<bool> ActivoAsync(Escenario e, string numero) =>
        api.EnDbAsync(db => db.Comparendos.Where(c => c.TenantId == e.Empresa && c.Numero == numero).Select(c => c.Activo).SingleAsync());

    private async Task AceptarAsync(Guid logId)
    {
        using var admin = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));
        using var respuesta = await admin.PostAsync($"{Base}/admin/log-migracion/{logId}/aceptar-ausencias", null, TestContext.Current.CancellationToken);
        respuesta.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task DesaparicionMasiva_AceptacionSoloSuperAdmin_HabilitaLaProximaConsultaCompleta()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string numero = "FH-41004";
        var e = await PrepararAsync(numero);
        await AgregarPresentesAsync(e, 4, numero);
        var enlace = await CrearEnlaceAsync(e);
        Ausente(e.Nit);
        var apertura = await CicloConLogAsync(e);
        var ruta = $"{Base}/admin/log-migracion/{apertura.Id}/aceptar-ausencias";
        var ct = TestContext.Current.CancellationToken;

        using var gestora = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.MonitoreoGestionar]));
        using var denegada = await gestora.PostAsync(ruta, null, ct);
        denegada.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var admin = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));
        var pagina = await admin.GetFromJsonAsync<JsonElement>($"{Base}/admin/log-migracion?ciclo={apertura.CicloId}", ct);
        var registro = pagina.GetProperty("items")[0];
        registro.GetProperty("id").GetGuid().Should().Be(apertura.Id);
        registro.GetProperty("desaparicionMasivaPendiente").GetBoolean().Should().BeTrue();
        registro.GetProperty("revisionAusenciasAbierta").GetBoolean().Should().BeTrue();
        registro.GetProperty("ausentes").GetInt32().Should().Be(5);

        var rutaDetalle = $"{Base}/admin/log-migracion/{apertura.Id}/ausencias";
        using var detalleDenegado = await gestora.GetAsync(rutaDetalle, ct);
        detalleDenegado.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var detalle = await admin.GetFromJsonAsync<JsonElement>(rutaDetalle, ct);
        detalle.GetProperty("total").GetInt32().Should().Be(5);
        var retenidos = apertura.ComparendosEnRevisionPorAusencia!;
        var esperados = await api.EnDbAsync(db => db.Comparendos.Where(c => retenidos.Contains(c.Id))
            .OrderBy(c => c.NumeroNormalizado).Select(c => new { c.Numero, c.Placa, c.ValorTotal }).ToListAsync());
        detalle.GetProperty("items").EnumerateArray()
            .Select(i => new { Numero = i.GetProperty("numero").GetString()!, Placa = i.GetProperty("placa").GetString(),
                ValorTotal = i.GetProperty("valor").ValueKind == JsonValueKind.Null ? (decimal?)null : i.GetProperty("valor").GetDecimal() })
            .Should().Equal(esperados);
        using var aprobada = await admin.PostAsync(ruta, null, ct);
        aprobada.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var repetida = await admin.PostAsync(ruta, null, ct);
        repetida.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var referencia = apertura.Id.ToString();
        (await api.EnDbAsync(db => db.AuditoriasConfiguracion.CountAsync(a => a.EntidadId == referencia && a.Accion == "ACEPTAR_AUSENCIAS"))).Should().Be(1);

        api.Fuente.Respuestas[$"SimitNit:{e.Nit}"] = () => RespuestaFuente.Error(TipoErrorFuente.Red, "Fuente no disponible.");
        (await CicloConLogAsync(e)).Resultado.Should().Be(ResultadoCiclo.Parcial);
        (await ComparendoAsync(e)).Activo.Should().BeTrue();
        (await DpAsync(e)).Estado.Should().Be(EstadoDp.Enviado);

        Ausente(e.Nit);
        var aplicadas = await CicloConLogAsync(e);
        aplicadas.DesaparicionMasivaPendiente.Should().BeFalse();
        aplicadas.CantidadInactivadas.Should().Be(5);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar);
        (await api.EnDbAsync(db => db.PortalEnlaces.AnyAsync(p => p.Id == enlace && p.RevocadoEn != null))).Should().BeTrue();
        (await api.EnDbAsync(db => db.LogMigracion.Where(l => l.Id == apertura.Id).Select(l => l.ComparendosEnRevisionPorAusencia).SingleAsync())).Should().BeNull();
        using var detalleResuelto = await admin.GetAsync(rutaDetalle, ct);
        detalleResuelto.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task DesaparicionMasiva_NoConfirmaDpPrevioNiAdelantaVerificacionDePago()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-41005");
        await DesaparecerAsync(e);
        await AgregarPresentesAsync(e, 5);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar);

        using var cliente = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.BandejaVer]));
        async Task<DateTimeOffset> VerificacionAlAsync()
        {
            var detalle = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", TestContext.Current.CancellationToken);
            return detalle.GetProperty("dp").GetProperty("verificacionPagoAl").GetDateTimeOffset();
        }

        var antes = await VerificacionAlAsync();
        api.Reloj.Hoy(Dia0.AddDays(4));
        Ausente(e.Nit);
        (await CicloConLogAsync(e)).DesaparicionMasivaPendiente.Should().BeTrue();

        (await ConfirmarAsync(e)).Should().Be(new ConfirmacionDp.Resultado(0, 0, 1));
        (await VerificacionAlAsync()).Should().Be(antes);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar);
    }

    [Fact]
    public async Task CambioDeProveedor_TienePrioridadSobreDesaparicionMasiva()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string numero = "FH-41006";
        var e = await PrepararAsync(numero);
        await AgregarPresentesAsync(e, 4, numero);
        await GuardarProveedorAsync(e.Empresa, "smartcloud");

        Ausente(e.Nit);
        var log = await CicloConLogAsync(e);

        log.CoberturaProveedor.Should().Be(CoberturaCambioProveedor.Pendiente);
        log.DesaparicionMasivaPendiente.Should().BeFalse();
        log.ComparendosEnRevisionPorAusencia.Should().BeNull();
        (await ComparendoAsync(e)).Activo.Should().BeTrue();
        (await DpAsync(e)).Estado.Should().Be(EstadoDp.Enviado);
    }

    private async Task AgregarPresentesAsync(Escenario e, int cantidad, params string[] numerosPrevios)
    {
        var items = numerosPrevios.Concat(Enumerable.Range(42000, cantidad).Select(n => $"FH-{n}")).Select(n => Item(n)).ToList();
        api.Fuente.Respuestas[$"SimitNit:{e.Nit}"] = () => RespuestaFuente.Exitosa(items);
        await CicloAsync(e);
    }

    private async Task<LogMigracion> CicloConLogAsync(Escenario e)
    {
        var ciclo = await api.CicloAsync(CanalIngesta.SimitNit, e.Empresa);
        return await api.EnDbAsync(db => db.LogMigracion.SingleAsync(l => l.CicloId == ciclo));
    }

    [Theory]
    [InlineData("verifik_simit", "smartcloud")]
    [InlineData("smartcloud", "verifik_simit")]
    public async Task CambioDeProveedor_DosVacios_ConservanPresenciaPortalYDp(string anterior, string nuevo)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-F502");
        await GuardarProveedorAsync(e.Empresa, anterior);
        await CicloAsync(e);
        var enlaceId = await CrearEnlaceAsync(e);
        await GuardarProveedorAsync(e.Empresa, nuevo);
        api.Fuente.Respuestas[$"SimitNit:{e.Nit}"] = () => RespuestaFuente.Error(TipoErrorFuente.Red, "Fuente no disponible.");
        await CicloAsync(e);

        await DesaparecerAsync(e);

        api.Fuente.ProveedorUsado[$"SimitNit:{e.Nit}"].Should().Be(nuevo);
        (await ComparendoAsync(e)).Activo.Should().BeTrue("la primera consulta completa con el nuevo proveedor no prueba ausencias");
        (await DpAsync(e)).Estado.Should().Be(EstadoDp.Enviado);
        (await api.EnDbAsync(db => db.ComparendoFuentes.Where(f => f.ComparendoId == e.ComparendoId).Select(f => f.Presente).SingleAsync())).Should().BeTrue();
        (await api.EnDbAsync(db => db.PortalEnlaces.Where(p => p.Id == enlaceId).Select(p => p.RevocadoEn).SingleAsync())).Should().BeNull();

        await GuardarProveedorAsync(e.Empresa, nuevo, hora: "08:00");
        await CicloAsync(e);

        (await ComparendoAsync(e)).Activo.Should().BeTrue("dos respuestas vacías no acreditan cobertura");
        (await DpAsync(e)).Estado.Should().Be(EstadoDp.Enviado);
        (await api.EnDbAsync(db => db.PortalEnlaces.Where(p => p.Id == enlaceId).Select(p => p.RevocadoEn).SingleAsync())).Should().BeNull();

        Presente(e.Nit, "FH-NUEVO");
        await CicloAsync(e);
        await DesaparecerAsync(e);
        (await ComparendoAsync(e)).Activo.Should().BeTrue("un comparendo nuevo tampoco acredita cobertura histórica");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CambioDeProveedor_RevisionPendiente_NoAcreditaLaSiguienteAunqueReporteLoMismo(bool volverAlInicial)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        const string historico = "FH-HISTORICO";
        const string nuevo = "FH-SIN-COBERTURA";
        var e = await PrepararAsync(historico);
        var enlace = await CrearEnlaceAsync(e);
        await GuardarProveedorAsync(e.Empresa, "verifik_simit");
        await CicloAsync(e);

        await GuardarProveedorAsync(e.Empresa, "smartcloud");
        Presente(e.Nit, nuevo);
        await CicloAsync(e);
        (await api.EnDbAsync(db => db.Comparendos.AnyAsync(c => c.TenantId == e.Empresa && c.Numero == nuevo))).Should().BeTrue();

        if (volverAlInicial)
        {
            await GuardarProveedorAsync(e.Empresa, "verifik_simit");
            Presente(e.Nit, historico);
            await CicloAsync(e);
        }

        await GuardarProveedorAsync(e.Empresa, volverAlInicial ? "smartcloud" : "otra");
        Presente(e.Nit, nuevo);
        await CicloAsync(e);
        await CicloAsync(e);

        using var assertions = new AssertionScope();
        (await ComparendoAsync(e)).Activo.Should().BeTrue();
        (await api.EnDbAsync(db => db.PortalEnlaces.Where(p => p.Id == enlace).Select(p => p.RevocadoEn).SingleAsync())).Should().BeNull();
        (await DpAsync(e)).Estado.Should().Be(EstadoDp.Enviado);
    }

    [Fact]
    public async Task CambioDeProveedor_TrasDosVacios_UnaCoincidenciaHabilitaAusenciasPosteriores()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-F506");
        await GuardarProveedorAsync(e.Empresa, "verifik_simit");
        api.Fuente.Respuestas[$"SimitNit:{e.Nit}"] = () => RespuestaFuente.Exitosa([Item("FH-F506"), Item("FH-CONOCIDO")]);
        await CicloAsync(e);

        await GuardarProveedorAsync(e.Empresa, "smartcloud");
        await DesaparecerAsync(e);
        await CicloAsync(e);
        (await ComparendoAsync(e)).Activo.Should().BeTrue();

        var conDv = Flit.Comparendos.Domain.Identificadores.Nit.Variantes(e.Nit)[1];
        api.Fuente.Respuestas[$"SimitNit:{conDv}"] = () => RespuestaFuente.Error(TipoErrorFuente.Red, "No disponible.");
        Presente(e.Nit, "FH-CONOCIDO");
        await CicloAsync(e);
        api.Fuente.Respuestas.TryRemove($"SimitNit:{conDv}", out _);
        await DesaparecerAsync(e);
        (await ComparendoAsync(e)).Activo.Should().BeTrue("una coincidencia en una consulta parcial no acredita cobertura");

        Presente(e.Nit, "FH-CONOCIDO");
        await CicloAsync(e);
        (await ComparendoAsync(e)).Activo.Should().BeTrue("la consulta que demuestra cobertura establece la referencia");
        await CicloAsync(e);
        (await ComparendoAsync(e)).Activo.Should().BeFalse();
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar);

        api.Reloj.Hoy(Dia0.AddDays(4));
        await CicloAsync(e);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar, "segunda consulta");
        await CicloAsync(e);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.Favorable, "tercera consulta");
    }

    [Fact]
    public async Task CambioDeProveedor_SinComparendosPrevios_ReconciliaLosNuevosDesdeLaPrimeraCompleta()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await EmpresaAsync(api, dp: true);
        const string nit = "900888776";
        using var cliente = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar]));
        (await cliente.PostAsJsonAsync($"{Base}/monitoreo/nits", new { numero = nit }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        await api.ConfigurarConsultasAsync();
        await GuardarProveedorAsync(empresa, "verifik_simit");
        await GuardarProveedorAsync(empresa, "smartcloud");
        var conDv = Flit.Comparendos.Domain.Identificadores.Nit.Variantes(nit)[1];
        api.Fuente.Respuestas[$"SimitNit:{conDv}"] = () => RespuestaFuente.Error(TipoErrorFuente.Red, "No disponible.");
        Presente(nit, "FH-F507");
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        api.Fuente.Respuestas.TryRemove($"SimitNit:{conDv}", out _);
        Ausente(nit);
        await api.CicloAsync(CanalIngesta.SimitNit, empresa);

        (await api.EnDbAsync(db => db.Comparendos.Where(c => c.TenantId == empresa).Select(c => c.Activo).SingleAsync())).Should().BeFalse(
            "el registro ingresó con el mismo proveedor y no pertenece al conjunto que hay que proteger");
    }

    [Fact]
    public async Task CambioDeProveedor_SinCoincidencia_NoConfirmaUnDpPrevio()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-F503");
        await GuardarProveedorAsync(e.Empresa, "verifik_simit");
        await CicloAsync(e);
        await DesaparecerAsync(e);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar);

        api.Reloj.Hoy(Dia0.AddDays(4));
        await GuardarProveedorAsync(e.Empresa, "smartcloud");
        await CicloAsync(e);

        (await ConfirmarAsync(e)).Should().Be(new ConfirmacionDp.Resultado(0, 0, 1));
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar);

        await CicloAsync(e);
        (await ConfirmarAsync(e)).Should().Be(new ConfirmacionDp.Resultado(0, 0, 1), "los vacíos no verifican el DP del proveedor anterior");
    }

    [Fact]
    public async Task CambioDeProveedor_SinCoincidencia_NoAdelantaLaVerificacionDePago()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-F505");
        await GuardarProveedorAsync(e.Empresa, "verifik_simit");
        await CicloAsync(e);
        await DesaparecerAsync(e);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar);

        using var cliente = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.BandejaVer]));
        async Task<DateTimeOffset> VerificacionAlAsync()
        {
            var detalle = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", TestContext.Current.CancellationToken);
            return detalle.GetProperty("dp").GetProperty("verificacionPagoAl").GetDateTimeOffset();
        }

        var antes = await VerificacionAlAsync();
        api.Reloj.Hoy(Dia0.AddDays(4));
        await GuardarProveedorAsync(e.Empresa, "smartcloud");
        await CicloAsync(e);

        (await VerificacionAlAsync()).Should().Be(antes, "el primer resultado del proveedor nuevo no verifica la ausencia");

        api.Reloj.Hoy(Dia0.AddDays(5));
        await CicloAsync(e);
        (await VerificacionAlAsync()).Should().Be(antes, "otro vacío tampoco verifica la ausencia");
    }

    [Fact]
    public async Task CambioDeProveedor_DuranteLaConsulta_DescartaLaRespuestaAnterior()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var e = await PrepararAsync("FH-F504");
        await GuardarProveedorAsync(e.Empresa, "verifik_simit");
        await CicloAsync(e);
        Ausente(e.Nit);

        var consultaIniciada = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var puedeResponder = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.Fuente.AntesDeResponderAsync = async (clave, ct) =>
        {
            if (clave.Clave != e.Nit)
                return;
            consultaIniciada.SetResult();
            await puedeResponder.Task.WaitAsync(ct);
        };
        var cicloEnCurso = api.CicloAsync(CanalIngesta.SimitNit, e.Empresa);
        try
        {
            await consultaIniciada.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            await GuardarProveedorAsync(e.Empresa, "smartcloud");
        }
        finally
        {
            puedeResponder.TrySetResult();
            api.Fuente.AntesDeResponderAsync = null;
            await cicloEnCurso;
        }

        var ciclo = await cicloEnCurso;
        (await ComparendoAsync(e)).Activo.Should().BeTrue();
        (await DpAsync(e)).Estado.Should().Be(EstadoDp.Enviado);
        (await api.EnDbAsync(db => db.LogMigracion.Where(l => l.CicloId == ciclo).Select(l => l.Resultado).SingleAsync()))
            .Should().Be(ResultadoCiclo.Fallido);
    }

    private async Task<Guid> CrearEnlaceAsync(Escenario e)
    {
        var enlaceId = Guid.NewGuid();
        await api.EnDbAsync(async db =>
        {
            db.PortalEnlaces.Add(new PortalEnlace
            {
                Id = enlaceId, ComparendoId = e.ComparendoId, TenantId = e.Empresa,
                ContraventorDocumento = "000000", TokenHash = enlaceId.ToString("N"),
                CreadoEn = DateTimeOffset.UtcNow, ExpiraEn = DateTimeOffset.UtcNow.AddDays(30),
            });
            await db.SaveChangesAsync();
        });
        return enlaceId;
    }

    private async Task GuardarProveedorAsync(Guid empresa, string proveedor, string hora = "07:00")
    {
        using var admin = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));
        using var respuesta = await admin.PutAsJsonAsync($"{Base}/admin/empresas/{empresa}/consultas/canales/SimitNit",
            new { encendido = true, proveedor, modo = "HorasFijas", horas = new[] { hora } }, TestContext.Current.CancellationToken);
        respuesta.EnsureSuccessStatusCode();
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
    public async Task HU15031_RespuestaDelOrganismo_ReemplazaALaAutomatica_YSoloLaAnulaUnAdministrador()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0007");
        await DesaparecerAsync(e);
        var cliente = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpResponder, Permisos.BandejaVer]));

        var antes = await cliente.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", ct);
        antes.GetProperty("dp").GetProperty("puedeRegistrarRespuesta").GetBoolean().Should().BeTrue();
        antes.GetProperty("dp").GetProperty("puedeAnularRespuesta").GetBoolean().Should().BeFalse("la automática no se anula, se reemplaza");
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
        despues.GetProperty("dp").GetProperty("puedeAnularRespuesta").GetBoolean().Should().BeTrue();
        // La gestora no la edita ni la anula (HU #15207: solo administración).
        (await cliente.PostAsync($"{Base}/comparendos/{e.ComparendoId}/dp/respuesta", Respuesta("Favorable"), ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await cliente.PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/anular-respuesta", new { motivo = "error" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Lo que registró una persona no lo revierte la reaparición.
        api.Reloj.Hoy(Dia0.AddDays(1));
        Presente(e.Nit, "FH-0007");
        await CicloAsync(e);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.Desfavorable);

        // El administrador la anula: vuelve a esperar respuesta y la gestora puede registrar la correcta.
        var admin = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpAnular]));
        (await admin.PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/anular-respuesta", new { motivo = "Se registró el sentido equivocado" }, ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DpAsync(e)).Estado.Should().Be(EstadoDp.Enviado);
        (await cliente.PostAsync($"{Base}/comparendos/{e.ComparendoId}/dp/respuesta", Respuesta("Favorable", "2026-10-10"), ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.Favorable);
    }

    /// <summary>
    /// HU #15206 · regresión GFQ391 (DEV): DP por confirmar mientras una fuente sigue trayendo el comparendo. Las consultas
    /// en que apareció no prueban nada: evidencia vacía, el detalle en 0 y «sigue apareciendo».
    /// </summary>
    [Fact]
    public async Task HU15206_GFQ391_PorConfirmarConFuentePresente_NoCuentaConsultas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0391");
        await DesaparecerAsync(e);
        await CicloAsync(e);
        var desde = (await DpAsync(e)).RespuestaRegistradaEn!.Value;
        (await api.EnDbAsync(db => ConfirmacionDp.ConsultasQueCuentanAsync(db, e.ComparendoId, e.Empresa, desde, ct)))
            .Should().ContainSingle().Which.Cantidad.Should().Be(2, "las dos consultas en que no apareció sí cuentan");

        await api.EnDbAsync(db => db.ComparendoFuentes.Where(f => f.ComparendoId == e.ComparendoId)
            .ExecuteUpdateAsync(u => u.SetProperty(f => f.Presente, true).SetProperty(f => f.AusenteDesde, (DateTimeOffset?)null), ct));

        (await api.EnDbAsync(db => ConfirmacionDp.ConsultasQueCuentanAsync(db, e.ComparendoId, e.Empresa, desde, ct))).Should().BeEmpty();
        var conf = (await api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.BandejaVer]))
            .GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", ct)).GetProperty("dp").GetProperty("confirmacion");
        conf.GetProperty("consultas").GetInt32().Should().Be(0);
        conf.GetProperty("sigueApareciendo").GetBoolean().Should().BeTrue();
        (await ConfirmarAsync(e)).Confirmados.Should().Be(0);
    }

    [Fact]
    public async Task HU15206_ConsultaDeLaMismaClaveAntesDeQueDejaraDeAparecer_NoCuenta()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0392");
        await DesaparecerAsync(e);
        await CicloAsync(e);
        var desde = (await DpAsync(e)).RespuestaRegistradaEn!.Value;
        // La clave dejó de aparecer justo en la segunda consulta: la primera es anterior y no cuenta; la segunda sí (>=).
        var finSegunda = await api.EnDbAsync(db => db.LogMigracion.Where(l => l.TenantId == e.Empresa).MaxAsync(l => l.FinEn, ct));
        await api.EnDbAsync(db => db.ComparendoFuentes.Where(f => f.ComparendoId == e.ComparendoId)
            .ExecuteUpdateAsync(u => u.SetProperty(f => f.AusenteDesde, finSegunda), ct));

        (await api.EnDbAsync(db => ConfirmacionDp.ConsultasQueCuentanAsync(db, e.ComparendoId, e.Empresa, desde, ct)))
            .Should().ContainSingle().Which.Cantidad.Should().Be(1);
        var conf = (await api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.BandejaVer]))
            .GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", ct)).GetProperty("dp").GetProperty("confirmacion");
        (conf.GetProperty("consultas").GetInt32(), conf.GetProperty("sigueApareciendo").GetBoolean()).Should().Be((1, false));
    }

    [Fact]
    public async Task HU15207_AnularRespuesta_PermisosMotivoYVuelveAEnviado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0401");
        var url = $"{Base}/comparendos/{e.ComparendoId}/dp/anular-respuesta";
        var admin = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpAnular, Permisos.BandejaVer]));
        (await admin.PostAsJsonAsync(url, new { motivo = "nada registrado" }, ct)).StatusCode.Should().Be(HttpStatusCode.Conflict, "todavía no hay respuesta");

        var gestora = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpResponder]));
        (await gestora.PostAsync($"{Base}/comparendos/{e.ComparendoId}/dp/respuesta", Respuesta("Favorable"), ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var registrada = await DpAsync(e);

        (await gestora.PostAsJsonAsync(url, new { motivo = "error" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "la gestora no tiene dp.anular");
        var super = api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [Permisos.DpAnular], SuperAdmin: true));
        (await super.PostAsJsonAsync(url, new { motivo = "error" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "superadmin en solo lectura");
        // Otra empresa CON derechos de petición (sin la capacidad la cortaría antes, con 403): llega al filtro por empresa.
        var otraEmpresa = api.Cliente(new UsuarioDePrueba(await EmpresaAsync(api, dp: true), [Permisos.DpAnular]));
        (await otraEmpresa.PostAsJsonAsync(url, new { motivo = "error" }, ct)).StatusCode.Should().Be(HttpStatusCode.NotFound, "el comparendo no es de su empresa");
        (await admin.PostAsJsonAsync(url, new { motivo = "  " }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await admin.PostAsJsonAsync(url, new { motivo = new string('x', 201) }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await DpAsync(e)).Estado.Should().Be(EstadoDp.Respondido, "nada de lo anterior la tocó");

        var r = await admin.PostAsJsonAsync(url, new { motivo = "Era la respuesta de otro comparendo" }, ct);
        r.StatusCode.Should().Be(HttpStatusCode.NoContent, await r.Content.ReadAsStringAsync(ct));

        var dp = await DpAsync(e);
        using (new AssertionScope())
        {
            dp.Estado.Should().Be(EstadoDp.Enviado, "sigue apareciendo en la fuente");
            (dp.RespuestaSentido, dp.RespuestaOrigen, dp.RespuestaRadicadoOt, dp.RespuestaFecha, dp.RespuestaArchivoId).Should()
                .Be(((SentidoRespuestaOt?)null, (OrigenRespuestaOt?)null, (string?)null, (DateOnly?)null, (Guid?)null));
            (dp.RespuestaRegistradaEn, dp.RespuestaRegistradaPor, dp.ConfirmadaEn).Should().Be(((DateTimeOffset?)null, (Guid?)null, (DateTimeOffset?)null));
            dp.Radicado.Should().Be(registrada.Radicado);
            (await ComparendoAsync(e)).EstadoGestion.Should().Be(EstadoGestion.DpEnviado);
        }
        var evento = await api.EnDbAsync(db => db.Timeline.AsNoTracking().SingleAsync(t => t.ComparendoId == e.ComparendoId && t.Tipo == TipoEventoTimeline.DpRespuestaAnulada, ct));
        evento.Descripcion.Should().Contain("Era la respuesta de otro comparendo").And.Contain("OT-2026-77");
        evento.Datos.Should().Contain(registrada.RespuestaArchivoId!.Value.ToString());
        var auditoria = await api.EnDbAsync(db => db.AuditoriasConfiguracion.AsNoTracking()
            .SingleAsync(a => a.Entidad == "derecho_peticion" && a.EntidadId == e.DpId.ToString() && a.Accion == "anular_respuesta", ct));
        auditoria.Cambios.Should().Contain("OT-2026-77").And.Contain("Era la respuesta de otro comparendo");

        var detalle = (await admin.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", ct)).GetProperty("dp");
        (detalle.GetProperty("puedeAnularRespuesta").GetBoolean(), detalle.GetProperty("puedeRegistrarRespuesta").GetBoolean()).Should().Be((false, true));
        (await admin.PostAsJsonAsync(url, new { motivo = "otra vez" }, ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task HU15207_AnularRespuesta_SinFuentesPresentes_VuelvePorConfirmarEnCero()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0402");
        await DesaparecerAsync(e);
        await CicloAsync(e);
        var gestora = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpResponder, Permisos.BandejaVer]));
        (await gestora.PostAsync($"{Base}/comparendos/{e.ComparendoId}/dp/respuesta", Respuesta("Desfavorable"), ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(5);
        var admin = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpAnular]));
        (await admin.PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/anular-respuesta", new { motivo = "Sentido mal leído" }, ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var dp = await DpAsync(e);
        (dp.Estado, dp.RespuestaSentido, dp.RespuestaOrigen, dp.RespuestaRegistradaEn, dp.RespuestaArchivoId).Should()
            .Be((EstadoDp.Respondido, SentidoRespuestaOt.FavorablePorConfirmar, OrigenRespuestaOt.AutomaticaDesaparicion, api.Reloj.Ahora, (Guid?)null));
        (await ComparendoAsync(e)).EstadoGestion.Should().Be(EstadoGestion.RespuestaOt);
        var conf = (await gestora.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", ct)).GetProperty("dp").GetProperty("confirmacion");
        conf.GetProperty("consultas").GetInt32().Should().Be(0, "el conteo arranca al anular");
        (await ConfirmarAsync(e)).Confirmados.Should().Be(0);
        (await EventosAsync(e)).Should().Contain([TipoEventoTimeline.DpRespuestaAnulada, TipoEventoTimeline.DpFavorablePorConfirmar]);
    }

    [Fact]
    public async Task HU15207_AnularRespuesta_SinFuentesPeroConPago_QuedaEnviado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0404");
        await DesaparecerAsync(e);
        var gestora = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpResponder, Permisos.PagosRegistrar]));
        (await gestora.PostAsync($"{Base}/comparendos/{e.ComparendoId}/dp/respuesta", Respuesta("Desfavorable"), ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var pago = new MultipartFormDataContent { { new StringContent("BC"), "tipo" }, { new StringContent("604100"), "valor" }, { new StringContent("2026-10-09"), "fecha" } };
        (await gestora.PostAsync($"{Base}/comparendos/{e.ComparendoId}/pago", pago, ct)).EnsureSuccessStatusCode();

        var admin = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpAnular]));
        (await admin.PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/anular-respuesta", new { motivo = "Sentido mal leído" }, ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var dp = await DpAsync(e);
        (dp.Estado, dp.RespuestaSentido).Should().Be((EstadoDp.Enviado, (SentidoRespuestaOt?)null), "lo pagado no es un éxito del DP");
    }

    [Fact]
    public async Task HU15207_AnularRespuesta_SinFilasDeFuente_QuedaEnviado()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0405");
        var gestora = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpResponder]));
        (await gestora.PostAsync($"{Base}/comparendos/{e.ComparendoId}/dp/respuesta", Respuesta("Favorable"), ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        // Sin ninguna fuente no hay evidencia de que haya desaparecido: no se deduce un favorable.
        await api.EnDbAsync(db => db.ComparendoFuentes.Where(f => f.ComparendoId == e.ComparendoId).ExecuteDeleteAsync(ct));

        var admin = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpAnular]));
        (await admin.PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/anular-respuesta", new { motivo = "Respuesta equivocada" }, ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var dp = await DpAsync(e);
        (dp.Estado, dp.RespuestaSentido, dp.RespuestaOrigen).Should().Be((EstadoDp.Enviado, (SentidoRespuestaOt?)null, (OrigenRespuestaOt?)null));
        (await ComparendoAsync(e)).EstadoGestion.Should().Be(EstadoGestion.DpEnviado);
    }

    [Fact]
    public async Task HU15207_AnularConfirmacionManual_VuelvePorConfirmarSinQuienNiMotivo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0406");
        await DesaparecerAsync(e);
        var gestora = new UsuarioDePrueba(e.Empresa, [Permisos.DpResponder]);
        (await api.Cliente(gestora).PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/confirmar", new { motivo = "El organismo confirmó por teléfono" }, ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DpAsync(e)).ConfirmadaPor.Should().Be(gestora.Id);

        api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(5);
        var admin = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpAnular]));
        var r = await admin.PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/anular-confirmacion", new { motivo = "La llamada no era del organismo" }, ct);
        r.StatusCode.Should().Be(HttpStatusCode.NoContent, await r.Content.ReadAsStringAsync(ct));

        var dp = await DpAsync(e);
        (dp.Estado, dp.RespuestaSentido, dp.RespuestaOrigen, dp.ConfirmadaEn, dp.ConfirmadaPor, dp.ConfirmacionMotivo, dp.RespuestaRegistradaEn).Should()
            .Be((EstadoDp.Respondido, SentidoRespuestaOt.FavorablePorConfirmar, OrigenRespuestaOt.AutomaticaDesaparicion, (DateTimeOffset?)null, (Guid?)null, (string?)null, api.Reloj.Ahora));
        (await api.EnDbAsync(db => db.AuditoriasConfiguracion.AsNoTracking().SingleAsync(a => a.EntidadId == e.DpId.ToString() && a.Accion == "anular_confirmacion", ct)))
            .Cambios.Should().Contain(gestora.Id.ToString()).And.Contain("El organismo confirmó por teléfono");
    }

    /// <summary>HU #15206: una clave ausente suma consultas, pero otra fuente que todavía lo trae deja el contador en 0.</summary>
    [Fact]
    public async Task HU15206_FuentesMixtas_UnaPresente_DetalleEnCeroYSigueApareciendo()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0407");
        await DesaparecerAsync(e);
        await CicloAsync(e);
        await api.EnDbAsync(async db =>
        {
            var ausente = await db.ComparendoFuentes.AsNoTracking().SingleAsync(f => f.ComparendoId == e.ComparendoId, ct);
            db.ComparendoFuentes.Add(new ComparendoFuente
            {
                Id = Guid.NewGuid(), TenantId = e.Empresa, ComparendoId = e.ComparendoId, Canal = CanalIngesta.MunicipalNit,
                IdentificacionMonitoreadaId = ausente.IdentificacionMonitoreadaId, MunicipioCodigo = "05001", Presente = true,
                PrimeraVezEn = api.Reloj.Ahora, UltimaVezVistaEn = api.Reloj.Ahora, UltimoCicloId = ausente.UltimoCicloId,
            });
            await db.SaveChangesAsync(ct);
        });
        var desde = (await DpAsync(e)).RespuestaRegistradaEn!.Value;
        (await api.EnDbAsync(db => ConfirmacionDp.ConsultasQueCuentanAsync(db, e.ComparendoId, e.Empresa, desde, ct)))
            .Should().ContainSingle().Which.Cantidad.Should().Be(2, "la clave ausente sí suma");

        var conf = (await api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.BandejaVer]))
            .GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", ct)).GetProperty("dp").GetProperty("confirmacion");
        (conf.GetProperty("consultas").GetInt32(), conf.GetProperty("sigueApareciendo").GetBoolean()).Should().Be((0, true));
        (await ConfirmarAsync(e)).Confirmados.Should().Be(0);
    }

    [Fact]
    public async Task HU15207_AnularConfirmacion_VuelvePorConfirmar_YNoSeReconfirmaConLasConsultasViejas()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var e = await PrepararAsync("FH-0403");
        await DesaparecerAsync(e);
        await CicloAsync(e);
        await CicloAsync(e);
        var confirmado = await DpAsync(e);
        (confirmado.RespuestaSentido, confirmado.ConfirmadaEn is null).Should().Be((SentidoRespuestaOt.Favorable, false));

        var admin = api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpAnular, Permisos.BandejaVer]));
        var url = $"{Base}/comparendos/{e.ComparendoId}/dp/anular-confirmacion";
        var detalle = (await admin.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", ct)).GetProperty("dp");
        (detalle.GetProperty("puedeAnularConfirmacion").GetBoolean(), detalle.GetProperty("puedeAnularRespuesta").GetBoolean()).Should().Be((true, false));
        (await admin.PostAsJsonAsync($"{Base}/comparendos/{e.ComparendoId}/dp/anular-respuesta", new { motivo = "x" }, ct)).StatusCode.Should().Be(HttpStatusCode.Conflict, "la automática no es respuesta de una persona");
        (await api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpResponder])).PostAsJsonAsync(url, new { motivo = "x" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.PostAsJsonAsync(url, new { motivo = "" }, ct)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [Permisos.DpAnular], SuperAdmin: true)).PostAsJsonAsync(url, new { motivo = "x" }, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        api.Reloj.Ahora = api.Reloj.Ahora.AddMinutes(5);
        var r = await admin.PostAsJsonAsync(url, new { motivo = "El organismo dice que sigue vigente" }, ct);
        r.StatusCode.Should().Be(HttpStatusCode.NoContent, await r.Content.ReadAsStringAsync(ct));

        var dp = await DpAsync(e);
        (dp.Estado, dp.RespuestaSentido, dp.RespuestaOrigen, dp.ConfirmadaEn, dp.ConfirmadaPor, dp.ConfirmacionMotivo, dp.RespuestaRegistradaEn).Should()
            .Be((EstadoDp.Respondido, SentidoRespuestaOt.FavorablePorConfirmar, OrigenRespuestaOt.AutomaticaDesaparicion, (DateTimeOffset?)null, (Guid?)null, (string?)null, api.Reloj.Ahora));
        (await ConfirmarAsync(e)).Confirmados.Should().Be(0, "las tres consultas de antes ya no cuentan");
        (await DpAsync(e)).RespuestaSentido.Should().Be(SentidoRespuestaOt.FavorablePorConfirmar);
        var conf = (await admin.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", ct)).GetProperty("dp").GetProperty("confirmacion");
        conf.GetProperty("consultas").GetInt32().Should().Be(0);
        (await EventosAsync(e)).Should().Contain(TipoEventoTimeline.DpConfirmacionAnulada);
        (await api.EnDbAsync(db => db.AuditoriasConfiguracion.AsNoTracking().SingleAsync(a => a.EntidadId == e.DpId.ToString() && a.Accion == "anular_confirmacion", ct)))
            .Cambios.Should().Contain(ConfirmacionDp.MotivoConfirmacion).And.Contain("El organismo dice que sigue vigente");
        (await admin.PostAsJsonAsync(url, new { motivo = "otra vez" }, ct)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // La siguiente consulta programada en que no aparece vuelve a sumar.
        await CicloAsync(e);
        (await admin.GetFromJsonAsync<JsonElement>($"{Base}/comparendos/{e.ComparendoId}", ct)).GetProperty("dp").GetProperty("confirmacion")
            .GetProperty("consultas").GetInt32().Should().Be(1);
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
