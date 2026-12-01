using System.Text.Json;
using Flit.Diagnostico.Api.Modulos.Reportes;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Api.Plataforma;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Diagnostico.Api.Modulos.Preferencias;

/// <summary>
/// Preferencia de columnas del Excel del lote (HU #14812, ADR-0096): una fila por usuario (claim <c>sub</c>) y empresa del token con
/// las columnas EXCLUIDAS; la API expone las seleccionadas = catálogo − excluidas, así que sin fila son todas. El filtro por usuario
/// es explícito (el de empresa solo no basta: AC2). Guardar es «última escritura gana»: ante una carrera (23505 o <c>xmin</c>) se
/// relee y se aplica una vez más. <see cref="Validar"/> es la regla común con el parámetro <c>columnas</c> de la descarga (#14813).
/// </summary>
/// <example>
/// <code>
/// var dto = await servicio.GuardarAsync(["placa", "runt.marca"], ct); // dto.Columnas = ["placa", "runt.marca"]
/// var seleccion = await servicio.SeleccionAsync(ct); // null sin preferencia
/// </code>
/// </example>
internal sealed class ServicioPreferenciaColumnas(DiagnosticoDb db, UsuarioActual usuario, TimeProvider reloj)
{
    public const string CodigoSinColumnas = "EXCEL_SIN_COLUMNAS";

    public const string CodigoColumnaDesconocida = "COLUMNA_EXCEL_DESCONOCIDA";

    public const string Campo = "columnas";

    public const int MaximoColumnas = 200;

    private const int VersionValor = 1;

    /// <summary>
    /// Los códigos pedidos, recortados, sin repetir y en el orden del catálogo. 400 <see cref="CodigoSinColumnas"/> si no queda ninguno;
    /// 400 <see cref="CodigoColumnaDesconocida"/> si alguno no es del catálogo o vienen más de <see cref="MaximoColumnas"/>.
    /// </summary>
    public static IReadOnlyList<string> Validar(IReadOnlyList<string?>? columnas)
    {
        var limpias = (columnas ?? []).Select(c => c?.Trim() ?? string.Empty).Where(c => c.Length > 0).ToList();
        if (limpias.Count == 0)
            throw SinColumnas();
        if (columnas!.Count > MaximoColumnas)
            throw Desconocida($"Se pueden elegir hasta {MaximoColumnas} columnas.");
        if (limpias.FirstOrDefault(c => !ColumnasExcel.EsCodigo(c)) is { } desconocida)
            throw Desconocida($"La columna «{Recortar(desconocida)}» no existe en el Excel.");
        return ColumnasExcel.EnOrden(limpias);
    }

    /// <summary>400 <see cref="CodigoSinColumnas"/> (contrato F#14804 §4).</summary>
    public static ReglaException SinColumnas() =>
        new(CodigoSinColumnas, "Elige al menos una columna para descargar el Excel.", StatusCodes.Status400BadRequest) { Campo = Campo };

    public async Task<PreferenciaColumnasExcelDto> LeerAsync(CancellationToken ct)
    {
        var fila = await Query().AsNoTracking().SingleOrDefaultAsync(ct).ConfigureAwait(false);
        return Dto(fila);
    }

    /// <summary>Las columnas seleccionadas por el usuario (orden del catálogo), o null si no tiene preferencia guardada (o no hay usuario).</summary>
    public async Task<IReadOnlyList<string>?> SeleccionAsync(CancellationToken ct)
    {
        // Sin usuario en el token no hay preferencia: la descarga sale como siempre (no cambia su 401/403).
        if (usuario.Id == Guid.Empty)
            return null;
        var fila = await Query().AsNoTracking().SingleOrDefaultAsync(ct).ConfigureAwait(false);
        return fila is null ? null : Seleccionadas(fila);
    }

    public async Task<PreferenciaColumnasExcelDto> GuardarAsync(IReadOnlyList<string?>? columnas, CancellationToken ct)
    {
        var seleccion = Validar(columnas);
        var propio = UsuarioId();
        var excluidas = ColumnasExcel.Codigos.Except(seleccion, StringComparer.Ordinal).ToList();
        var valor = JsonSerializer.Serialize(new { version = VersionValor, excluidas });
        for (var intento = 0; ; intento++)
        {
            try
            {
                var fila = await Query().SingleOrDefaultAsync(ct).ConfigureAwait(false);
                if (fila is null)
                {
                    fila = new PreferenciaUsuario { UsuarioId = propio, Clave = PreferenciaUsuario.ClaveExcelColumnas };
                    db.Add(fila);
                }

                fila.Valor = valor;
                fila.ActualizadaEn = reloj.GetUtcNow();
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
                return Dto(fila);
            }
            catch (DbUpdateException ex) when (intento == 0 && EsCarrera(ex))
            {
                // Otro guardado del mismo usuario ganó la carrera: se relee y se aplica esta selección encima (última escritura gana).
                db.ChangeTracker.Clear();
            }
        }
    }

    private IQueryable<PreferenciaUsuario> Query()
    {
        var propio = UsuarioId();
        return db.Set<PreferenciaUsuario>().Where(p => p.UsuarioId == propio && p.Clave == PreferenciaUsuario.ClaveExcelColumnas);
    }

    private Guid UsuarioId() =>
        usuario.Id != Guid.Empty ? usuario.Id : throw ReglaException.Prohibido("SIN_USUARIO", "El token no identifica al usuario: la preferencia es de cada usuario.");

    private static PreferenciaColumnasExcelDto Dto(PreferenciaUsuario? fila) => new(
        fila is not null,
        fila is null ? ColumnasExcel.Codigos : Seleccionadas(fila),
        fila?.ActualizadaEn,
        [.. ColumnasExcel.Catalogo.Select(g => new GrupoColumnasExcelDto(g.Grupo, g.Titulo, [.. g.Columnas.Select(c => new ColumnaExcelDto(c.Codigo, c.Titulo))]))]);

    /// <summary>Catálogo − excluidas: una columna nueva del catálogo sale marcada; un código retirado se ignora.</summary>
    private static IReadOnlyList<string> Seleccionadas(PreferenciaUsuario fila)
    {
        var excluidas = new HashSet<string>(StringComparer.Ordinal);
        using (var documento = JsonDocument.Parse(fila.Valor))
        {
            if (documento.RootElement.TryGetProperty("excluidas", out var lista) && lista.ValueKind == JsonValueKind.Array)
                excluidas.UnionWith(lista.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!));
        }

        return [.. ColumnasExcel.Codigos.Where(c => !excluidas.Contains(c))];
    }

    private static ReglaException Desconocida(string mensaje) =>
        new(CodigoColumnaDesconocida, mensaje, StatusCodes.Status400BadRequest) { Campo = Campo };

    private static bool EsCarrera(DbUpdateException ex) =>
        ex is DbUpdateConcurrencyException || ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static string Recortar(string codigo) => codigo.Length <= 64 ? codigo : codigo[..64] + "…";
}
