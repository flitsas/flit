using System.Net;
using System.Text.Json;
using Flit.Diagnostico.Api.Modulos.Carga;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Domain.Diagnosticos;
using Flit.Diagnostico.Domain.Estimacion;
using Flit.Diagnostico.Tests.Aislamiento;
using Flit.Diagnostico.Tests.Api;
using FluentAssertions;
using Xunit;

namespace Flit.Diagnostico.Tests.Tablero;

/// <summary>
/// HU #14805 (Feature #14800, contrato v3) — <c>GET /diagnosticos/{id}/avance?estimado=true</c> trae <c>estimado</c> (<c>{fuente,
/// consultas, minimo}</c>) solo si la copia de configuración del lote dice <c>estimado_consultas=ANTES_DE_LANZAR</c>, en cualquier
/// estado del lote; con NO_MOSTRAR o AL_FINALIZAR la clave no viaja. Sin el parámetro (o con false) no se calcula ni se envía: el
/// sondeo de 3 s solo cuenta celdas. El cálculo es el de la grilla (vehículos + personas del lote): sin personas
/// registradas coincide con el estimado que mostró la carga. PostgreSQL real; placas TST###.
/// </summary>
/// <example>
/// <code>
/// scripts/dev/t.sh dotnet services/core-diagnostico/tests/Flit.Diagnostico.Tests/Flit.Diagnostico.Tests.csproj --filter "FullyQualifiedName~Hu14805AvanceEstimadoTests"
/// </code>
/// </example>
public sealed class Hu14805AvanceEstimadoTests
{
    private static readonly Fuente[] Alcance = [Fuente.Runt, Fuente.RuntPropietario, Fuente.RuntLocatario];

    // ANTES_DE_LANZAR — en CREADO, EN_PROCESO y cerrado viene el estimado, igual al de la carga con los mismos vehículos.
    [Theory]
    [InlineData(EstadoDiagnostico.Creado)]
    [InlineData(EstadoDiagnostico.EnProceso)]
    [InlineData(EstadoDiagnostico.Completado)]
    public async Task HU14805_v2_Antes_de_lanzar_trae_el_estimado_de_la_carga(EstadoDiagnostico estado)
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await SembrarAsync(empresa, estado, "ANTES_DE_LANZAR", ct);

        var json = await AvanceAsync(empresa, lote.Id, ct, "?estimado=true");

        json.TryGetProperty("estimado", out var estimado).Should().BeTrue("ANTES_DE_LANZAR envía el estimado en todo estado del lote");
        var filas = estimado.EnumerateArray().Select(e => $"{e.GetProperty("fuente").GetString()} {e.GetProperty("consultas").GetInt32()} {e.GetProperty("minimo").GetBoolean()}").ToList();
        filas.Should().Equal(["RUNT 3 False", "RUNT_PROPIETARIO 3 True", "RUNT_LOCATARIO 0 True"]);
        // El mismo cálculo que la carga (AnalizadorCarga): un VehiculoAEstimar válido por fila, sin locatario ni personas.
        var deLaCarga = EstimadorConsultas.Estimar(Alcance, Enumerable.Range(0, 3).Select(_ => new VehiculoAEstimar(true, TieneDocumentoLocatario: false)))
            .Select(EstimadoFuenteDto.De).Select(e => $"{e.Fuente} {e.Consultas} {e.Minimo}");
        filas.Should().Equal(deLaCarga);
    }

    // NO_MOSTRAR y AL_FINALIZAR — la clave estimado no viaja (ni con el lote cerrado, donde la grilla sí da el de AL_FINALIZAR).
    [Theory]
    [InlineData("NO_MOSTRAR", EstadoDiagnostico.Creado)]
    [InlineData("NO_MOSTRAR", EstadoDiagnostico.EnProceso)]
    [InlineData("NO_MOSTRAR", EstadoDiagnostico.Completado)]
    [InlineData("AL_FINALIZAR", EstadoDiagnostico.Creado)]
    [InlineData("AL_FINALIZAR", EstadoDiagnostico.EnProceso)]
    [InlineData("AL_FINALIZAR", EstadoDiagnostico.Completado)]
    public async Task HU14805_v2_Sin_antes_de_lanzar_no_trae_estimado(string modo, EstadoDiagnostico estado)
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await SembrarAsync(empresa, estado, modo, ct);

        var json = await AvanceAsync(empresa, lote.Id, ct, "?estimado=true");

        json.TryGetProperty("estimado", out _).Should().BeFalse($"con {modo} el avance omite estimado");
        json.TryGetProperty("estado", out _).Should().BeTrue();
    }

    // Contrato v3 — sin ?estimado=true (o con false) el avance no calcula ni envía el estimado aunque la copia diga ANTES_DE_LANZAR;
    // el conteo de celdas sigue igual.
    [Theory]
    [InlineData(EstadoDiagnostico.Creado, "")]
    [InlineData(EstadoDiagnostico.EnProceso, "")]
    [InlineData(EstadoDiagnostico.EnProceso, "?estimado=false")]
    [InlineData(EstadoDiagnostico.Completado, "")]
    public async Task HU14805_v3_Sin_el_parametro_no_trae_estimado_aunque_sea_antes_de_lanzar(EstadoDiagnostico estado, string consulta)
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await SembrarAsync(empresa, estado, "ANTES_DE_LANZAR", ct);

        var json = await AvanceAsync(empresa, lote.Id, ct, consulta);

        json.TryGetProperty("estimado", out _).Should().BeFalse("solo ?estimado=true calcula el estimado");
        if (estado == EstadoDiagnostico.Creado)
            json.GetProperty("celdas").ValueKind.Should().Be(JsonValueKind.Null);
        else
            json.GetProperty("celdas").GetProperty("total").GetInt32().Should().Be(3, "el conteo no depende del parámetro");
    }

    private static Task<LoteSembrado> SembrarAsync(EmpresaDePrueba empresa, EstadoDiagnostico estado, string modo, CancellationToken ct)
    {
        var celda = estado == EstadoDiagnostico.Creado ? EstadoCelda.Pendiente : EstadoCelda.Completado;
        return Tablero.SembrarAsync(empresa, ct, estado: estado, estimado: modo, alcance: Alcance, vehiculos:
        [
            new("TST841", [new(Fuente.Runt, celda, 1)]),
            new("TST842", [new(Fuente.Runt, celda, 1)]),
            new("TST843", [new(Fuente.Runt, celda, 1)]),
        ]);
    }

    private static async Task<JsonElement> AvanceAsync(EmpresaDePrueba empresa, Guid lote, CancellationToken ct, string consulta = "")
    {
        var respuesta = await empresa.Cliente().GetAsync(Tablero.RutaAvance(lote) + consulta, ct);
        var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        return JsonElement.Parse(cuerpo);
    }
}
