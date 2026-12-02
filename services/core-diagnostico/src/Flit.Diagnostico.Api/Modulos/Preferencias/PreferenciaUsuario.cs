using Flit.Diagnostico.Api.Modulos.Comun;

namespace Flit.Diagnostico.Api.Modulos.Preferencias;

/// <summary>
/// Preferencia de Diagnóstico de un usuario en su empresa (<c>diagnostico.preferencias_usuario</c>, F#14804, HU #14812, ADR-0096): clase (a)
/// de ADR-0072 con <c>xmin</c>, sin RLS ni FK a identity (otra base). Una fila por <c>(tenant_id, usuario_id, clave)</c>. Hoy solo
/// <see cref="ClaveExcelColumnas"/>, cuyo <see cref="Valor"/> es <c>{"version":1,"excluidas":[códigos]}</c>: se guardan las columnas
/// EXCLUIDAS del Excel del lote, así una columna nueva del catálogo sale marcada.
/// </summary>
public sealed class PreferenciaUsuario : IEntidadDeEmpresa
{
    /// <summary>Columnas del Excel del lote (HU #14812/#14813).</summary>
    public const string ClaveExcelColumnas = "EXCEL_COLUMNAS";

    /// <summary>Claves admitidas (lista cerrada; la base la repite en <c>ck_preferencias_usuario_clave</c>).</summary>
    public static readonly IReadOnlyList<string> Claves = [ClaveExcelColumnas];

    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid TenantId { get; set; }

    /// <summary>Dueño de la preferencia (claim <c>sub</c>): seudónimo, sin FK.</summary>
    public Guid UsuarioId { get; init; }

    public string Clave { get; init; } = string.Empty;

    /// <summary>Objeto JSON con la forma de la <see cref="Clave"/>.</summary>
    public string Valor { get; set; } = "{}";

    /// <summary>Último guardado (el autor es <see cref="UsuarioId"/>).</summary>
    public DateTimeOffset ActualizadaEn { get; set; }

    public uint Xmin { get; set; }
}
