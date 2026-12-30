using System.Text.Json;
using System.Text.RegularExpressions;
using Flit.Tramites.Application.UseCases.Cotizacion;
using FluentAssertions;
using Xunit;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15312 — <c>contracts/openapi/core-api.v1.yaml</c> declara los códigos y los campos de
/// <c>/api/v1/tramites/instances/{id}/quote/reconciliations</c>.
/// </summary>
public sealed class ConciliacionContratoOpenApiTests
{
    private static readonly Lazy<string> Yaml = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "contracts", "openapi", "core-api.v1.yaml")))
            dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "contracts", "openapi", "core-api.v1.yaml"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
    });

    [Fact]
    public void HU15312_CadaVerbo_DeclaraTodosSusCodigos()
    {
        var ruta = Bloque("^  /api/v1/tramites/instances/\\{id\\}/quote/reconciliations:\\n((?:(?:    .*)?\\n)+)");
        var post = ruta.IndexOf("    post:", StringComparison.Ordinal);
        post.Should().BePositive();
        var (get, alta) = (ruta[..post], ruta[post..]);

        foreach (var comun in new[]
                 {
                     "\"400\"", "tenant_requerido", "\"401\"", "SESSION_DOMAIN_MISMATCH", "\"403\"", "#/components/schemas/ReconciliationForbidden",
                     "caja_sin_acceso", "\"404\"", "tramite_no_encontrado", "no-store", "#/components/schemas/ReconciliationHistory",
                 })
        {
            get.Should().Contain(comun);
            alta.Should().Contain(comun);
        }

        get.Should().Contain("\"200\"");
        foreach (var propio in new[]
                 {
                     "\"201\"", "actor_requerido", "\"409\"", "conciliacion_solo_aprobado", "conflicto_concurrencia", "\"422\"",
                     "monto_invalido", "cotizacion_ausente", "organismo_no_disponible", "required: false", "5xx",
                 })
            alta.Should().Contain(propio);
        Schema("CreateReconciliationRequest").Should().Contain("minimum: 1, maximum: 999999999999");
    }

    [Fact]
    public void HU15312_LosEsquemas_TienenLosCamposDeLaRespuesta()
    {
        Campos(typeof(ReconciliationHistoryDto), "ReconciliationHistory");
        Campos(typeof(ReconciliationQuoteDto), "ReconciliationQuote");
        Campos(typeof(ReconciliationItemDto), "ReconciliationItem");
        Campos(typeof(ConciliarCotizacionRequest), "CreateReconciliationRequest");
    }

    private static void Campos(Type dto, string esquema) =>
        Regex.Matches(Schema(esquema), "^        (\\w+):", RegexOptions.Multiline).Select(m => m.Groups[1].Value).Should()
            .BeEquivalentTo(dto.GetProperties().Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name)), esquema);

    private static string Schema(string nombre) => Bloque("^    " + nombre + ":\\n((?:(?:      .*)?\\n)+)");

    private static string Bloque(string patron)
    {
        var m = Regex.Match(Yaml.Value, patron, RegexOptions.Multiline);
        m.Success.Should().BeTrue($"{patron} debe existir en core-api.v1.yaml");
        return m.Groups[1].Value;
    }
}
