using System.Text.Json;
using Flit.Flotas.Api.Persistence;

namespace Flit.Flotas.Api.Modulos.Flota;

/// <summary>Rastro de lo que hace cada usuario (tabla <c>auditoria</c>). El detalle lleva conteos y placas, nunca datos personales.</summary>
internal static class Auditoria
{
    public static void Registrar(FlotasDb db, Guid empresa, Guid actor, string accion, object detalle, DateTimeOffset ahora) =>
        db.Auditoria.Add(new AuditoriaFlota
        {
            TenantId = empresa, UsuarioId = actor, Accion = accion, Detalle = JsonSerializer.Serialize(detalle), Fecha = ahora,
        });
}
