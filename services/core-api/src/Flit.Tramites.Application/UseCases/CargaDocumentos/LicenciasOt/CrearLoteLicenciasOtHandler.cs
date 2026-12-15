using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos.LicenciasOt;

/// <param name="Principal">Armado por el servidor desde el token: perfil OT, tenant del organismo (nunca del cuerpo).</param>
public sealed record CrearLoteLicenciasOtCommand(
    CargaDocumentosPrincipal Principal,
    string? RolCodigo,
    IReadOnlyCollection<Guid>? InstanceIds,
    string? ClaveIdempotencia);

/// <summary>
/// Épica #14676 (HU #15066, ADR-0100 adenda) — crea el lote de LICENCIAS DE TRÁNSITO del OT con los trámites que marcó en su bandeja.
/// <list type="bullet">
///   <item>Solo perfil OT (<see cref="CargaDocumentosPerfil.Ot"/>) con usuario y tenant del organismo. Con Quipux (solo lectura) la
///   creación se rechaza con <see cref="LicenciasOtErrores.QuipuxReadonly"/> (403), igual que el adjuntar individual.</item>
///   <item>Entran SOLO trámites visibles para el OT (alcance de clientes del organismo y del usuario, varias compañías) y en estado
///   Entregado o Aprobado. Todo lo demás (no existe, de otro organismo, fuera de alcance, otro estado) sale en <c>noDisponibles</c>
///   con el MISMO código y texto: sin pistas.</item>
///   <item>Mismo tope de trámites que el lote de la compañía (100), una carga activa por persona e idempotencia por clave.</item>
///   <item>Nada se lee ni se adjunta aquí: el lote queda en <c>subiendo</c> con su DEK, igual que el de documentos.</item>
/// </list>
/// </summary>
public sealed class CrearLoteLicenciasOtHandler(
    ICargaDocumentosVisibilidad visibilidad,
    ICargaDocumentosEstadoReader estados,
    ICargaDocumentosTramiteReader lector,
    ICargaDocumentosLoteRepository repositorio,
    ICargaDocumentosTemporales temporales,
    ICargaDocumentosOcrSwitch ocrSwitch,
    ICargaLicenciasOtPuerto puerto,
    TimeProvider? reloj = null)
{
    public async Task<CrearLoteCargaDocumentosResultado> HandleAsync(CrearLoteLicenciasOtCommand cmd, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var principal = cmd.Principal;
        var ahora = (reloj ?? TimeProvider.System).GetUtcNow();

        if (principal.Canal != CargaDocumentosCanales.Tramites
            || principal.TipoPrincipal != CargaDocumentosCanales.PrincipalUsuario
            || principal.Perfil != CargaDocumentosPerfil.Ot
            || principal.UsuarioId is not { } usuarioId || usuarioId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return CrearLoteCargaDocumentosResultado.Falla(
                new CargaDocumentosError(CargaDocumentosErrores.CanalNoRegistrado, CargaDocumentosErrores.MensajeCanal));
        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty)
            return CrearLoteCargaDocumentosResultado.Falla(
                new CargaDocumentosError(CargaDocumentosErrores.CompaniaRequerida, CargaDocumentosErrores.MensajeCompaniaRequerida));

        if (await puerto.QuipuxSoloLecturaAsync(tenantId, ct).ConfigureAwait(false))
            return CrearLoteCargaDocumentosResultado.Falla(new CargaDocumentosError(LicenciasOtErrores.QuipuxReadonly, LicenciasOtReglas.MensajeQuipux));

        var clave = string.IsNullOrWhiteSpace(cmd.ClaveIdempotencia) ? null : cmd.ClaveIdempotencia.Trim();
        if (clave is { Length: > CargaDocumentosIdempotencia.MaxLongitudClave })
            return CrearLoteCargaDocumentosResultado.Falla(new CargaDocumentosError(
                CargaDocumentosErrores.ClaveIdempotenciaInvalida,
                $"La clave de idempotencia admite hasta {CargaDocumentosIdempotencia.MaxLongitudClave} caracteres."));

        var ids = (cmd.InstanceIds ?? []).Where(i => i != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0)
            return CrearLoteCargaDocumentosResultado.Falla(
                new CargaDocumentosError(CargaDocumentosErrores.SeleccionVacia, CargaDocumentosErrores.MensajeSeleccionVacia));

        var settings = await repositorio.ObtenerSettingsAsync(ct).ConfigureAwait(false);
        var tope = Math.Min(settings.MaxTramitesPerBatch, GetFaltantesDocumentalesHandler.MaxTramites);
        if (ids.Count > tope)
            return CrearLoteCargaDocumentosResultado.Falla(new CargaDocumentosError(
                CargaDocumentosErrores.ExcedeTopeTramites, CargaDocumentosErrores.MensajeTopeTramites(ids.Count, tope)));

        var hash = CargaDocumentosIdempotencia.CalcularHash(CargaDocumentosTipoLote.LicenciasOt, CargaDocumentosConfirmacion.Manual, ids, []);
        var config = await ocrSwitch.GetAsync(ct).ConfigureAwait(false);
        if (clave is not null
            && await repositorio.ObtenerPorIdempotenciaAsync(tenantId, principal.Canal, clave, ct).ConfigureAwait(false) is { } previo)
        {
            if (previo.PrincipalKey != principalKey || !string.Equals(previo.RequestHash, hash, StringComparison.Ordinal))
                return CrearLoteCargaDocumentosResultado.Falla(
                    new CargaDocumentosError(CargaDocumentosErrores.IdempotenciaConflicto, CargaDocumentosErrores.MensajeIdempotencia));
            await repositorio.RegistrarAuditoriaAsync(
                previo.TenantId, previo.Id, CargaDocumentosAuditEvento.IdempotenciaRepetida, usuarioId, null, ct).ConfigureAwait(false);
            return new CrearLoteCargaDocumentosResultado(LoteCargaDocumentosDto.Desde(previo, settings, config.MaxZipMb), true, [], null);
        }

        // Una carga activa por persona (del tipo que sea: el índice único es por principal).
        var activo = await repositorio.ObtenerActivoAsync(principalKey, ct).ConfigureAwait(false);
        if (activo is not null)
            return CrearLoteCargaDocumentosResultado.Falla(
                new CargaDocumentosError(CargaDocumentosErrores.LoteActivo, CargaDocumentosErrores.MensajeLoteActivo, activo.Id));

        // Visibles para el OT (alcance de clientes del organismo y del usuario) y en Entregado/Aprobado.
        var visibles = await visibilidad.ResolverVisiblesAsync(principal, ids, ct).ConfigureAwait(false);
        var lecturas = visibles.Count == 0
            ? []
            : (await estados.LeerEstadosAsync(visibles, cruzaTenants: true, ct).ConfigureAwait(false))
                .GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.First());
        var elegibles = visibles
            .Where(v => lecturas.TryGetValue(v.Id, out var l) && LicenciasOtReglas.EstadoElegible(l.Status))
            .ToList();
        var incluidos = elegibles.Select(e => e.Id).ToHashSet();
        var noDisponibles = ids
            .Where(i => !incluidos.Contains(i))
            .Select(i => new NoDisponibleLote(i, null, LicenciasOtReglas.NoDisponibleCodigo, LicenciasOtReglas.NoDisponibleMotivo))
            .ToList();
        if (elegibles.Count == 0)
            return CrearLoteCargaDocumentosResultado.Falla(
                new CargaDocumentosError(
                    CargaDocumentosErrores.SinTramitesElegibles,
                    "Solo se cargan licencias en trámites Entregados o Aprobados de tus clientes."),
                noDisponibles);

        var datos = (await lector.LeerDatosAsync(elegibles, cruzaTenants: true, ct).ConfigureAwait(false))
            .GroupBy(d => d.Id).ToDictionary(g => g.Key, g => g.First());
        var tramites = elegibles
            .Select(e =>
            {
                datos.TryGetValue(e.Id, out var d);
                return new NuevoTramiteLote(e.Id, e.ReferenceNumber, e.Plate, d?.ProcedureId ?? string.Empty, d?.Vin, null);
            })
            .ToList();

        var nuevo = new NuevoLoteCarga(
            Guid.CreateVersion7(), tenantId, usuarioId, cmd.RolCodigo, principal.Canal, principal.TipoPrincipal, principalKey,
            CargaDocumentosConfirmacion.Manual, clave, hash, CargaDocumentosOrigen.PorTramite, config.OcrEnabled,
            temporales.GenerarDekEnvuelta(), tramites, ahora, CargaDocumentosTipoLote.LicenciasOt);
        var creado = await repositorio.CrearAsync(nuevo, ct).ConfigureAwait(false);

        return creado.Estado switch
        {
            CrearLoteCargaEstado.LoteActivo => CrearLoteCargaDocumentosResultado.Falla(new CargaDocumentosError(
                CargaDocumentosErrores.LoteActivo, CargaDocumentosErrores.MensajeLoteActivo, creado.LoteActivoId)),
            CrearLoteCargaEstado.IdempotenciaConflicto => CrearLoteCargaDocumentosResultado.Falla(
                new CargaDocumentosError(CargaDocumentosErrores.IdempotenciaConflicto, CargaDocumentosErrores.MensajeIdempotencia)),
            CrearLoteCargaEstado.Repetido => new CrearLoteCargaDocumentosResultado(
                LoteCargaDocumentosDto.Desde(creado.Lote!, settings, config.MaxZipMb), true, [], null),
            _ => new CrearLoteCargaDocumentosResultado(
                LoteCargaDocumentosDto.Desde(creado.Lote!, settings, config.MaxZipMb), false, noDisponibles, null),
        };
    }
}

/// <summary>Códigos propios del lote de licencias (los demás son los de <see cref="CargaDocumentosErrores"/>).</summary>
public static class LicenciasOtErrores
{
    /// <summary>403: el organismo opera con Quipux (solo lectura). Mismo código que el adjuntar individual.</summary>
    public const string QuipuxReadonly = "QUIPUX_READONLY";

    /// <summary>403: el usuario no tiene un organismo de tránsito activo.</summary>
    public const string SinOrganismo = "sin_organismo";

    /// <summary>409: la persona pidió el lote de licencias pero el lote es de otro tipo (o al revés). Se muestra como no encontrado.</summary>
    public const string TipoDeLoteInvalido = "lote_no_encontrado";

    public const string ArchivosRepetidos = "decision_no_marcable";
}
