using Flit.Comparendos.Api.Infraestructura.Pdf;

namespace Flit.Comparendos.Api.Modulos.Marca;

/// <summary>Cómo se ve un correo de la empresa. Las imágenes son direcciones públicas: el lector de correo no inicia sesión.</summary>
/// <param name="Color"><c>#RRGGBB</c> de títulos y botones. Vacío = el del marco.</param>
/// <param name="AnchoEncabezado">Ancho en píxeles de un logo, que va dentro de los márgenes. Vacío = imagen de borde a borde.</param>
/// <param name="AnchoPie">Igual, para la imagen de abajo.</param>
public sealed record MarcaCorreo(string? EncabezadoUrl, string? PieUrl, string? Color, string? TextoPie, int? AnchoEncabezado = null, int? AnchoPie = null);

/// <param name="MembreteId">Con qué versión sale; se guarda en la carta. Vacío = el de FLIT o el de Renting.</param>
/// <param name="Documento">Vacío = documento sin membrete (la carta de Renting, como hoy).</param>
/// <param name="Correo">Vacío = el marco de correo de hoy (FLIT o Renting).</param>
public sealed record MarcaVigente(Guid? MembreteId, MembretePdf? Documento, MarcaCorreo? Correo);

/// <summary>DP 2.0 (épica #15232): con qué membrete salen los documentos y correos de una empresa.</summary>
/// <remarks>
/// Reglas del contrato: sale de la EMPRESA y nunca de su canal de correo; sin membrete publicado, el de FLIT; Renting conserva todo como
/// hoy; nunca lanza por falta de membrete.
/// </remarks>
public interface IMarcaEmpresa
{
    Task<MarcaVigente> VigenteAsync(Guid tenantId, CancellationToken ct);

    /// <summary>La versión con que ya salió una carta, para volver a armar su documento igual. Vacío = el de FLIT o Renting.</summary>
    Task<MarcaVigente> DeVersionAsync(Guid tenantId, Guid? membreteId, CancellationToken ct);
}
