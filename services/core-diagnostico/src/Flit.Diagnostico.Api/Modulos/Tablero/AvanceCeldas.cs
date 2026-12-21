using System.Text.Json.Serialization;
using Flit.Diagnostico.Api.Modulos.Carga;
using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Api.Persistence.Configuraciones;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Domain.Configuracion;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Domain.Diagnosticos;
using Microsoft.EntityFrameworkCore;

namespace Flit.Diagnostico.Api.Modulos.Tablero;

/// <summary>
/// Respuesta de <c>GET /diagnosticos/{id}/avance</c> (HU #14805, Feature #14800). <c>en_vivo</c> solo con EN_PROCESO;
/// <c>terminado</c> con COMPLETADO o INCOMPLETO; <c>celdas</c> es null con CREADO (sin lanzar no hay avance). <c>estimado</c>
/// (contrato v3) solo viaja si se pide con <c>?estimado=true</c> Y la copia de configuración del lote dice
/// <c>estimado_consultas=ANTES_DE_LANZAR</c>, en todo estado.
/// </summary>
public sealed record AvanceCeldasDto(
    [property: JsonPropertyName("estado")] string Estado,
    [property: JsonPropertyName("en_vivo")] bool EnVivo,
    [property: JsonPropertyName("terminado")] bool Terminado,
    [property: JsonPropertyName("celdas")] ConteoCeldasDto? Celdas,
    [property: JsonPropertyName("estimado"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<EstimadoFuenteDto>? Estimado = null);

/// <summary>
/// Conteo de celdas del lote por estado: <c>realizadas</c> = COMPLETADO + ERROR + NA; <c>faltantes</c> = PENDIENTE + EN_CURSO;
/// <c>total</c> = realizadas + faltantes.
/// </summary>
public sealed record ConteoCeldasDto(
    [property: JsonPropertyName("total")] int Total,
    [property: JsonPropertyName("realizadas")] int Realizadas,
    [property: JsonPropertyName("faltantes")] int Faltantes,
    [property: JsonPropertyName("pendientes")] int Pendientes,
    [property: JsonPropertyName("en_curso")] int EnCurso,
    [property: JsonPropertyName("completadas")] int Completadas,
    [property: JsonPropertyName("error")] int Error,
    [property: JsonPropertyName("na")] int Na);

/// <summary>
/// Avance de celdas del lote (HU #14805) con la visibilidad de la grilla (<see cref="AccesoLote"/>, 404). El conteo es UNA
/// consulta agregada <c>GROUP BY estado</c> sobre las celdas del lote: no carga filas ni guarda un contador paralelo, así
/// que responde igual con lotes grandes (AC3). El estimado (carga los vehículos y agrupa las personas) solo se calcula si quien
/// llama lo pide (<c>?estimado=true</c>): el sondeo de 3 s no lo paga.
/// </summary>
internal sealed class AvanceCeldas(DiagnosticoDb db, UsuarioActual usuario)
{
    public async Task<AvanceCeldasDto> ObtenerAsync(Guid id, bool conEstimado, CancellationToken ct)
    {
        var cabecera = await AccesoLote.LeerVisibleAsync(db, usuario, id, seguir: false, ct).ConfigureAwait(false);
        var estado = CodigosDeEnum.Codigo(cabecera.Estado);
        // Contrato v3: el mismo cálculo de la grilla (ConsultaGrilla.EstimarAsync), solo si se pide y la copia dice ANTES_DE_LANZAR.
        IReadOnlyList<EstimadoFuenteDto>? estimado = conEstimado && ConsultaGrilla.EstimadoDeLaCopia(cabecera.Configuracion) == EstimadoConsultas.AntesDeLanzar
            ? [.. (await ConsultaGrilla.EstimarAsync(new LecturaDeLaCompania(db), cabecera, ct).ConfigureAwait(false)).Select(EstimadoFuenteDto.De)]
            : null;
        if (cabecera.Estado == EstadoDiagnostico.Creado)
            return new AvanceCeldasDto(estado, EnVivo: false, Terminado: false, Celdas: null, estimado);

        var porEstado = await db.Set<CeldaConsulta>().AsNoTracking()
            .Where(c => c.DiagnosticoId == id)
            .GroupBy(c => c.Estado)
            .Select(g => new { Estado = g.Key, Cantidad = g.Count() })
            .ToDictionaryAsync(g => g.Estado, g => g.Cantidad, ct).ConfigureAwait(false);
        int De(EstadoCelda e) => porEstado.GetValueOrDefault(e);
        var (pendientes, enCurso, completadas, error, na) =
            (De(EstadoCelda.Pendiente), De(EstadoCelda.EnCurso), De(EstadoCelda.Completado), De(EstadoCelda.Error), De(EstadoCelda.Na));
        var realizadas = completadas + error + na;
        var faltantes = pendientes + enCurso;
        var celdas = new ConteoCeldasDto(realizadas + faltantes, realizadas, faltantes, pendientes, enCurso, completadas, error, na);
        return new AvanceCeldasDto(
            estado,
            EnVivo: cabecera.Estado == EstadoDiagnostico.EnProceso,
            Terminado: cabecera.Estado is EstadoDiagnostico.Completado or EstadoDiagnostico.Incompleto,
            celdas,
            estimado);
    }
}
