using System.Security.Claims;
using Flit.Api.Authorization;
using Flit.Tramites.Domain.Tramites.ValueObjects;
using Microsoft.AspNetCore.Http;

namespace Flit.Api.Endpoints.Tramites;

/// <summary>
/// 422 <see cref="VehicleStatePolicy.ErrorCode"/> (CF-03, «vehículo ya matriculado») en UNA sola forma para
/// el preflight, la consulta/creación del paso 1 y la radicación. Además del <c>vehicleStatus</c> y el
/// <c>procedureType</c> del contrato original (Feature #10862), lleva lo que necesita el modal de «Forzar
/// matrícula»: <c>transitOfficeName</c> y <c>registrationDate</c> (organismo y fecha con los que el
/// vehículo ya figura matriculado; <c>null</c> si la fuente no los trae) y <c>canForce</c>.
///
/// <para><c>canForce</c> es <c>true</c> SOLO si el llamador es SuperAdmin Y el bloqueo es de «ya matriculado»
/// (RUNT <c>ACTIVO</c> o <c>APROBADO_FLIT</c>). Para cualquier otro rol es <c>false</c> y el 422 queda
/// idéntico al de siempre.</para>
/// </summary>
internal static class VehicleStateProblem
{
    internal const string Detail = "El vehículo ya se encuentra matriculado: no es válido para este tipo de trámite.";

    /// <summary>Bloqueo sintético para la radicación: el segundo momento solo evalúa la fuente FLIT (matrícula APROBADA).</summary>
    internal static readonly VehicleStateBlock RadicacionAprobadoFlit = new(
        VehicleStatePolicy.VehicleStatusAprobadoFlit,
        VehicleStatePolicy.ProcedureTypeMatriculaInicial,
        VehicleStateSource.Flit);

    /// <summary>
    /// Forzar matrícula es EXCLUSIVO del Admin FLIT (SuperAdmin), en todos los ambientes: 403
    /// <see cref="MatriculaForzada.SoloSuperAdminErrorCode"/> para cualquier otro rol; <c>null</c> si puede.
    /// </summary>
    internal static IResult? ForbiddenIfNotSuperAdmin(ClaimsPrincipal user) =>
        CompanyTenantAccess.IsSuperAdmin(user)
            ? null
            : Results.Problem(
                statusCode: 403,
                title: MatriculaForzada.SoloSuperAdminErrorCode,
                detail: "Solo el administrador de FLIT puede forzar la matrícula de un vehículo ya matriculado.");

    /// <summary>
    /// Neutraliza el pedido de forzar: solo vale si lo pide el cliente Y el llamador es SuperAdmin. Los
    /// endpoints que aceptan <c>forzarMatricula</c> en el body pasan SIEMPRE por aquí.
    /// </summary>
    internal static bool PuedeForzar(bool pedido, ClaimsPrincipal user) =>
        pedido && CompanyTenantAccess.IsSuperAdmin(user);

    internal static IResult Crear(VehicleStateBlock? block, bool llamadorEsSuperAdmin) =>
        Results.Problem(
            statusCode: 422,
            title: VehicleStatePolicy.ErrorCode,
            detail: Detail,
            extensions: Extensiones(block, llamadorEsSuperAdmin));

    internal static Dictionary<string, object?> Extensiones(VehicleStateBlock? block, bool llamadorEsSuperAdmin)
    {
        var ext = new Dictionary<string, object?>
        {
            ["vehicleStatus"] = block?.VehicleStatus,
            ["procedureType"] = block?.ProcedureType,
            ["canForce"] = llamadorEsSuperAdmin && block is { Forzable: true },
            ["transitOfficeName"] = block?.TransitOfficeName,
            ["registrationDate"] = block?.RegistrationDate,
        };

        // Solo el preview del paso 1 lo trae (bloqueo forzable) y SOLO para quien puede forzar (SuperAdmin):
        // token de la consulta ya hecha al proveedor, para que «Forzar matrícula» la reuse en vez de consultar
        // otra vez. Ausente en el resto de 422 y para cualquier otro rol.
        if (llamadorEsSuperAdmin && block is { Forzable: true, PreviewToken: { Length: > 0 } token })
            ext["previewToken"] = token;

        return ext;
    }
}
