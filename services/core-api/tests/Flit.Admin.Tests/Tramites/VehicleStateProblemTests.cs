using System.Security.Claims;
using Flit.Api.Authorization;
using Flit.Api.Endpoints.Tramites;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using FluentAssertions;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;

namespace Flit.Admin.Tests.Tramites;

/// <summary>
/// Forzar matrícula — contrato del 422 <c>VEHICLE_STATE_INVALID_FOR_TYPE</c> (preflight, consulta/creación y
/// radicación comparten <see cref="VehicleStateProblem"/>) y del 403 de la acción de forzar. Solo el
/// SuperAdmin ve <c>canForce = true</c>, y solo cuando el bloqueo es de «ya matriculado».
/// </summary>
public sealed class VehicleStateProblemTests
{
    private static VehicleStateBlock Bloqueo(string status, string? organismo = "Secretaría de Envigado", string? fecha = "2021-03-04") =>
        new(status, VehicleStatePolicy.ProcedureTypeMatriculaInicial, VehicleStateSource.Runt,
            TransitOfficeName: organismo, RegistrationDate: fecha);

    private static ClaimsPrincipal Principal(string role) =>
        new(new ClaimsIdentity([new Claim(AdminAuthorization.RoleClaimType, role)], authenticationType: "test"));

    [Theory]
    [InlineData(VehicleStatePolicy.VehicleStatusActivoRunt)]
    [InlineData(VehicleStatePolicy.VehicleStatusAprobadoFlit)]
    public void Extensiones_SuperAdminConBloqueoDeYaMatriculado_CanForceTrue(string status)
    {
        var ext = VehicleStateProblem.Extensiones(Bloqueo(status), llamadorEsSuperAdmin: true);

        ext["canForce"].Should().Be(true);
        ext["vehicleStatus"].Should().Be(status);
        ext["procedureType"].Should().Be(VehicleStatePolicy.ProcedureTypeMatriculaInicial);
        ext["transitOfficeName"].Should().Be("Secretaría de Envigado");
        ext["registrationDate"].Should().Be("2021-03-04");
    }

    [Theory]
    [InlineData("AdminCompany")]
    [InlineData("Gestor")]
    [InlineData("OtAdmin")]
    public void Extensiones_OtroRol_CanForceFalse_YElBloqueoQuedaIntacto(string rol)
    {
        // El rol ya no importa para la FORMA del 422: solo para canForce. El resto del contrato no cambia.
        _ = Principal(rol);
        var ext = VehicleStateProblem.Extensiones(Bloqueo(VehicleStatePolicy.VehicleStatusActivoRunt), llamadorEsSuperAdmin: CompanyTenantAccess.IsSuperAdmin(Principal(rol)));

        ext["canForce"].Should().Be(false);
        ext["vehicleStatus"].Should().Be(VehicleStatePolicy.VehicleStatusActivoRunt);
    }

    [Fact]
    public void Extensiones_BloqueoForzableConToken_ExponePreviewToken_SoloAlSuperAdmin()
    {
        var block = Bloqueo(VehicleStatePolicy.VehicleStatusActivoRunt) with { PreviewToken = "abc123" };

        VehicleStateProblem.Extensiones(block, llamadorEsSuperAdmin: true)["previewToken"].Should().Be("abc123");
        VehicleStateProblem.Extensiones(block, llamadorEsSuperAdmin: false).Should().NotContainKey("previewToken");
    }

    [Theory]
    [InlineData(true, "SuperAdmin", true)]
    [InlineData(false, "SuperAdmin", false)]
    [InlineData(true, "AdminCompany", false)]
    [InlineData(true, "Gestor", false)]
    [InlineData(true, "OtAdmin", false)]
    [InlineData(false, "Gestor", false)]
    public void PuedeForzar_SoloSiLoPideYEsSuperAdmin(bool pedido, string rol, bool esperado)
    {
        // Neutralización de forzarMatricula en preflight-preview y from-consulta (ambos endpoints usan esta función).
        VehicleStateProblem.PuedeForzar(pedido, Principal(rol)).Should().Be(esperado);
    }

    [Fact]
    public void Extensiones_SinToken_NoIncluyePreviewToken()
    {
        VehicleStateProblem.Extensiones(Bloqueo(VehicleStatePolicy.VehicleStatusActivoRunt), true)
            .Should().NotContainKey("previewToken");
    }

    [Theory]
    [InlineData(VehicleStatePolicy.VehicleStatusDesconocido)]
    [InlineData(VehicleStatePolicy.VehicleStatusOrganismoRuntNoHabilitado)]
    public void Extensiones_SuperAdminConBloqueoNoForzable_CanForceFalse(string status)
    {
        var ext = VehicleStateProblem.Extensiones(Bloqueo(status, organismo: null, fecha: null), llamadorEsSuperAdmin: true);

        ext["canForce"].Should().Be(false);
        ext["transitOfficeName"].Should().BeNull();
        ext["registrationDate"].Should().BeNull();
    }

    [Fact]
    public void Extensiones_SinBloqueo_CanForceFalse()
    {
        VehicleStateProblem.Extensiones(null, llamadorEsSuperAdmin: true)["canForce"].Should().Be(false);
    }

    [Fact]
    public void Crear_Es422ConElMismoTituloDeSiempre()
    {
        var problem = VehicleStateProblem.Crear(
            Bloqueo(VehicleStatePolicy.VehicleStatusActivoRunt), llamadorEsSuperAdmin: false)
            .Should().BeOfType<ProblemHttpResult>().Subject;

        problem.StatusCode.Should().Be(422);
        problem.ProblemDetails.Title.Should().Be(VehicleStatePolicy.ErrorCode);
        problem.ProblemDetails.Extensions["canForce"].Should().Be(false);
    }

    [Fact]
    public void Radicacion_ElBloqueoSinteticoEsAprobadoFlit_YForzableParaSuperAdmin()
    {
        var ext = VehicleStateProblem.Extensiones(VehicleStateProblem.RadicacionAprobadoFlit, llamadorEsSuperAdmin: true);

        ext["vehicleStatus"].Should().Be(VehicleStatePolicy.VehicleStatusAprobadoFlit);
        ext["canForce"].Should().Be(true);
    }

    [Theory]
    [InlineData("AdminCompany")]
    [InlineData("Gestor")]
    [InlineData("OtAdmin")]
    public void Forzar_CualquierRolQueNoSeaSuperAdmin_Recibe403(string rol)
    {
        var forbidden = VehicleStateProblem.ForbiddenIfNotSuperAdmin(Principal(rol))
            .Should().BeOfType<ProblemHttpResult>().Subject;

        forbidden.StatusCode.Should().Be(403);
        forbidden.ProblemDetails.Title.Should().Be(MatriculaForzada.SoloSuperAdminErrorCode);
    }

    [Fact]
    public void Forzar_SuperAdmin_NoRecibeRechazo() =>
        VehicleStateProblem.ForbiddenIfNotSuperAdmin(Principal("SuperAdmin")).Should().BeNull();
}
