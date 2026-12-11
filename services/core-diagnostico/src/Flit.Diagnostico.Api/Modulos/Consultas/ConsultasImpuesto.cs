using System.Text.Json.Serialization;
using Flit.Diagnostico.Api.Modulos.Consultas.Bus;
using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Modulos.Tablero;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Api.Persistence.Configuraciones;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Domain.Diagnosticos;
using Microsoft.EntityFrameworkCore;

namespace Flit.Diagnostico.Api.Modulos.Consultas;

/// <summary>
/// Una consulta de impuesto del vehículo (HU #14959, B9): <c>estado</c> EN_CURSO, PENDIENTE, COMPLETADO o ERROR; <c>tiene_deuda</c>
/// true con deuda, false en paz y salvo o sin obligación, null sin resultado; <c>monto_total</c> en pesos o null.
/// </summary>
public sealed record ConsultaImpuestoDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("fecha")] DateTimeOffset Fecha,
    [property: JsonPropertyName("estado")] string Estado,
    [property: JsonPropertyName("tiene_deuda")] bool? TieneDeuda,
    [property: JsonPropertyName("monto_total")] long? MontoTotal);

/// <summary>Consultas de impuesto del vehículo, de la más reciente a la más antigua.</summary>
public sealed record ListaConsultasImpuestoDto([property: JsonPropertyName("items")] IReadOnlyList<ConsultaImpuestoDto> Items);

/// <summary>La consulta que abrió «Verificar pago»: su id (el de la lista) y su estado.</summary>
public sealed record VerificacionPagoImpuestoDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("estado")] string Estado);

/// <summary>
/// Consultas de impuesto de un vehículo del lote y «Verificar pago» (HU #14959, B9; plan de corrección de flota 2c, D10 y D10.1).
/// <list type="bullet">
/// <item><see cref="ListarAsync"/>: cada intento de la celda IMPUESTO_DEPARTAMENTAL del vehículo (COMPLETADO o ERROR, con el resultado
/// que dejó: <see cref="IntentoConsulta.TieneDeuda"/> y <see cref="IntentoConsulta.MontoTotal"/>) y, si la celda está en vuelo, la
/// consulta en curso (id = su <c>trabajo_id</c>, fecha = <c>disponible_desde</c>). De la más reciente a la más antigua.</item>
/// <item><see cref="VerificarPagoAsync"/>: publica una consulta nueva de la celda por el camino del reproceso
/// (<see cref="Reproceso.PrepararReencolado"/>, <c>reproceso_usuario_id</c> = quien la pide), así que no pasa por la reutilización
/// ni por la regla del mismo día (<see cref="ReglaMismoDiaImpuesto"/>). Cada consulta queda como un intento nuevo de la celda con
/// <c>disparador=REPROCESO</c>. Con la celda EN_CURSO responde 409 <see cref="CodigoEnCurso"/> (una doble pulsación no consulta dos
/// veces). Un lote cerrado vuelve a EN_PROCESO, como en el reproceso.</item>
/// </list>
/// El lote debe ser visible para el usuario (<see cref="AccesoLote"/>) y el vehículo, suyo: si no, 404. Diagnóstico solo muestra el
/// paso a paz y salvo; no registra pagos en el libro mayor de Impuestos.
/// </summary>
/// <example>
/// <code>
/// var lista = await consultas.ListarAsync(loteId, vehiculoId, ct);          // { items: [...] }
/// var nueva = await consultas.VerificarPagoAsync(loteId, vehiculoId, ct);   // 202 { id, estado: "EN_CURSO" }
/// </code>
/// </example>
internal sealed class ConsultasImpuesto(DiagnosticoDb db, UsuarioActual usuario, TimeProvider reloj, PublicadorCeldas publicador)
{
    public const string CodigoEnCurso = "CONSULTA_EN_CURSO";

