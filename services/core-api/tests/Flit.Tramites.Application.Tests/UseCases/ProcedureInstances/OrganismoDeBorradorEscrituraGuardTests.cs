using System.Text.RegularExpressions;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// Bug #15233 — guarda de código fuente: el field_value <c>transit_office_id</c> y la columna
/// <c>procedure_instances.transit_office_id</c> no pueden volver a separarse por un camino de escritura nuevo.
///
/// <para>Inventaría por archivo los sitios de producción que CREAN filas de field_values (EF o SQL crudo) y los
/// UPDATE crudos. Un sitio nuevo rompe la prueba y obliga a decidir: o sincroniza la columna o no puede
/// escribir esa clave.</para>
///
/// <para>NO detecta: llamar desde un archivo ya inventariado a un upsert genérico existente pasando la clave del
/// organismo; modificar <c>ValueText</c> de una fila ya cargada; SQL de migraciones/DDL, triggers o procesos
/// externos; SQL construido con otro texto.</para>
/// </summary>
public sealed class OrganismoDeBorradorEscrituraGuardTests
{
    private static readonly Regex Escritura = new(
        @"new\s+ProcedureInstanceFieldValue(?![\w])|ProcedureInstanceFieldValues[\s\S]{0,200}?\.ExecuteUpdate"
        + @"|(INSERT\s+INTO|UPDATE)\s+tramites\.procedure_instance_field_values",
        RegexOptions.Compiled);

    /// <summary>Archivo → sitios de escritura, y por qué cada uno no deja la columna atrás.</summary>
    private static readonly Dictionary<string, int> Inventario = new(StringComparer.Ordinal)
    {
        // Sincronizan la columna (verificado abajo).
        ["Flit.Tramites.Application/UseCases/ProcedureInstances/PatchFieldValuesCommand.cs"] = 1,
        ["Flit.Tramites.Application/UseCases/ProcedureInstances/PreflightCommand.cs"] = 3,
        // Claves fijas distintas del organismo (vin/plate, SOAT, RNMC, observaciones, envío, pago, placa).
        ["Flit.Tramites.Application/UseCases/ProcedureInstances/CreateProcedureInstanceCommand.cs"] = 1,
        ["Flit.Tramites.Application/UseCases/ProcedureInstances/EnviarAlOtCommand.cs"] = 1,
        ["Flit.Tramites.Application/UseCases/ProcedureInstances/FurObservacionesCommand.cs"] = 1,
        ["Flit.Tramites.Application/UseCases/ProcedureInstances/RnmcConsultCommand.cs"] = 2,
        ["Flit.Tramites.Application/UseCases/Consultations/ValidateSoatViaRuntCommand.cs"] = 1,
        ["Flit.Infrastructure/Persistence/Repositories/ExternalAttachmentRepository.cs"] = 1,
        ["Flit.Infrastructure/Persistence/Repositories/OtClientProcedureRepository.cs"] = 2,
        // Claves que vienen del proveedor de consulta u OCR: hoy ninguno emite transit_office_id.
        ["Flit.Tramites.Application/UseCases/Consultations/RuesPersonLookupHandler.cs"] = 1,
        ["Flit.Tramites.Application/UseCases/Consultations/RunConsultationCommand.cs"] = 1,
        ["Flit.Tramites.Application/UseCases/ProcedureInstances/OcrFieldsCommand.cs"] = 1,
    };

    [Fact]
    public void NoHayCaminosNuevosDeEscrituraDeFieldValues()
    {
        var src = Src();
        var actual = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Select(f => (Ruta: Path.GetRelativePath(src, f).Replace('\\', '/'), Archivo: f))
            .Where(f => !Regex.IsMatch(f.Ruta, "(^|/)(bin|obj|Migrations)/"))
            .Select(f => (f.Ruta, Sitios: Escritura.Count(File.ReadAllText(f.Archivo))))
            .Where(f => f.Sitios > 0)
            .ToDictionary(f => f.Ruta, f => f.Sitios, StringComparer.Ordinal);

        actual.Should().BeEquivalentTo(
            Inventario,
            "si aparece un camino nuevo que escribe field_values y puede tocar transit_office_id, debe llamar a "
            + "OrganismoDeBorrador.SincronizarAsync (o pasar por PatchFieldValuesHandler); luego actualiza el inventario");
    }

    [Fact]
    public void ElEmisorDeConsultas_NoEmiteElIdDelOrganismo()
    {
        var mappers = Path.Combine(Src(), "Flit.Modules.Consultas");

        Directory.EnumerateFiles(mappers, "*.cs", SearchOption.AllDirectories)
            .Where(f => Regex.IsMatch(File.ReadAllText(f), "\"transit_office_id\"|TransitOfficeFieldKeys\\.Id\\b"))
            .Should().BeEmpty("RunConsultation persiste lo que emite el proveedor sin sincronizar la columna");
    }

    [Theory]
    [InlineData("PatchFieldValuesCommand.cs", "OrganismoDeBorrador.SincronizarAsync(")]
    [InlineData("PreflightCommand.cs", "await SincronizarOrganismoAsync(instance, ct)")]
    public void LosCaminosQueEscribenElOrganismo_SincronizanLaColumna(string archivo, string llamada)
    {
        var fuente = File.ReadAllText(Path.Combine(
            Src(), "Flit.Tramites.Application", "UseCases", "ProcedureInstances", archivo));

        fuente.Should().Contain(llamada);
    }

    private static string Src()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var src = Path.Combine(dir.FullName, "services", "core-api", "src");
            if (Directory.Exists(src))
                return src;
        }

        throw new InvalidOperationException("No se encontró la raíz del repositorio desde el directorio de pruebas.");
    }
}
