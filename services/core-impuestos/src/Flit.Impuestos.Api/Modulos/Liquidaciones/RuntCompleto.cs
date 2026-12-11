using System.Text.Json;
using System.Text.Json.Nodes;
using Flit.Impuestos.Api.Modulos.Backoffice;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Configuracion;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Modulos.Ejecucion;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Liquidaciones;

/// <summary>
/// <c>GET /liquidaciones/{id}/items/{itemId}/runt</c> (HU #14959 C7, D14; impuestos.v1.yaml <c>RuntCompleto</c>): el JSON del RUNT
/// guardado con la consulta del ítem, por secciones (información general, datos técnicos, SOAT, RTM, propietarios, gravámenes y
/// limitaciones). Permiso: el de ver al propietario en el detalle (<c>impuestos.liquidaciones.ver</c>; sin permiso nuevo). Cada
/// lectura deja una fila en <c>auditoria_lectura_backoffice</c> con quién, cuándo y el ítem (recurso <c>runt_completo:{itemId}</c>)
/// antes de leer: si no se puede auditar, no se lee. Sin descarga ni exportación. <c>disponible=false</c> con
/// <c>sin_consulta</c> (el ítem no consultó el RUNT) o <c>cuerpo_no_disponible</c> (formateo fallido o consulta anterior al cuerpo).
/// Sujeto al gate G-12 (ADR-0098).
/// </summary>
/// <example>
/// <code>
/// GET /api/v1/impuestos/liquidaciones/{id}/items/{itemId}/runt
/// // { "disponible": true, "motivo": null, "consultadoEn": "…", "secciones": { "informacionGeneral": {…}, "soat": [ … ] } }
/// </code>
/// </example>
internal static class RuntCompleto
{
    public const string SinConsulta = "sin_consulta";
    public const string PrefijoRecurso = "runt_completo:";

    public static void Map(RouteGroupBuilder liquidaciones)
    {
        ArgumentNullException.ThrowIfNull(liquidaciones);
        liquidaciones.MapGet("/{id:guid}/items/{itemId:guid}/runt", RuntAsync).RequirePermiso(Permisos.LiquidacionesVer).WithName("RespuestaRuntItem");
    }

    private static async Task<IResult> RuntAsync(
        Guid id, Guid itemId, HttpContext http, UsuarioActual usuario, ServicioConfiguracion configuracion, AmbitoDeLaEmpresa ambito,
        AlmacenCredenciales almacen, IProteccionImpuestos proteccion, AuditoriaLecturaBackoffice auditoria, CancellationToken ct)
    {
        var (empresa, _) = await LiquidacionesEndpoints.EmpresaDeLecturaAsync(http.Request.Query[EmpresaExplicita.Parametro], usuario, configuracion, ambito, auditoria, ct).ConfigureAwait(false);
        Guid? consultaId;
        await using (var db = almacen.ContextoDe(empresa))
        {
            var item = await db.Set<LiquidacionItem>().AsNoTracking().Where(i => i.Id == itemId && i.LiquidacionId == id)
                .Select(i => new { i.ConsultaRuntId }).SingleOrDefaultAsync(ct).ConfigureAwait(false)
                ?? throw ErroresLiquidaciones.ItemNoEncontrado();
            consultaId = item.ConsultaRuntId;
        }

        await auditoria.RegistrarAsync(empresa, PrefijoRecurso + itemId.ToString(), ct).ConfigureAwait(false);
        if (consultaId is not Guid consulta)
            return Results.Ok(new { disponible = false, motivo = SinConsulta, consultadoEn = (DateTimeOffset?)null, secciones = (object?)null });

        await using var lectura = almacen.ContextoDe(empresa);
        var fila = await lectura.Set<ConsultaRuntGuardada>().AsNoTracking().Where(c => c.Id == consulta)
            .Select(c => new { c.ConsultadoEn, c.DatosCifrado }).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (fila is null)
            return Results.Ok(new { disponible = false, motivo = SinConsulta, consultadoEn = (DateTimeOffset?)null, secciones = (object?)null });

        var secciones = Secciones(Cuerpo(proteccion, fila.DatosCifrado));
        return secciones is null
            ? Results.Ok(new { disponible = false, motivo = DatosRuntGuardados.CuerpoNoDisponible, consultadoEn = (DateTimeOffset?)fila.ConsultadoEn, secciones = (object?)null })
            : Results.Ok(new { disponible = true, motivo = (string?)null, consultadoEn = (DateTimeOffset?)fila.ConsultadoEn, secciones = (object?)secciones });
    }

    private static string? Cuerpo(IProteccionImpuestos proteccion, byte[] cifrado)
    {
        try
        {
            return JsonSerializer.Deserialize<DatosRuntGuardados>(proteccion.DesprotegerPii(cifrado))?.Cuerpo;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Secciones del JSON de <c>VehiculoIntempo</c> (nombres de <c>JsonFormatter</c> de protobuf): RTM = <c>tecnoMecanica</c>,
    /// propietarios = <c>propietariosActuales</c> (o <c>owner</c>), gravámenes = <c>garantiasMobiliarias</c> + <c>garantiasFavorDe</c>,
    /// limitaciones = <c>limitacionPropiedad</c>. Null si no hay cuerpo o no es un objeto JSON.
    /// </summary>
    internal static object? Secciones(string? cuerpo)
    {
        if (string.IsNullOrWhiteSpace(cuerpo))
            return null;
        JsonObject? raiz;
        try
        {
            raiz = JsonNode.Parse(cuerpo) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        if (raiz is null)
            return null;
        return new
        {
            informacionGeneral = raiz["informacionGeneral"] as JsonObject,
            datosTecnicos = raiz["datosTecnicos"] as JsonObject,
            soat = Lista(raiz, "soat"),
            rtm = Lista(raiz, "tecnoMecanica"),
            propietarios = Lista(raiz, "propietariosActuales") is { Count: > 0 } actuales ? actuales : Lista(raiz, "owner"),
            gravamenes = new JsonArray([.. Lista(raiz, "garantiasMobiliarias").Concat(Lista(raiz, "garantiasFavorDe")).Select(n => n?.DeepClone())]),
            limitaciones = Lista(raiz, "limitacionPropiedad"),
        };
    }

    private static JsonArray Lista(JsonObject raiz, string nombre) =>
        raiz[nombre] is JsonArray lista ? new JsonArray([.. lista.Select(n => n?.DeepClone())]) : [];
}