    public async Task<ListaConsultasImpuestoDto> ListarAsync(Guid diagnosticoId, Guid vehiculoId, CancellationToken ct)
    {
        await AccesoLote.LeerVisibleAsync(db, usuario, diagnosticoId, seguir: false, ct).ConfigureAwait(false);
        var celda = await db.Set<CeldaConsulta>().AsNoTracking()
            .SingleOrDefaultAsync(c => c.DiagnosticoId == diagnosticoId && c.VehiculoId == vehiculoId && c.Fuente == Fuente.ImpuestoDepartamental, ct)
            .ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("La consulta de impuesto del vehículo");

        var intentos = await db.Set<IntentoConsulta>().AsNoTracking()
            .Where(i => i.ConsultaId == celda.Id)
            .OrderByDescending(i => i.Inicio).ThenByDescending(i => i.Id)
            .ToListAsync(ct).ConfigureAwait(false);
        var items = new List<ConsultaImpuestoDto>(intentos.Count + 1);
        if (celda.Estado is EstadoCelda.EnCurso or EstadoCelda.Pendiente)
            items.Add(new ConsultaImpuestoDto(celda.TrabajoId ?? celda.Id, celda.DisponibleDesde, CodigosDeEnum.Codigo(celda.Estado), null, null));
        items.AddRange(intentos.Select(i => i.Estado == ResultadoIntento.Success
            ? new ConsultaImpuestoDto(i.Id, i.Inicio, CodigosDeEnum.Codigo(EstadoCelda.Completado), i.TieneDeuda, i.MontoTotal)
            : new ConsultaImpuestoDto(i.Id, i.Inicio, CodigosDeEnum.Codigo(EstadoCelda.Error), null, null)));
        return new ListaConsultasImpuestoDto(items);
    }

    public async Task<VerificacionPagoImpuestoDto> VerificarPagoAsync(Guid diagnosticoId, Guid vehiculoId, CancellationToken ct)
    {
        var autor = usuario.Id != Guid.Empty
            ? usuario.Id
            : throw ReglaException.Prohibido("SIN_USUARIO", "El token no identifica al usuario: la verificación del pago no se puede registrar.");

        // El reintento de Npgsql exige que la transacción del usuario vaya dentro de la estrategia de ejecución.
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaccion = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await AccesoLote.LeerVisibleAsync(db, usuario, diagnosticoId, seguir: false, ct).ConfigureAwait(false);
            var celda = await db.Set<CeldaConsulta>()
                .SingleOrDefaultAsync(c => c.DiagnosticoId == diagnosticoId && c.VehiculoId == vehiculoId && c.Fuente == Fuente.ImpuestoDepartamental, ct)
                .ConfigureAwait(false)
                ?? throw ReglaException.NoEncontrado("La consulta de impuesto del vehículo");
            if (celda.Estado == EstadoCelda.EnCurso)
                throw ReglaException.Conflicto(CodigoEnCurso, "La consulta del impuesto de esta placa sigue en curso. Espera su resultado para verificar de nuevo.");

            var ahora = reloj.GetUtcNow();
            var version = await EscritorCeldas.SubirVersionTableroAsync(db, diagnosticoId, ct).ConfigureAwait(false);
            var cabecera = await db.Set<CabeceraDiagnostico>().SingleAsync(c => c.Id == diagnosticoId, ct).ConfigureAwait(false);
            if (cabecera.Estado is EstadoDiagnostico.Completado or EstadoDiagnostico.Incompleto)
                Reproceso.Reabrir(db, cabecera, autor, ahora);

            Reproceso.PrepararReencolado(celda, autor, ahora, version);
            try
            {
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                // Como el reproceso: trabajo nuevo (trabajo_id nuevo) en la misma transacción, sin reutilización ni regla del mismo día.
                await publicador.PublicarAsync(celda, ct, version).ConfigureAwait(false);
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw ReglaException.Conflicto(Reproceso.CodigoCeldaModificada, "La consulta cambió mientras se pedía la verificación. Vuelve a cargar el detalle.");
            }

            await transaccion.CommitAsync(ct).ConfigureAwait(false);
            var id = celda.Estado is EstadoCelda.EnCurso or EstadoCelda.Pendiente
                ? celda.TrabajoId ?? celda.Id
                : await db.Set<IntentoConsulta>().AsNoTracking().Where(i => i.ConsultaId == celda.Id)
                    .OrderByDescending(i => i.Inicio).ThenByDescending(i => i.Id).Select(i => (Guid?)i.Id)
                    .FirstOrDefaultAsync(ct).ConfigureAwait(false) ?? celda.Id;
            return new VerificacionPagoImpuestoDto(id, CodigosDeEnum.Codigo(celda.Estado));
        }).ConfigureAwait(false);
    }
}
