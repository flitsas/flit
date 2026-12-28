using System.Globalization;
using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Plantillas;
using Flit.Comparendos.Domain.Plazos;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Plantillas;

/// <summary>Formatos de §6.15: «1 de octubre de 2026» y «$ 1.234.567».</summary>
public static class Formato
{
    private static readonly string[] Meses = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre"];

    public static string? Fecha(DateOnly? d) => d is { } x ? $"{x.Day} de {Meses[x.Month - 1]} de {x.Year}" : null;

    public static string? Pesos(decimal? v) =>
        v is { } x ? "$ " + Math.Round(x, 0, MidpointRounding.AwayFromZero).ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.') : null;

    private static readonly HashSet<string> Conectores = new(StringComparer.Ordinal) { "de", "del", "la", "las", "los", "y", "e", "en" };

    /// <summary>
    /// Hallazgo del 22-oct (HU #13883): los nombres llegan del SIMIT o de la API en MAYÚSCULAS. Solo si todo el texto viene
    /// en mayúsculas se pasa a nombre propio: «LAURA GÓMEZ DE LA ROSA» → «Laura Gómez de la Rosa». Las siglas con punto
    /// («S.A.S.») y las palabras con números se conservan, y un texto escrito a mano se deja como está.
    /// </summary>
    public static string? NombrePropio(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto) || texto.Any(char.IsLower))
            return texto?.Trim();
        var palabras = texto.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < palabras.Length; i++)
        {
            var p = palabras[i];
            // Siglas con punto («S.A.S.») y códigos con números (una placa) quedan como vienen.
            if (p.Contains('.', StringComparison.Ordinal) || !p.Any(char.IsLetter) || p.Any(char.IsDigit))
                continue;
            var minuscula = p.ToLowerInvariant();
            palabras[i] = i > 0 && Conectores.Contains(minuscula) ? minuscula : char.ToUpperInvariant(minuscula[0]) + minuscula[1..];
        }

        return string.Join(' ', palabras);
    }

    public static string EstadoLegal(EstadoLegal e) => e switch
    {
        Domain.Plazos.EstadoLegal.EnTiempo => "En tiempo",
        Domain.Plazos.EstadoLegal.Vencido => "Vencido",
        Domain.Plazos.EstadoLegal.Caducado => "Caducado",
        Domain.Plazos.EstadoLegal.Prescrito => "Prescrito",
        _ => "Sin notificación",
    };
}

/// <summary>Lo que se le puede agregar al contexto de un comparendo según el documento (DP, portal…).</summary>
public sealed record ExtrasContexto(
    RepresentanteLegal? Representante = null,
    byte[]? FirmaPng = null,
    string? Radicado = null,
    DateOnly? FechaDp = null,
    TipologiaDp? Tipologia = null,
    string? PortalEnlace = null,
    DateOnly? PortalVence = null);

/// <summary>
/// Valores de las variables (§6.15) para un comparendo concreto. El peticionario es el titular del comparendo (su
/// nombre y documento, o el titular del NIT monitoreado) y nunca FLIT [Excel P6].
/// </summary>
public sealed class ContextoPlantilla(ComparendosDb db, CalendarioService calendario, Reloj reloj, IConfiguration configuration)
{
    /// <summary>
    /// Épica #14915: donde el organismo debe responder, el mismo del «responder a». El de la empresa; si no tiene uno válido, el buzón que lee
    /// FLIT (tramitesvehiculos@); el del representante solo si ese buzón se apagó en la configuración.
    /// </summary>
    internal string? CorreoDeRespuesta(ConfiguracionEmpresa? config, RepresentanteLegal? rl) => Correo.RemitenteDp.CorreoDeRespuesta(config?.CorreoRespuesta, configuration) ?? rl?.Correo;

