using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Vehiculos;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Api.Persistence.Configuraciones;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Domain.Consultas;
using Microsoft.EntityFrameworkCore;

namespace Flit.Diagnostico.Api.Modulos.Tablero;

/// <summary>Lo que el PDF de la auditoría de consulta necesita de la celda; nunca la respuesta de la fuente ni las personas.</summary>
internal sealed record AuditoriaCeldaPdf(
    string Fuente, string Estado, string? MotivoNa, DateTimeOffset? DatoObtenidoEn, bool Reutilizada, string RotuloIdentificador, string? Identificador,
    AuditoriaConsulta? Auditoria);

internal sealed partial class DetalleCelda
{
    /// <summary>
    /// Feature B (Oleada 5) — la «Auditoría de consulta» de la celda para el PDF, con los MISMOS pasos de acceso que
    /// <see cref="ObtenerAsync"/> (fuente válida o 400, lote visible para quien lee o 404, celda del lote y del vehículo o 404) y los mismos
    /// intentos (<see cref="AuditoriaConsultaCliente.Desde"/>, sin manuales). A diferencia de <see cref="ObtenerAsync"/>, NO lee ni
    /// descifra la respuesta de la fuente ni las personas (JULES).
    /// </summary>
    public async Task<AuditoriaCeldaPdf> AuditoriaAsync(Guid id, Guid vehiculoId, string fuente, CancellationToken ct)
    {
        if (!CodigosDeEnum.TryLeer<Fuente>(fuente, out var codigo))
            throw new ReglaException(CodigoFuenteInvalida, "fuente no es una fuente del diagnóstico.", StatusCodes.Status400BadRequest) { Campo = "fuente" };
        _ = await AccesoLote.LeerVisibleAsync(db, usuario, id, seguir: false, ct).ConfigureAwait(false);
        var celda = await db.Set<CeldaConsulta>().AsNoTracking()
            .Where(c => c.DiagnosticoId == id && c.VehiculoId == vehiculoId && c.Fuente == codigo)
            .Select(c => new { c.Id, c.Estado, c.MotivoNa, c.DatoObtenidoEn, Reutilizada = c.ReutilizadaDeId != null })
            .SingleOrDefaultAsync(ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("La celda");
        // El mismo identificador que la pantalla (placa, si no el VIN, si no el identificador), con su rótulo según cuál sea (REX).
        var vehiculo = await db.Set<VehiculoDiagnostico>().AsNoTracking()
            .Where(v => v.Id == vehiculoId && v.DiagnosticoId == id)
            .Select(v => new { v.Placa, v.Vin, v.IdentificadorNorm })
            .SingleAsync(ct).ConfigureAwait(false);
        var (rotulo, identificador) = vehiculo.Placa is { } p ? ("Placa", p) : vehiculo.Vin is { } vin ? ("VIN", vin) : ("Identificador", vehiculo.IdentificadorNorm);
        var intentos = await db.Set<IntentoConsulta>().AsNoTracking()
            .Where(i => i.ConsultaId == celda.Id)
            .ToListAsync(ct).ConfigureAwait(false);
        return new AuditoriaCeldaPdf(
            CodigosDeEnum.Codigo(codigo), CodigosDeEnum.Codigo(celda.Estado), celda.MotivoNa is { } m ? CodigosDeEnum.Codigo(m) : null,
            celda.DatoObtenidoEn, celda.Reutilizada, rotulo, identificador, AuditoriaConsultaCliente.Desde(intentos));
    }
}
