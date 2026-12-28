using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;

namespace Flit.Comparendos.Api.Modulos.TextosDp;

/// <param name="EsDeFlit">La empresa no tiene una versión propia aprobada y usa la de FLIT.</param>
public sealed record TextoVigente(Guid VersionId, int Numero, bool EsDeFlit, ContenidoTextoDp Contenido);

/// <summary>DP 2.0 (épica #15231): con qué texto legal aprobado sale una carta.</summary>
public interface ITextosDp
{
    /// <summary>La versión aprobada de la empresa y, si no tiene, la aprobada de FLIT. Vacío = no hay ninguna: no sale NADA, ni a mano.</summary>
    Task<TextoVigente?> VigenteAsync(Guid tenantId, CancellationToken ct);
}

/// <summary>
/// Los argumentos que aplican a varios comparendos de una empresa: junta sus hechos, el registro de cámaras y los argumentos que su
/// abogado apagó. Es la única puerta de quien arma cartas; <see cref="EvaluadorArgumentos"/> no se llama directo.
/// </summary>
public interface IArgumentosDp
{
    /// <returns>Una entrada por comparendo pedido; lista vacía = ningún argumento aplica.</returns>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<ArgumentoAplicable>>> DeAsync(Guid tenantId, IReadOnlyCollection<Comparendo> comparendos, DateOnly hoy, CancellationToken ct);
}

/// <param name="Documento">Con dígito de verificación si es NIT, como se escribe en la carta.</param>
/// <param name="Firma">Imagen de la firma del representante. Vacío = sale con la línea para firmar.</param>
public sealed record PeticionarioCarta(
    string Nombre,
    string Documento,
    string? RepresentanteNombre,
    string? RepresentanteDocumento,
    string? RepresentanteCargo,
    string CorreoRespuesta,
    string? Direccion,
    string? Ciudad,
    byte[]? Firma);

/// <param name="Nombre">El oficial del directorio o, si falta, el del catálogo.</param>
public sealed record DestinatarioCarta(string Nombre, string? Ciudad, string? Direccion, string? Correo);

/// <param name="Orden">Desde 1; el número de la fila en la tabla anexa.</param>
/// <param name="ConsteNotificacion">La fuente trae fecha de notificación: la carta no afirma que a la empresa no le consta.</param>
/// <param name="AcuerdoPago">Tiene acuerdo de pago según su estado de cartera.</param>
public sealed record RenglonCarta(
    Guid ComparendoId,
    int Orden,
    string Numero,
    string? Placa,
    DateOnly? Fecha,
    string? Codigo,
    decimal? Valor,
    bool ConsteNotificacion,
    bool AcuerdoPago,
    IReadOnlyList<LetraArgumento> Letras);

/// <param name="Radicado">El reservado, o uno enmascarado en la vista previa.</param>
/// <param name="Flota">Vacío = no se sabe: la carta no afirma que los vehículos están en manos de terceros.</param>
/// <param name="TextoVersionId">Vacío = el vigente. Con valor: volver a armar lo que ya salió, o ver un borrador del abogado.</param>
/// <param name="Marca">Vacío = la vigente. Con valor: la que se congeló al enviar, aunque después la empresa haya publicado otra.</param>
public sealed record SolicitudCarta(
    Guid TenantId,
    string Radicado,
    DateOnly Fecha,
    PeticionarioCarta Peticionario,
    DestinatarioCarta Destinatario,
    IReadOnlyList<RenglonCarta> Renglones,
    TipoFlota? Flota,
    IReadOnlyList<string> Anexos,
    bool VistaPrevia = false,
    Guid? TextoVersionId = null,
    MarcaCongelada? Marca = null);

/// <param name="MembreteId">El de la carta que ya salió. Vacío = salió con el de FLIT o el de Renting, y así se vuelve a armar.</param>
public sealed record MarcaCongelada(Guid? MembreteId);

/// <remarks>
/// Es un escrito nuevo: <paramref name="Original"/> se arma con el texto, el membrete y el firmante vigentes (<c>TextoVersionId</c> y
/// <c>Marca</c> vacíos) y con los anexos de la insistencia. Solo al reintentarla lleva los que se congelaron con ella.
/// </remarks>
/// <param name="Original">
/// La carta sobre la que se insiste, con SOLO los comparendos que siguen pendientes. Cada uno conserva el <c>Orden</c> que tenía en la carta.
/// </param>
/// <param name="RadicadoOrganismo">El que dio el organismo a la carta original, si lo dio.</param>
/// <param name="VencioEl">El vencimiento de la carta, aunque una insistencia anterior le haya dado otro plazo al comparendo.</param>
/// <param name="HabilesVencidos">Días hábiles desde que venció el plazo.</param>
/// <param name="SinFondo">
/// Comparendos que el organismo contestó sin resolver; el resto no tuvo respuesta. Incluye los que ya la tenían en una insistencia anterior
/// (<c>RespuestaAnterior</c>), aunque hoy vuelvan a esperar.
/// </param>
/// <param name="TotalCarta">Cuántos comparendos tenía la carta. Si son más que los pendientes, el escrito no dice que nada se resolvió.</param>
/// <param name="CartaConAnexo">Falso en las cartas anteriores a DP 2.0 y en las de tipología (DA, AN, AA): no llevaban relación de comparendos ni pedían los mismos documentos.</param>
/// <param name="EnEstudio">Cuándo escribió el organismo que la petición está en estudio o que amplió el plazo. Vacío = no lo ha dicho, y el escrito afirma que no informó una prórroga.</param>
public sealed record SolicitudInsistencia(
    SolicitudCarta Original,
    string Radicado,
    short Numero,
    DateOnly Fecha,
    string CanalOriginal,
    DateOnly RadicadaEl,
    string? RadicadoOrganismo,
    DateOnly VencioEl,
    int HabilesVencidos,
    IReadOnlyList<Guid> SinFondo,
    int TotalCarta,
    bool CartaConAnexo = true,
    DateOnly? EnEstudio = null);

public sealed record DocumentoCarta(byte[] Pdf, Guid TextoVersionId, Guid? MembreteId);

/// <param name="Html">Completo, ya con el marco y la marca de la empresa.</param>
public sealed record CorreoCarta(string Asunto, string Html);

/// <summary>DP 2.0 (piezas S2.2 y S2.3): arma los documentos y el correo. No guarda nada, no reserva radicado y no decide quién entra.</summary>
public interface ICompositorCarta
{
    Task<DocumentoCarta> CartaAsync(SolicitudCarta solicitud, CancellationToken ct);

    Task<CorreoCarta> CorreoCartaAsync(SolicitudCarta solicitud, CancellationToken ct);

    Task<DocumentoCarta> InsistenciaAsync(SolicitudInsistencia solicitud, CancellationToken ct);

    Task<CorreoCarta> CorreoInsistenciaAsync(SolicitudInsistencia solicitud, CancellationToken ct);
}
