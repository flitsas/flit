using Flit.Tramites.Application.UseCases.Cotizacion;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.Cotizacion;

/// <summary>
/// HU #15301 — la solicitud sale del trámite guardado (EF-4). Uso de ejemplo:
/// <c>CotizacionSolicitudTramite.Crear(await repo.GetByIdWithWizardGraphAsync(id, tenantId, ct))</c>.
/// </summary>
public sealed class CotizacionSolicitudTramiteTests
{
    private static readonly Guid Elegido = Guid.NewGuid();

    private static ProcedureInstance Tramite(ProcedureType tipo, params (string Clave, string? Valor)[] campos) => new()
    {
        Id = Guid.NewGuid(),
        TenantId = Guid.NewGuid(),
        ProcedureTypeId = tipo.Id,
        ProcedureType = tipo,
        FieldValues = [.. campos.Select(c => new ProcedureInstanceFieldValue { FieldKey = c.Clave, ValueText = c.Valor })],
        Actors =
        [
            Actor("vendedor", "NIT", "V2", 2),
            Actor("Vendedor", "CC", "V1", 1),
            Actor("comprador", "CC", "C1", 1),
            Actor("locatario", "CC", "L1", 1),
        ],
        Commercial = new ProcedureInstanceCommercial { ValorVenta = 40_000_000.5m },
    };

    private static ProcedureInstanceActor Actor(string tipo, string documento, string numero, int ordinal) =>
        new() { ActorType = tipo, DocumentType = documento, DocumentNumber = numero, FullName = "Nombre", Ordinal = ordinal };

    private static CotizacionSolicitud Crear(ProcedureInstance tramite)
    {
        var (solicitud, error) = CotizacionSolicitudTramite.Crear(tramite);
        error.Should().BeNull();
        return solicitud!;
    }

    [Fact]
    public void AC2_SinTramite_NoHayCotizacion() =>
        CotizacionSolicitudTramite.Crear(null).Should().Be(((CotizacionSolicitud?)null, "tramite_no_encontrado"));

    [Fact]
    public void AC1_Traspaso_TomaEmpresaVentaYTodosLosActoresDelTramite()
    {
        var tramite = Tramite(ProcedureTypeFixture.Traspaso, ("plate", " ABC123 "), ("vin", "VIN1"), ("transit_office_id", Elegido.ToString()));

        var solicitud = Crear(tramite);

        solicitud.TenantId.Should().Be(tramite.TenantId);
        solicitud.TramiteId.Should().Be(tramite.Id);
        solicitud.TipoTramiteId.Should().Be(tramite.ProcedureTypeId);
        solicitud.Familia.Should().Be(ProcedureFamily.Traspaso);
        solicitud.Modo.Should().Be(CotizacionModo.Tramite);
        solicitud.Placa.Should().Be("ABC123");
        solicitud.Vin.Should().Be("VIN1");
        solicitud.VentaCop.Should().Be(40_000_000.5m);
        solicitud.Compradores.Should().Equal(new CotizacionDocumento("CC", "C1"));
        solicitud.Vendedores.Should().Equal(new CotizacionDocumento("CC", "V1"), new CotizacionDocumento("NIT", "V2"));
        solicitud.VendedorNatural.Should().BeNull("se deduce de los vendedores");
        solicitud.DocumentoPropietario.Should().Be(new CotizacionDocumento("CC", "V1"));
        solicitud.CriterioOrganismo.Should().Be(new CotizacionCriterioOrganismo(LoEligeElGestor: false, Elegido));
    }

    [Fact]
    public void AC1_Matricula_ElOrganismoEsElQueEligioElGestor()
    {
        var delCampo = Tramite(ProcedureTypeFixture.Matricula, ("transit_office_id", Elegido.ToString()));
        var deLaColumna = Tramite(ProcedureTypeFixture.Matricula, ("transit_office_id", Guid.NewGuid().ToString()));
        deLaColumna.TransitOfficeId = Elegido;
        var sinElegir = Tramite(ProcedureTypeFixture.Matricula, ("transit_office_id", "no es un id"));

        Crear(delCampo).CriterioOrganismo.Should().Be(new CotizacionCriterioOrganismo(true, Elegido));
        Crear(deLaColumna).CriterioOrganismo.Should().Be(new CotizacionCriterioOrganismo(true, Elegido));
        Crear(sinElegir).CriterioOrganismo.Should().Be(new CotizacionCriterioOrganismo(true, null));
    }

    [Fact]
    public void Traslado_MandaElOrganismoDelTramite()
    {
        var tipo = new ProcedureType { Id = Guid.NewGuid(), Code = "TRASLADO", Family = "OTROS", GateProfile = """{"entryMode":"PLATE","transitOfficeSource":"OPERATOR"}""" };

        Crear(Tramite(tipo, ("transit_office_id", Elegido.ToString()))).CriterioOrganismo
            .Should().Be(new CotizacionCriterioOrganismo(true, Elegido));
    }

    [Fact]
    public void Propietario_ElGuardadoMandaSoloSiEstaCompleto()
    {
        Crear(Tramite(ProcedureTypeFixture.Traspaso, ("owner_document_type", "CE"), ("owner_document_number", "P1")))
            .DocumentoPropietario.Should().Be(new CotizacionDocumento("CE", "P1"));
        Crear(Tramite(ProcedureTypeFixture.Traspaso, ("owner_document_number", "P1")))
            .DocumentoPropietario.Should().Be(new CotizacionDocumento("CC", "V1"));

        var otros = new ProcedureType { Id = Guid.NewGuid(), Code = "CAMBIO_COLOR", Family = "OTROS", GateProfile = """{"entryMode":"PLATE"}""" };
        Crear(Tramite(otros)).DocumentoPropietario.Should().Be(new CotizacionDocumento("CC", "C1"), "en Otros el propietario es el comprador");
    }

    [Fact]
    public void SinCamposNiVenta_QuedaAusente()
    {
        var tramite = Tramite(ProcedureTypeFixture.Traspaso);
        tramite.Commercial = null;
        tramite.Actors.Clear();
        tramite.Plate = "XYZ987";

        var solicitud = Crear(tramite);

        solicitud.VentaCop.Should().BeNull();
        solicitud.DocumentoPropietario.Should().BeNull();
        solicitud.Placa.Should().Be("XYZ987", "la columna copia el campo guardado");
        solicitud.Vin.Should().BeNull();
    }
}
