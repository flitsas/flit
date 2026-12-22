namespace Flit.Diagnostico.Domain.Consultas;

/// <summary>Si un error de una fuente se puede reintentar (D-12, HU #13737).</summary>
public enum ClaseError
{
    /// <summary>Se puede resolver solo (Timeout, Red, HTTP 5xx, límite del proveedor): se reintenta con backoff.</summary>
    Transitorio,

    /// <summary>No se resuelve reintentando: la celda queda en ERROR reprocesable sin gastar más consumo.</summary>
    Definitivo,
}

/// <summary>
/// Clasificación de los errores de una fuente por su código (<c>tipo_error</c>, HU #13737, F03-H6, D-12). Manda lo que devuelve
/// core-consultas: <c>TIMEOUT</c>, <c>RED</c>, <c>HTTP_5XX</c> y <c>LIMITE_PROVEEDOR</c> (429 del proveedor o el 200 de límite de Intempo) son
/// transitorios, igual que los del impuesto que se resuelven solos (ajuste 2026-12-09): <c>NO_CONFIRMADO_TIEMPO</c> (el portal no
/// terminó dentro del presupuesto), <c>FUENTE_INACTIVA</c> (el proveedor deshabilitó el departamento por un rato) y
/// <c>CAPTCHA_BLOQUEADO</c>. <c>RESPUESTA_INVALIDA</c>, <c>AUTENTICACION</c>, <c>ESTADO_NO_OK</c> y <c>NO_CONECTADO</c> son
/// definitivos, igual que <c>NO_CONFIRMADO</c>, <c>PROPIETARIO_NO_COINCIDE</c> (hay que corregir los datos), <c>PORTAL_RECHAZO</c> y
/// <c>SOLICITUD_INVALIDA</c> (los datos enviados para la placa no son válidos; revisión 2026-12-09). Épica 15107: <c>PORTAL_FALLO</c>,
/// <c>PORTAL_CAMBIO</c>, <c>PORTAL_TIEMPO</c>, <c>PORTAL_ACCESO</c> y <c>PLACA_NO_INSCRITA</c> también son definitivos (la frase
/// cambia; el reintento automático no).
/// Todo lo demás (un código que no está en la
/// tabla, <c>BLOQUEADA_POR_RUNT</c>, un fallo sin código) es definitivo: no se gasta consumo en lo que no se sabe si se resuelve
/// solo. Regla pura, sin estado.
/// </summary>
/// <example>
/// <code>
/// if (ClasificadorErrores.Clasificar(resultado.TipoError) == ClaseError.Transitorio) { /* reintentar con backoff */ }
/// </code>
/// </example>
public static class ClasificadorErrores
{
    private static readonly HashSet<string> Transitorios = new(StringComparer.Ordinal) {
        "TIMEOUT", "RED", "HTTP_5XX", "LIMITE_PROVEEDOR",
        "NO_CONFIRMADO_TIEMPO", "FUENTE_INACTIVA", "CAPTCHA_BLOQUEADO",
    };

    private static readonly HashSet<string> Definitivos = new(StringComparer.Ordinal)
    {
        "RESPUESTA_INVALIDA", "AUTENTICACION", "ESTADO_NO_OK", "NO_CONECTADO",
        "NO_CONFIRMADO", "MODELO_NO_ACEPTADO", "DOCUMENTO_NO_COINCIDE", "DOCUMENTO_NO_HOMOLOGADO",
        "VEHICULO_NO_ENCONTRADO", "VEHICULO_NO_CONSULTABLE", "VEHICULO_NO_REGISTRADO", "REQUIERE_ACTUALIZACION",
        "SIN_PLACA", "SIN_DOCUMENTO", "SIN_MODELO", "ORGANISMO_INCOMPLETO", "SIN_NOMBRE_PROPIETARIO",
        "CREDENCIAL_NO_CONFIGURADA", "PROPIETARIO_NO_COINCIDE", "PORTAL_RECHAZO", "SOLICITUD_INVALIDA",
        "PORTAL_FALLO", "PORTAL_CAMBIO", "PORTAL_TIEMPO", "PORTAL_ACCESO", "PLACA_NO_INSCRITA",
    };

    /// <summary>Todos los códigos de la tabla (transitorios y definitivos), para que cada uno tenga su rótulo de negocio.</summary>
    public static IReadOnlyCollection<string> Codigos { get; } = [.. Transitorios.Order(StringComparer.Ordinal), .. Definitivos.Order(StringComparer.Ordinal)];

    /// <summary>Clase del error con el código dado; sin código o con uno desconocido, <see cref="ClaseError.Definitivo"/>.</summary>
    public static ClaseError Clasificar(string? tipoError) =>
        tipoError is not null && Transitorios.Contains(tipoError) ? ClaseError.Transitorio : ClaseError.Definitivo;

    /// <summary>Verdadero si el código está en la tabla (transitorio o definitivo declarado).</summary>
    public static bool EsConocido(string? tipoError) =>
        tipoError is not null && (Transitorios.Contains(tipoError) || Definitivos.Contains(tipoError));
}
