using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Flit.Admin.Tests.ProcedureMessages;

/// <summary>
/// Épica #14775 (HU #15073, #15074, #15078, #15079) — delta del contrato del muro por canal (contrato-api.md §6) publicado en
/// <c>contracts/openapi/core-api.v1.yaml</c>: rutas R1–R4 nuevas, <c>thread</c> en las rutas OT y SA, esquemas con
/// <c>thread</c>/<c>availableThreads</c> y sin <c>authorUserId</c> ni <c>editedBy</c> (SP-11), e <c>info.version</c> 1.0.18 (secuencia de release).
/// <para>Uso de ejemplo: <c>Path(Yaml(), "/api/v1/tramites/instances/{id}/messages")</c> devuelve el bloque YAML del path.</para>
/// </summary>
public sealed class ProcedureMessageContratoOpenApiTests
{
    [Fact]
    public void Contrato_RutasDelGestorYDeLaRed_ConSusOperationIdsYCodigos()
    {
        var yaml = Yaml();

        var gestor = Path(yaml, "/api/v1/tramites/instances/{id}/messages");
        gestor.Should().Contain("operationId: TramitesListProcedureMessages").And.Contain("operationId: TramitesPublishProcedureMessage");
        gestor.Should().Contain("ProcedureMessageThreadQuery");
        foreach (var status in new[] { "\"201\"", "\"400\"", "\"401\"", "\"403\"", "\"404\"", "\"409\"", "\"422\"", "\"429\"" })
            gestor.Should().Contain(status);

        var editar = Path(yaml, "/api/v1/tramites/instances/{id}/messages/{messageId}");
        editar.Should().Contain("operationId: TramitesEditProcedureMessage").And.Contain("ProcedureMessageThreadQuery");

        var red = Path(yaml, "/api/v1/tramites/network/instances/{id}/messages");
        red.Should().Contain("operationId: NetworkListProcedureMessages").And.Contain("ProcedureMessageThreadQuery");
        red.Should().NotContain("    post:").And.NotContain("    patch:");

        foreach (var ruta in new[]
                 {
                     "/api/v1/admin/ot/client-procedures/{id}/messages", "/api/v1/admin/ot/client-procedures/{id}/messages/{messageId}",
                     "/api/v1/superadmin/tramites/instances/{id}/messages", "/api/v1/superadmin/tramites/instances/{id}/messages/{messageId}",
                 })
        {
            var bloque = Path(yaml, ruta);
            bloque.Should().Contain("ProcedureMessageThreadQuery", ruta);
            bloque.Should().Contain("hilo_solo_lectura", ruta);
        }
    }

    [Fact]
    public void Contrato_SP19_LosTresPatchDocumentan422LimiteRevisionesExcedido()
    {
        var yaml = Yaml();

        foreach (var ruta in new[]
                 {
                     "/api/v1/tramites/instances/{id}/messages/{messageId}",
                     "/api/v1/admin/ot/client-procedures/{id}/messages/{messageId}",
                     "/api/v1/superadmin/tramites/instances/{id}/messages/{messageId}",
                 })
        {
            var bloque = Path(yaml, ruta);
            bloque.Should().Contain("\"422\"", ruta);
            bloque.Should().Contain("limite_revisiones_excedido", ruta);
        }
    }

    [Fact]
    public void Contrato_EsquemasPorCanal_SinAuthorUserIdNiEditedBy()
    {
        var yaml = Yaml();

        Schema(yaml, "ProcedureMessageThreadId").Should().Contain("organismo-plataforma").And.Contain("gestor-organismo").And.Contain("gestor-plataforma");
        Schema(yaml, "ProcedureMessageThreadCapability").Should().Contain("readOnly:").And.Contain("canPublish:").And.Contain("cannotPublishCode:");
        var item = Schema(yaml, "ProcedureMessageItem");
        item.Should().Contain("thread:").And.Contain("authorEntityName:").And.Contain("dispatchStatus:").And.Contain("GESTOR");
        item.Should().NotContain("authorUserId");
        Schema(yaml, "ProcedureMessageRevisionItem").Should().NotContain("editedBy");
        var result = Schema(yaml, "ProcedureMessageThreadResult");
        result.Should().Contain("companyName:").And.Contain("readOnly:").And.Contain("availableThreads:").And.Contain("cannotPublishCode:");
        Regex.Match(yaml, "^  version: \"(?<v>[^\"]+)\"", RegexOptions.Multiline).Groups["v"].Value.Should().Be("1.0.18");
    }

    private static string Yaml()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(System.IO.Path.Combine(dir.FullName, "contracts", "openapi", "core-api.v1.yaml")))
            dir = dir.Parent;
        dir.Should().NotBeNull("el contrato OpenAPI debe encontrarse desde el directorio de tests");
        return File.ReadAllText(System.IO.Path.Combine(dir!.FullName, "contracts", "openapi", "core-api.v1.yaml"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    private static string Path(string yaml, string ruta)
    {
        var m = Regex.Match(yaml, "^  " + Regex.Escape(ruta) + ":\\n((?:(?:    .*)?\\n)+)", RegexOptions.Multiline);
        m.Success.Should().BeTrue($"paths.{ruta} debe existir en core-api.v1.yaml");
        return m.Groups[1].Value;
    }

    private static string Schema(string yaml, string nombre)
    {
        var m = Regex.Match(yaml, "^    " + nombre + ":\\n((?:(?:      .*)?\\n)+)", RegexOptions.Multiline);
        m.Success.Should().BeTrue($"components.schemas.{nombre} debe existir en core-api.v1.yaml");
        return m.Groups[1].Value;
    }
}