    public async Task<Dictionary<string, string?>> DeAsync(Comparendo c, ExtrasContexto? extras, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(c);
        extras ??= new ExtrasContexto();
        var hoy = reloj.Hoy;
        var motor = await calendario.MotorAsync(ct).ConfigureAwait(false);
        var s = motor.Evaluar(Plazos.Fechas(c), hoy);
        var config = await db.ConfiguracionesEmpresa.AsNoTracking().FirstOrDefaultAsync(e => e.TenantId == c.TenantId, ct).ConfigureAwait(false);
        var ot = c.OrganismoTransitoId is { } otId ? await db.OrganismosTransito.AsNoTracking().FirstOrDefaultAsync(o => o.Id == otId, ct).ConfigureAwait(false) : null;
        var nit = c.IdentificacionMonitoreadaId is { } nid ? await db.IdentificacionesMonitoreadas.AsNoTracking().FirstOrDefaultAsync(n => n.Id == nid, ct).ConfigureAwait(false) : null;
        var conductor = c.Contraventor ?? await db.Contraventores.AsNoTracking().FirstOrDefaultAsync(k => k.ComparendoId == c.Id, ct).ConfigureAwait(false);
        var rl = extras.Representante;

        // El tipo y el número salen del mismo sitio: los del comparendo o, si no trae número, los del NIT consultado.
        var (peticionarioDocumento, peticionarioTipo) = string.IsNullOrWhiteSpace(c.NumeroDocumentoInfractor) && nit is not null
            ? (nit.NumeroBase, nit.TipoDocumento)
            : (c.NumeroDocumentoInfractor, c.TipoDocumentoInfractor ?? nit?.TipoDocumento ?? TipoDocumento.NIT);
        if (peticionarioTipo == TipoDocumento.NIT)
            peticionarioDocumento = Nit.ConDigito(peticionarioDocumento, nit?.NumeroBase, config?.EmpresaNit);

        var peticionarioNombre = await NombreDelPropietarioAsync(c, nit, config, ct).ConfigureAwait(false);

        var porcentaje = s.DescuentoVigente switch { Descuento.Cincuenta => 50, Descuento.Veinticinco => 25, _ => 0 };
        return new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["comparendo.numero"] = c.Numero,
            ["comparendo.placa"] = c.Placa,
            ["comparendo.fecha_imposicion"] = Formato.Fecha(c.FechaImposicion),
            ["comparendo.fecha_notificacion"] = Formato.Fecha(c.FechaNotificacion) ?? "(sin fecha de notificación)",
            ["comparendo.tiene_notificacion"] = c.FechaNotificacion is null ? null : "sí",
            ["comparendo.codigo_infraccion"] = c.CodigoInfraccion,
            ["comparendo.descripcion_infraccion"] = c.DescripcionInfraccion?.TrimEnd().TrimEnd('.'), // va entre paréntesis o a mitad de frase: sin punto final (B9-3)
            ["comparendo.direccion_infraccion"] = c.DireccionInfraccion,
            ["comparendo.valor_total"] = Formato.Pesos(c.ValorTotal),
            ["comparendo.secretaria"] = ot?.Nombre ?? c.SecretariaTexto,
            ["comparendo.es_fotomulta"] = c.EsFotomulta == false ? "comparendo físico" : "fotomulta",
            ["comparendo.fecha_caducidad"] = Formato.Fecha(c.FechaCaducidad),
            ["comparendo.fecha_prescripcion"] = Formato.Fecha(c.FechaPrescripcion),
            ["comparendo.estado_legal"] = Formato.EstadoLegal(s.Estado),
            ["descuento.ventana"] = porcentaje > 0 ? $"{porcentaje}% de descuento" : "sin descuento",
            ["descuento.porcentaje"] = porcentaje.ToString(CultureInfo.InvariantCulture),
            ["descuento.fecha_fin_50"] = Formato.Fecha(c.FechaFinDescuento50),
            ["descuento.fecha_fin_25"] = Formato.Fecha(c.FechaFinDescuento25),
            ["ot.nombre"] = ot?.Nombre ?? c.SecretariaTexto,
            ["ot.codigo"] = ot?.Codigo,
            ["ot.municipio"] = ot?.Municipio,
            ["ot.departamento"] = ot?.Departamento,
            ["peticionario.nombre"] = Formato.NombrePropio(peticionarioNombre),
            ["peticionario.tipo_documento"] = peticionarioTipo.ToString(),
            ["peticionario.numero_documento"] = peticionarioDocumento,
            ["peticionario.direccion"] = rl?.DireccionNotificacion,
            ["rl.nombres"] = rl?.Nombres,
            ["rl.tipo_documento"] = rl?.TipoDocumento.ToString(),
            ["rl.numero_documento"] = rl?.NumeroDocumento,
            ["rl.cargo"] = rl?.Cargo ?? (rl is null ? null : "Representante legal"),
            ["rl.correo"] = rl?.Correo,
            ["rl.firma_imagen"] = extras.FirmaPng is { Length: > 0 } firma ? $"<img src=\"data:image/png;base64,{Convert.ToBase64String(firma)}\" width=\"180\" />" : string.Empty,
            ["empresa.razon_social"] = config?.EmpresaNombre,
            ["empresa.nit"] = config?.EmpresaNit is { } empresaNit ? $"{empresaNit}-{Nit.DigitoVerificacion(empresaNit)}" : null,
            ["empresa.correo_respuesta"] = CorreoDeRespuesta(config, rl),
            ["dp.radicado"] = extras.Radicado,
            ["dp.fecha"] = Formato.Fecha(extras.FechaDp ?? hoy),
            ["dp.tipologia_nombre"] = extras.Tipologia?.Nombre,
            ["dp.fundamento"] = extras.Tipologia?.DescripcionJuridica,
            ["conductor.nombres"] = Formato.NombrePropio(conductor?.Nombres),
            ["conductor.tipo_documento"] = conductor?.TipoDocumento?.ToString(),
            ["conductor.numero_documento"] = conductor?.NumeroDocumento,
            ["conductor.correo"] = conductor?.Correo,
            ["conductor.telefono"] = conductor?.Telefono,
            ["conductor.direccion"] = conductor?.Direccion,
            ["conductor.ciudad"] = conductor?.Ciudad,
            ["portal.enlace"] = extras.PortalEnlace,
            ["portal.vence"] = Formato.Fecha(extras.PortalVence),
            ["hoy"] = Formato.Fecha(hoy),
            ["anio"] = hoy.Year.ToString(CultureInfo.InvariantCulture),
        };
    }

    /// <summary>
    /// El nombre de quien es dueño del documento que se escribe a su lado, con la misma regla de la carta: el titular registrado de ESE NIT
    /// (HU #13883: el SIMIT corta los nombres), el que trae el comparendo y el de la empresa solo si el NIT es el suyo. El titular del NIT
    /// consultado puede ser otro. Vacío = no se sabe, y un escrito que lo necesita no sale (<see cref="ServicioPlantillas.ArmarAsync"/>).
    /// </summary>
    private async Task<string?> NombreDelPropietarioAsync(Comparendo c, IdentificacionMonitoreada? nit, ConfiguracionEmpresa? config, CancellationToken ct)
    {
        var documento = PropietarioCarta.Documento(c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor, c.NitConsultado ?? nit?.NumeroBase);
        // Sin ningún documento no hay con qué mezclarlo: se nombra a la empresa que gestiona el comparendo.
        if (documento is null)
            return Primero(c.NombreInfractor, config?.EmpresaNombre);
        var suyo = (await PreparadorCartas.PropietariosAsync(db, c.TenantId, [documento], config ?? new ConfiguracionEmpresa { TenantId = c.TenantId }, ct).ConfigureAwait(false))[documento];
        // El NIT consultado puede haberse dejado de vigilar; si es el del propietario, su titular sigue siendo el bueno.
        return Primero(suyo.Titular, nit?.NumeroBase == documento ? nit.NombreTitular : null, c.NombreInfractor, suyo.NombreEmpresa);
    }

    private static string? Primero(params string?[] nombres) => nombres.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));

    public static Dictionary<string, string?> Ejemplo() =>
        VariablesPlantilla.Todas.ToDictionary(v => v.Nombre, v => v.Nombre == "rl.firma_imagen" ? string.Empty : (string?)v.Ejemplo, StringComparer.Ordinal);
}
