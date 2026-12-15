using Flit.Tramites.Application.Storage;
using Flit.Tramites.Domain.Entities.CargaDocumentos;
using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>Petición de crear un lote. <c>Principal</c> lo arma el servidor desde el token: el cliente no elige canal ni tenant.</summary>
public sealed record CrearLoteCargaDocumentosCommand(
    CargaDocumentosPrincipal Principal,
    string? RolCodigo,
    string? Origen,
    string? Confirmacion,
    IReadOnlyCollection<Guid>? InstanceIds,
    IReadOnlyCollection<TramiteSolicitado>? Tramites,
    string? ClaveIdempotencia);

/// <param name="Lote">El lote creado o, en una repetición idempotente, el ya existente.</param>
/// <param name="Repetido"><c>true</c> si la clave de idempotencia ya había creado este lote (HTTP 200 en vez de 201).</param>
/// <param name="NoDisponibles">Trámites pedidos que no entraron (no editables, no encontrados, placa ambigua).</param>
public sealed record CrearLoteCargaDocumentosResultado(
    LoteCargaDocumentosDto? Lote,
    bool Repetido,
    IReadOnlyList<NoDisponibleLote> NoDisponibles,
    CargaDocumentosError? Error)
{
    public bool Creado => Error is null && Lote is not null;

    internal static CrearLoteCargaDocumentosResultado Falla(CargaDocumentosError error, IReadOnlyList<NoDisponibleLote>? noDisponibles = null) =>
        new(null, false, noDisponibles ?? [], error);
}

