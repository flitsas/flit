using System.Net;
using System.Text.Json;
using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Consultas.Fuentes;
using Flit.Diagnostico.Api.Modulos.Tablero;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Tests.Aislamiento;
using Flit.Diagnostico.Tests.Api;
using Flit.Diagnostico.Tests.Tablero;
using FluentAssertions;
using Grpc.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Flit.Diagnostico.Tests.Consultas;

/// <summary>
/// HU #14808 (Feature #14802) — reintento de errores transitorios decidido por Diagnóstico (core-consultas no se toca):
/// <list type="bullet">
/// <item>AC1: 502/503/504 (<c>HTTP_5XX</c>) o timeout se reintentan con backoff hasta 3 veces y solo entonces la celda queda en ERROR
/// (caracterización de <see cref="PoliticaReintentos"/>).</item>
/// <item>AC2: un 400 (<c>motivoFallo=RECHAZO</c> o gRPC <c>InvalidArgument</c>) llega como <c>ESTADO_NO_OK</c>, definitivo: sin
/// reintento y sin consumir intento (<c>intentos_auto</c> no sube).</item>
/// <item>AC3: el historial de la celda numera cada intento (<c>n</c> de <see cref="AuditoriaConsultaCliente"/>).</item>
/// <item>Para la UI (HU #14809, «Intento n/3»): la celda de la grilla trae <c>intento</c> (= <c>intentos_auto</c>) e
/// <c>intentos_max</c> (= <c>MaxReintentos</c> configurado) solo si está PENDIENTE o EN_CURSO con <c>intentos_auto &gt; 0</c>; en
/// otro caso, ausentes.</item>
/// </list>
/// </summary>
/// <example>
/// <code>
/// scripts/dev/t.sh dotnet services/core-diagnostico/tests/Flit.Diagnostico.Tests/Flit.Diagnostico.Tests.csproj --filter "FullyQualifiedName~Hu14808"
/// </code>
/// </example>
public sealed class Hu14808ReintentoTransitorioTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    private static PoliticaReintentos SinAzar() => new(3, PoliticaReintentos.EsperaPorDefecto);

    // AC1 (caracterización) — HTTP_5XX (502/503/504) y TIMEOUT: reintentos 1, 2 y 3 con 1, 2 y 4 min; el cuarto queda en ERROR.
    [Theory]
    [InlineData("HTTP_5XX")]
    [InlineData("TIMEOUT")]
    public void AC1_transitorio_se_reintenta_con_backoff_hasta_3_veces_y_luego_queda_en_error(string tipoError)
    {
        var politica = SinAzar();
        ClasificadorErrores.Clasificar(tipoError).Should().Be(ClaseError.Transitorio);

        var esperas = new List<TimeSpan>();
        var intentos = 0;
        DecisionReintento decision;
        while ((decision = politica.Decidir(tipoError, intentos, T0)).Reintentar)
        {
            esperas.Add(decision.DisponibleDesde!.Value - T0);
            decision.IntentosAuto.Should().Be(intentos + 1, "cada reintento suma uno a intentos_auto");
            intentos = decision.IntentosAuto;
        }

        esperas.Should().Equal([TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(4)], "backoff creciente, 3 reintentos");
        decision.IntentosAuto.Should().Be(3);
        decision.DisponibleDesde.Should().BeNull("agotados los 3 reintentos la celda queda en ERROR");
    }

    // AC1 (caracterización) — core-consultas: un proveedor caído (chequeo en ERROR, motivo CAIDA) o sin respuesta a tiempo llega
    // transitorio a Diagnóstico.
    [Fact]
    public void AC1_caida_o_timeout_del_proveedor_llegan_como_transitorios()
    {
        var caida = TraductorErroresConsultas.ConMotivo(new ErrorConsulta("HTTP_5XX", "caído"), "CAIDA");
        var timeout = TraductorErroresConsultas.ConMotivo(new ErrorConsulta("HTTP_5XX", "caído"), "TIMEOUT");

        caida!.TipoError.Should().Be("HTTP_5XX");
        caida.EsTransitorio.Should().BeTrue();
        timeout!.TipoError.Should().Be("TIMEOUT");
        timeout.EsTransitorio.Should().BeTrue();
        TraductorErroresConsultas.Traducir(StatusCode.DeadlineExceeded).EsTransitorio.Should().BeTrue();
    }

    // AC2 (caracterización) — un 400 (RECHAZO del proveedor o InvalidArgument de core-consultas) es ESTADO_NO_OK definitivo: no se
    // reintenta y intentos_auto no sube (no consume intento ni vuelve a llamar al proveedor).
    [Fact]
    public void AC2_un_400_queda_en_error_sin_reintento_ni_consumo_de_intento()
    {
        var rechazo = TraductorErroresConsultas.ConMotivo(new ErrorConsulta("HTTP_5XX", "caído"), "RECHAZO")!;
        var invalido = TraductorErroresConsultas.Traducir(StatusCode.InvalidArgument);

        foreach (var error in new[] { rechazo, invalido })
        {
            error.TipoError.Should().Be("ESTADO_NO_OK");
            error.EsTransitorio.Should().BeFalse();
            var decision = SinAzar().Decidir(error.TipoError, 0, T0);
            decision.Reintentar.Should().BeFalse();
            decision.DisponibleDesde.Should().BeNull();
            decision.IntentosAuto.Should().Be(0, "un definitivo no consume intento");
        }
    }

    // AC3 (caracterización) — una celda reintentada 3 veces deja 4 intentos y el historial de la compañía los numera 1..4.
    [Fact]
    public void AC3_el_historial_de_una_celda_reintentada_numera_cada_intento()
    {
        var intentos = Enumerable.Range(0, 4).Select(i => new IntentoConsulta
        {
            ConsultaId = Guid.Empty,
            Fuente = Fuente.Runt,
            Disparador = DisparadorIntento.Auto,
            Inicio = T0.AddMinutes(i * 2),
            Fin = T0.AddMinutes(i * 2).AddSeconds(5),
            Estado = ResultadoIntento.Error,
            TipoError = i % 2 == 0 ? "HTTP_5XX" : "TIMEOUT",
        }).Reverse().ToList();

        var auditoria = AuditoriaConsultaCliente.Desde(intentos)!;

        auditoria.Intentos.Should().Be(4);
        auditoria.IntentosDetalle.Select(i => i.N).Should().Equal([1, 2, 3, 4]);
        auditoria.IntentosDetalle.Select(i => i.TipoError).Should().Equal(["HTTP_5XX", "TIMEOUT", "HTTP_5XX", "TIMEOUT"]);
        auditoria.IntentosDetalle.Should().OnlyContain(i => i.Disparador == "AUTOMATICO");
    }

    // Para la UI (#14809) — la celda en reintento (PENDIENTE o EN_CURSO con intentos_auto > 0) trae intento e intentos_max; el
    // error definitivo (también con los reintentos agotados), la completada y la que nunca se reintentó no los traen.
    [Fact]
    public async Task Grilla_expone_intento_e_intentos_max_solo_en_la_celda_en_reintento()
    {
        await using var api = await ApiDePrueba.ConBaseAsync(configurar: ConMaxReintentos(3));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await Tablero.Tablero.SembrarAsync(empresa, ct, vehiculos:
        [
            new("TST801", [new(Fuente.Runt, EstadoCelda.Pendiente, 1), new(Fuente.SimitVehiculo, EstadoCelda.EnCurso, 1)]),
            new("TST802", [new(Fuente.Runt, EstadoCelda.Error, 1), new(Fuente.SimitVehiculo, EstadoCelda.Pendiente, 1)]),
            new("TST803", [new(Fuente.Runt, EstadoCelda.Completado, 1), new(Fuente.SimitVehiculo, EstadoCelda.Error, 1)]),
        ]);
        await IntentosAutoAsync(empresa, ct,
            (lote.Celda("TST801", Fuente.Runt), 2), (lote.Celda("TST801", Fuente.SimitVehiculo), 1),
            (lote.Celda("TST802", Fuente.Runt), 3), (lote.Celda("TST803", Fuente.Runt), 1));

        var respuesta = await empresa.Cliente().GetAsync(Tablero.Tablero.RutaGrilla(lote.Id), ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, await respuesta.Content.ReadAsStringAsync(ct));
        var celdas = Tablero.Tablero.CeldasDe(await Tablero.Tablero.JsonAsync(respuesta, ct))
            .ToDictionary(c => c.GetProperty("id").GetGuid());
        JsonElement Celda(string placa, Fuente fuente) => celdas[lote.Celda(placa, fuente).Id];

        Intento(Celda("TST801", Fuente.Runt)).Should().Be((2, 3), "PENDIENTE esperando el reintento 2 de 3");
        Intento(Celda("TST801", Fuente.SimitVehiculo)).Should().Be((1, 3), "EN_CURSO en el reintento 1 de 3");
        Intento(Celda("TST802", Fuente.Runt)).Should().BeNull("ERROR con los reintentos agotados: sin intento falso");
        Intento(Celda("TST802", Fuente.SimitVehiculo)).Should().BeNull("PENDIENTE sin reintento");
        Intento(Celda("TST803", Fuente.Runt)).Should().BeNull("COMPLETADO tras un reintento");
        Intento(Celda("TST803", Fuente.SimitVehiculo)).Should().BeNull("ERROR definitivo");
    }

    /// <summary>(intento, intentos_max) de la celda; null si no trae ninguno de los dos.</summary>
    private static (int, int)? Intento(JsonElement celda)
    {
        var tieneIntento = celda.TryGetProperty("intento", out var intento) && intento.ValueKind != JsonValueKind.Null;
        var tieneMax = celda.TryGetProperty("intentos_max", out var max) && max.ValueKind != JsonValueKind.Null;
        if (!tieneIntento && !tieneMax)
            return null;
        tieneIntento.Should().Be(tieneMax, "intento e intentos_max van juntos");
        return (intento.GetInt32(), max.GetInt32());
    }

    private static Action<WebApplicationBuilder> ConMaxReintentos(int max) => b =>
        b.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Diagnostico:Consultas:MaxReintentos"] = max.ToString(System.Globalization.CultureInfo.InvariantCulture) });

    private static async Task IntentosAutoAsync(EmpresaDePrueba empresa, CancellationToken ct, params (CeldaConsulta Celda, int Intentos)[] celdas)
    {
        await using var db = empresa.Db();
        foreach (var (celda, intentos) in celdas)
        {
            var fila = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == celda.Id, ct);
            fila.IntentosAuto = intentos;
        }

        await db.SaveChangesAsync(ct);
    }
}
