using System.Text.Json;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;

namespace Flit.Tramites.Application.UseCases.ProcedureInstances;

/// <param name="Observacion">Texto de la observación del FUR. Nulo o vacío limpia la observación.</param>
public sealed record GuardarFurObservacionesRequest(string? Observacion);

/// <param name="Observacion">Observación vigente tras guardar (<c>null</c> si quedó vacía).</param>
/// <param name="Cambio"><c>false</c> si el texto era idéntico al vigente: no se regeneró ni se registró evento.</param>
/// <param name="FurRegenerado">
/// <c>true</c> si el FUR se regeneró con la observación. <c>false</c> si no hubo cambio o si la regeneración falló
/// (<paramref name="ErrorRegeneracion"/>): la observación queda guardada y el siguiente intento la regenera.
/// </param>
public sealed record GuardarFurObservacionesResult(
    string? Observacion,
    bool Cambio,
    bool FurRegenerado,
    string? ErrorRegeneracion);

/// <summary>
/// HU #14949 (Feature #14942) — guarda la observación del FUR con el trámite en <c>entregado</c>. La observación VA AL
/// FUR (reutiliza el field value <c>fur_observations</c> que ya compone el recuadro de observaciones, ver
/// <c>FurObservacionesComposer</c>) y deja un evento de control <see cref="EventoTipo"/> en la bitácora.
/// <para>NO es un cambio de estado: no escribe <c>procedure_instance_status_history</c> ni <c>dato_modificado</c>
/// (por eso no usa el PATCH de field-values, que además rechaza fuera de borrador/subsanación). Como adjuntar la licencia
/// de tránsito, invalida los consolidados y regenera el FUR para que el documento ya refleje la observación.</para>
/// </summary>
public sealed class GuardarFurObservacionesHandler(
    IProcedureInstanceRepository repo,
    IExpedienteHotDocumentsRegenerator regenerador)
{
    /// <summary>Evento de control en el tracking (la UI lo pinta junto al historial, sin ser una línea de estado).</summary>
    public const string EventoTipo = "observacion_fur_actualizada";

    /// <summary>Clave del field value que alimenta el recuadro de observaciones del FUR.</summary>
    public const string FieldKey = "fur_observations";

    public const string EstadoInvalido = "estado_invalido";
    public const string ObservacionDemasiadoLarga = "observacion_demasiado_larga";

    /// <summary>Tope de caracteres de la observación (ya recortada).</summary>
    public const int MaxObservacion = 2000;

    public async Task<(GuardarFurObservacionesResult? Result, string? Error)> HandleAsync(
        Guid id,
        Guid tenantId,
        GuardarFurObservacionesRequest request,
        Guid? actorUserId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var texto = request.Observacion?.Trim();
        if (string.IsNullOrEmpty(texto))
            texto = null;
        if (texto is not null && texto.Length > MaxObservacion)
            return (null, ObservacionDemasiadoLarga);

        var instance = await repo.GetByIdWithDetailsAsync(id, tenantId, ct).ConfigureAwait(false);
        if (instance is null)
            return (null, "not_found");

        if (!string.Equals(instance.Status, TramiteEstado.Entregado, StringComparison.Ordinal))
            return (null, EstadoInvalido);

        var now = DateTimeOffset.UtcNow;
        var existing = instance.FieldValues.FirstOrDefault(f => f.FieldKey == FieldKey);
        var anterior = string.IsNullOrWhiteSpace(existing?.ValueText) ? null : existing!.ValueText!.Trim();

        if (string.Equals(anterior, texto, StringComparison.Ordinal))
            return (new GuardarFurObservacionesResult(texto, Cambio: false, FurRegenerado: false, ErrorRegeneracion: null), null);

        if (existing is not null)
        {
            existing.ValueText = texto;
            existing.Source = "user";
            existing.UpdatedAt = now;
        }
        else
        {
            var fieldValue = new ProcedureInstanceFieldValue
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ProcedureInstanceId = id,
                FormFieldId = await repo.GetFormFieldIdByKeyAsync(instance.ProcedureTypeId, FieldKey, ct).ConfigureAwait(false),
                FieldKey = FieldKey,
                ValueText = texto,
                Source = "user",
                CreatedAt = now,
            };
            instance.FieldValues.Add(fieldValue);
            // PK store-generated con Id ya seteado: Added explícito para forzar INSERT.
            repo.Add(fieldValue);
        }

        // Como adjuntar la LT: cambia el contenido del expediente, el consolidado persistido ya no es el vigente.
        instance.InvalidarConsolidados();

        // Evento de control: quién, cuándo y el texto (nota operativa del FUR, igual que `observacion` de
        // documento_cargado_admin; no incluye datos personales del solicitante). NO toca el historial de estados.
        await repo.AddEventAsync(new ProcedureInstanceEvent
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ProcedureInstanceId = id,
            Tipo = EventoTipo,
            Payload = JsonSerializer.Serialize(new
            {
                observacion = texto,
                observacion_anterior = anterior,
                estado = instance.Status,
                actualizada_at = now,
            }),
            CreatedAt = now,
            CreatedBy = actorUserId,
        }, ct).ConfigureAwait(false);

        await repo.SaveChangesAsync(ct).ConfigureAwait(false);

        // La observación ya está persistida; el FUR se regenera desde base de datos, así que va DESPUÉS del guardado.
        string? errorRegeneracion;
        try
        {
            errorRegeneracion = await regenerador.RegenerateHotDocumentsAsync(id, tenantId, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            errorRegeneracion = "excepcion";
        }

        return (new GuardarFurObservacionesResult(texto, Cambio: true, FurRegenerado: errorRegeneracion is null, errorRegeneracion), null);
    }
}
