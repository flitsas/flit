using Flit.Tramites.Domain.Repositories;

namespace Flit.Tramites.Application.UseCases.CargaDocumentos;

/// <summary>Un trámite identificado por su ID legible (radicado), por su placa o por ambos (canales sin UI).</summary>
public sealed record CargaDocumentosReferencia(string? Id, string? Placa);

/// <summary>
/// Trámite que no entra en la consulta. <c>InstanceId</c> viene solo cuando el usuario lo pidió por id o cuando el trámite
/// se ve pero no admite cambios; <c>Referencia</c> es lo que el solicitante escribió (ID o placa) para ubicar la fila.
/// </summary>
public sealed record NoDisponibleLoteDto(Guid? InstanceId, string? Referencia, string Codigo, string Motivo);

public sealed record FaltantesLoteResponse(
    IReadOnlyList<TramiteFaltantesDto> Items,
    IReadOnlyList<NoDisponibleLoteDto> NoDisponibles);

/// <summary>La petición no trae ningún trámite (ni ids ni referencias).</summary>
public sealed class SeleccionVaciaException()
    : InvalidOperationException("Selecciona al menos un trámite.");

/// <summary>
/// Épica #14676 (HU #14993, ADR-0100 §17) — punto de entrada de la consulta de faltantes por lote, agnóstico del canal: recibe
/// el principal y la selección (ids de instancia y/o referencias por ID o placa) y compone
/// <see cref="ResolverTramitesCargablesHandler"/> y <see cref="GetFaltantesDocumentalesHandler"/>. No lee el HTTP ni la UI.
/// <list type="bullet">
///   <item>Vacía → <see cref="SeleccionVaciaException"/>; más de <see cref="GetFaltantesDocumentalesHandler.MaxTramites"/> en total
///   → <see cref="ExcedeTopeTramitesException"/> ANTES de leer nada.</item>
///   <item>Duplicados (mismo id, o dos referencias al mismo trámite) se procesan una sola vez.</item>
///   <item>ID/placa se buscan SOLO dentro de la compañía del principal y se filtran por la misma visibilidad: fuera de alcance,
///   inexistente o placa ambigua dan el mismo «no encontrado», sin pistas. Perfil OT: las referencias no se resuelven aún (su
///   universo es multi-compañía) y salen como «no encontrado».</item>
/// </list>
/// </summary>
public sealed class ConsultarFaltantesLoteHandler(
    ResolverTramitesCargablesHandler cargables,
    GetFaltantesDocumentalesHandler faltantes,
    ICargaDocumentosReferenciaReader referencias)
{
    public async Task<FaltantesLoteResponse> HandleAsync(
        CargaDocumentosPrincipal principal,
        IReadOnlyCollection<Guid>? instanceIds,
        IReadOnlyCollection<CargaDocumentosReferencia>? tramites,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var ids = (instanceIds ?? []).Where(i => i != Guid.Empty).Distinct().ToList();
        var refs = NormalizarReferencias(tramites);

        var total = ids.Count + refs.Count;
        if (total == 0)
            throw new SeleccionVaciaException();
        if (total > GetFaltantesDocumentalesHandler.MaxTramites)
            throw new ExcedeTopeTramitesException(total, GetFaltantesDocumentalesHandler.MaxTramites);

        var noDisponibles = new List<NoDisponibleLoteDto>();
        var referenciaPorInstancia = new Dictionary<Guid, string>();
        var aConsultar = new List<Guid>(ids);

        if (refs.Count > 0)
        {
            var (resueltos, fallidos) = await ResolverReferenciasAsync(principal, refs, ct).ConfigureAwait(false);
            noDisponibles.AddRange(fallidos);
            foreach (var (instanceId, referencia) in resueltos)
            {
                if (aConsultar.Contains(instanceId))
                    continue; // ya venía por id: una sola vez
                aConsultar.Add(instanceId);
                referenciaPorInstancia[instanceId] = referencia;
            }
        }

        if (aConsultar.Count == 0)
            return new FaltantesLoteResponse([], noDisponibles);

        var respuesta = await faltantes.HandleAsync(principal, aConsultar, ct).ConfigureAwait(false);
        foreach (var n in respuesta.NoDisponibles)
        {
            noDisponibles.Add(new NoDisponibleLoteDto(
                n.InstanceId,
                referenciaPorInstancia.GetValueOrDefault(n.InstanceId),
                n.Codigo,
                n.Motivo));
        }

        return new FaltantesLoteResponse(respuesta.Items, noDisponibles);
    }

    private async Task<(List<(Guid InstanceId, string Referencia)> Resueltos, List<NoDisponibleLoteDto> Fallidos)>
        ResolverReferenciasAsync(
            CargaDocumentosPrincipal principal, IReadOnlyList<ReferenciaNormalizada> refs, CancellationToken ct)
    {
        var resueltos = new List<(Guid, string)>();
        var fallidos = new List<NoDisponibleLoteDto>();

        NoDisponibleLoteDto NoEncontrada(ReferenciaNormalizada r) => new(
            null, r.Texto, CargaDocumentosNoDisponible.NoEncontrado, CargaDocumentosNoDisponible.MotivoNoEncontrado);

        // Sin tenant, canal ajeno u OT: no hay universo seguro donde buscar. Falla cerrado, igual que «no existe».
        if (principal.Perfil == CargaDocumentosPerfil.Ot
            || !string.Equals(principal.Canal, CargaDocumentosCanales.Tramites, StringComparison.Ordinal)
            || principal.TenantId is not { } tenantId || tenantId == Guid.Empty)
        {
            fallidos.AddRange(refs.Select(NoEncontrada));
            return (resueltos, fallidos);
        }

        var candidatos = await referencias
            .BuscarAsync(
                tenantId,
                [.. refs.Where(r => r.Id is not null).Select(r => r.Id!).Distinct()],
                [.. refs.Where(r => r.Id is null && r.Placa is not null).Select(r => r.Placa!).Distinct()],
                ct)
            .ConfigureAwait(false);

        // Los candidatos pasan por la MISMA regla de visibilidad y estado que cualquier consulta.
        var evaluados = candidatos.Count == 0
            ? new TramitesCargables([], [])
            : await cargables.HandleAsync(principal, [.. candidatos.Select(c => c.Id)], ct).ConfigureAwait(false);
        var elegibles = evaluados.Elegibles.Select(e => e.Id).ToHashSet();
        var noDisp = evaluados.NoDisponibles.ToDictionary(n => n.InstanceId);

        foreach (var r in refs)
        {
            var coinciden = candidatos.Where(c => r.Coincide(c)).ToList();
            var ok = coinciden.Where(c => elegibles.Contains(c.Id)).ToList();

            if (ok.Count == 1)
            {
                resueltos.Add((ok[0].Id, r.Texto));
            }
            else if (ok.Count == 0 && coinciden.Count == 1
                     && noDisp.TryGetValue(coinciden[0].Id, out var motivo)
                     && motivo.Codigo != CargaDocumentosNoDisponible.NoEncontrado)
            {
                // Se ve pero no admite cambios: es un trámite del propio alcance, se puede decir por qué.
                fallidos.Add(new NoDisponibleLoteDto(coinciden[0].Id, r.Texto, motivo.Codigo, motivo.Motivo));
            }
            else
            {
                // Inexistente, de otro alcance o placa ambigua: indistinguibles.
                fallidos.Add(NoEncontrada(r));
            }
        }

        return (resueltos, fallidos);
    }

    private static List<ReferenciaNormalizada> NormalizarReferencias(IReadOnlyCollection<CargaDocumentosReferencia>? tramites)
    {
        var salida = new List<ReferenciaNormalizada>();
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in tramites ?? [])
        {
            if (t is null)
                continue;
            var id = string.IsNullOrWhiteSpace(t.Id) ? null : t.Id.Trim().ToUpperInvariant();
            var placa = NormalizarPlaca(t.Placa);
            if (id is null && placa is null)
                continue;

            var r = new ReferenciaNormalizada(id, placa);
            if (vistos.Add(r.Clave))
                salida.Add(r);
        }

        return salida;
    }

    internal static string? NormalizarPlaca(string? placa)
    {
        if (string.IsNullOrWhiteSpace(placa))
            return null;
        var limpia = new string(placa.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();
        return limpia.Length == 0 ? null : limpia;
    }

    private sealed record ReferenciaNormalizada(string? Id, string? Placa)
    {
        public string Clave => $"{Id}|{Placa}";

        /// <summary>Lo que el solicitante escribió, para ubicar la fila en la respuesta.</summary>
        public string Texto => Id ?? Placa!;

        /// <summary>Por ID (y la placa, si también vino, debe ser la del trámite) o, sin ID, por placa.</summary>
        public bool Coincide(ProcedureInstanceRef c)
        {
            if (Id is not null)
            {
                return string.Equals(c.ReferenceNumber?.Trim(), Id, StringComparison.OrdinalIgnoreCase)
                    && (Placa is null || Placa == NormalizarPlaca(c.Plate));
            }

            return Placa == NormalizarPlaca(c.Plate);
        }
    }
}