/// <summary>
/// Épica #14676 (HU #14997, ADR-0100 §5.3) — crea el lote de carga masiva: valida canal/modo/tope, resuelve los trámites que el
/// principal VE y puede editar, congela ese conjunto y deja el lote en <c>subiendo</c> con su DEK. No lee archivos ni arranca
/// análisis alguno (eso es F3). Un lote activo por principal; idempotencia por (compañía, canal, clave).
/// </summary>
public sealed class CrearLoteCargaDocumentosHandler(
    CargaDocumentosResolverTramites resolver,
    ICargaDocumentosTramiteReader lector,
    ICargaDocumentosLoteRepository repositorio,
    ICargaDocumentosTemporales temporales,
    ICargaDocumentosOcrSwitch ocrSwitch,
    TimeProvider? reloj = null)
{
    /// <summary>Canales que el servicio atiende HOY (catálogo de la Épica #14296; el resto se agrega con su propio alcance).</summary>
    public static readonly IReadOnlySet<string> CanalesRegistrados = new HashSet<string>(StringComparer.Ordinal)
    {
        CargaDocumentosCanales.Tramites,
    };

    public async Task<CrearLoteCargaDocumentosResultado> HandleAsync(CrearLoteCargaDocumentosCommand cmd, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var principal = cmd.Principal;
        var ahora = (reloj ?? TimeProvider.System).GetUtcNow();

        // 1) Canal y principal: los fija el servidor, pero el servicio rechaza lo que no atiende.
        if (!CanalesRegistrados.Contains(principal.Canal)
            || principal.TipoPrincipal != CargaDocumentosCanales.PrincipalUsuario
            || principal.UsuarioId is not { } usuarioId || usuarioId == Guid.Empty
            || !Guid.TryParse(principal.Clave, out var principalKey) || principalKey == Guid.Empty)
            return CrearLoteCargaDocumentosResultado.Falla(
                new CargaDocumentosError(CargaDocumentosErrores.CanalNoRegistrado, CargaDocumentosErrores.MensajeCanal));

        if (principal.TenantId is not { } tenantId || tenantId == Guid.Empty)
            return CrearLoteCargaDocumentosResultado.Falla(
                new CargaDocumentosError(CargaDocumentosErrores.CompaniaRequerida, CargaDocumentosErrores.MensajeCompaniaRequerida));

        // 2) Modo de entrada y de confirmación.
        var origen = cmd.Origen?.Trim();
        if (!CargaDocumentosOrigen.EsValido(origen))
            return CrearLoteCargaDocumentosResultado.Falla(new CargaDocumentosError(
                CargaDocumentosErrores.OrigenInvalido, "Indica si cargas por trámite o con un zip."));

        var confirmacion = string.IsNullOrWhiteSpace(cmd.Confirmacion) ? CargaDocumentosConfirmacion.Manual : cmd.Confirmacion.Trim();
        if (confirmacion == CargaDocumentosConfirmacion.AutomaticaPorRegla)
            return CrearLoteCargaDocumentosResultado.Falla(new CargaDocumentosError(
                CargaDocumentosErrores.ConfirmacionAutomaticaNoHabilitada, CargaDocumentosErrores.MensajeConfirmacionAutomatica));
        if (confirmacion != CargaDocumentosConfirmacion.Manual)
            return CrearLoteCargaDocumentosResultado.Falla(new CargaDocumentosError(
                CargaDocumentosErrores.ConfirmacionInvalida, "El modo de confirmación no es válido."));

        var clave = string.IsNullOrWhiteSpace(cmd.ClaveIdempotencia) ? null : cmd.ClaveIdempotencia.Trim();
        if (clave is { Length: > CargaDocumentosIdempotencia.MaxLongitudClave })
            return CrearLoteCargaDocumentosResultado.Falla(new CargaDocumentosError(
                CargaDocumentosErrores.ClaveIdempotenciaInvalida,
                $"La clave de idempotencia admite hasta {CargaDocumentosIdempotencia.MaxLongitudClave} caracteres."));

        // 3) Selección y tope de trámites (contrato funcional: 100; lo guarda también el CHECK de la base).
        var ids = (cmd.InstanceIds ?? []).Where(i => i != Guid.Empty).Distinct().ToList();
        var referencias = (cmd.Tramites ?? [])
            .Where(t => CargaDocumentosResolverTramites.NormalizarId(t.Id).Length > 0 || CargaDocumentosResolverTramites.NormalizarPlaca(t.Placa).Length > 0)
            .DistinctBy(t => (CargaDocumentosResolverTramites.NormalizarId(t.Id), CargaDocumentosResolverTramites.NormalizarPlaca(t.Placa)))
            .ToList();
        var pedidos = ids.Count + referencias.Count;
        if (pedidos == 0)
            return CrearLoteCargaDocumentosResultado.Falla(
                new CargaDocumentosError(CargaDocumentosErrores.SeleccionVacia, CargaDocumentosErrores.MensajeSeleccionVacia));

        var settings = await repositorio.ObtenerSettingsAsync(ct).ConfigureAwait(false);
        var tope = Math.Min(settings.MaxTramitesPerBatch, GetFaltantesDocumentalesHandler.MaxTramites);
        if (pedidos > tope)
            return CrearLoteCargaDocumentosResultado.Falla(new CargaDocumentosError(
                CargaDocumentosErrores.ExcedeTopeTramites, CargaDocumentosErrores.MensajeTopeTramites(pedidos, tope)));

        // 4) Idempotencia: antes de mirar «lote activo», porque el lote que esta clave creó ES el activo.
        var hash = CargaDocumentosIdempotencia.CalcularHash(
            origen!, confirmacion, ids, referencias.Select(r => (r.Id, r.Placa)));
        var config = await ocrSwitch.GetAsync(ct).ConfigureAwait(false);
        if (clave is not null)
        {
            var previo = await repositorio.ObtenerPorIdempotenciaAsync(tenantId, principal.Canal, clave, ct).ConfigureAwait(false);
            if (previo is not null)
                return await ResolverRepeticionAsync(previo, principalKey, hash, usuarioId, settings, config, ct).ConfigureAwait(false);
        }

        // 5) Un lote activo por principal.
        var activo = await repositorio.ObtenerActivoAsync(principalKey, ct).ConfigureAwait(false);
        if (activo is not null)
            return CrearLoteCargaDocumentosResultado.Falla(
                new CargaDocumentosError(CargaDocumentosErrores.LoteActivo, CargaDocumentosErrores.MensajeLoteActivo, activo.Id));

        // 6) Trámites que el principal ve y puede editar (mismo filtro del listado; OT con su alcance de clientes).
        var resolucion = await resolver.ResolverAsync(principal, ids, referencias, ct).ConfigureAwait(false);
        if (resolucion.Elegibles.Count == 0)
            return CrearLoteCargaDocumentosResultado.Falla(
                new CargaDocumentosError(CargaDocumentosErrores.SinTramitesElegibles, "Ninguno de los trámites pedidos admite carga de documentos."),
                resolucion.NoDisponibles);

        var datos = (await lector.LeerDatosAsync(
                resolucion.Elegibles.Select(e => e.Instancia).ToList(), principal.Perfil == CargaDocumentosPerfil.Ot, ct)
            .ConfigureAwait(false))
            .GroupBy(d => d.Id).ToDictionary(g => g.Key, g => g.First());

        var tramites = resolucion.Elegibles
            .Select(e =>
            {
                datos.TryGetValue(e.Instancia.Id, out var d);
                return new NuevoTramiteLote(
                    e.Instancia.Id, e.Instancia.ReferenceNumber, e.Instancia.Plate, d?.ProcedureId ?? string.Empty, d?.Vin, e.ReferenciaPedida);
            })
            .ToList();

        // 7) Crear. El índice único cubre la carrera entre dos creaciones simultáneas.
        var nuevo = new NuevoLoteCarga(
            Guid.CreateVersion7(), tenantId, usuarioId, cmd.RolCodigo, principal.Canal, principal.TipoPrincipal, principalKey,
            confirmacion, clave, hash, origen!, config.OcrEnabled, temporales.GenerarDekEnvuelta(), tramites, ahora);
        var creado = await repositorio.CrearAsync(nuevo, ct).ConfigureAwait(false);

        switch (creado.Estado)
        {
            case CrearLoteCargaEstado.LoteActivo:
                return CrearLoteCargaDocumentosResultado.Falla(new CargaDocumentosError(
                    CargaDocumentosErrores.LoteActivo, CargaDocumentosErrores.MensajeLoteActivo, creado.LoteActivoId));
            case CrearLoteCargaEstado.IdempotenciaConflicto:
                return CrearLoteCargaDocumentosResultado.Falla(
                    new CargaDocumentosError(CargaDocumentosErrores.IdempotenciaConflicto, CargaDocumentosErrores.MensajeIdempotencia));
            case CrearLoteCargaEstado.Repetido:
                return new CrearLoteCargaDocumentosResultado(
                    LoteCargaDocumentosDto.Desde(creado.Lote!, settings, config.MaxZipMb), true, [], null);
            default:
                return new CrearLoteCargaDocumentosResultado(
                    LoteCargaDocumentosDto.Desde(creado.Lote!, settings, config.MaxZipMb), false, resolucion.NoDisponibles, null);
        }
    }

    private async Task<CrearLoteCargaDocumentosResultado> ResolverRepeticionAsync(
        CargaDocumentosBatch previo, Guid principalKey, string hash, Guid usuarioId,
        CargaDocumentosSettings settings, CargaDocumentosOcrConfig config, CancellationToken ct)
    {
        // Otra persona con la misma clave recibe el mismo conflicto que un contenido distinto: no se revela de quién es el lote.
        if (previo.PrincipalKey != principalKey || !string.Equals(previo.RequestHash, hash, StringComparison.Ordinal))
            return CrearLoteCargaDocumentosResultado.Falla(
                new CargaDocumentosError(CargaDocumentosErrores.IdempotenciaConflicto, CargaDocumentosErrores.MensajeIdempotencia));

        await repositorio.RegistrarAuditoriaAsync(
            previo.TenantId, previo.Id, CargaDocumentosAuditEvento.IdempotenciaRepetida, usuarioId, null, ct).ConfigureAwait(false);
        return new CrearLoteCargaDocumentosResultado(
            LoteCargaDocumentosDto.Desde(previo, settings, config.MaxZipMb), true, [], null);
    }
}
