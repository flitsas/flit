using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Configuracion;
using Flit.Comparendos.Api.Modulos.Plantillas;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Dp;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion;

/// <summary>Qué tipología procede, qué bloquea el envío y qué se adjuntaría.</summary>
public sealed partial class ServicioDp
{
    /// <summary>Tipologías habilitadas para la empresa, marcando las que proceden hoy (las procedentes primero).</summary>
    public async Task<IReadOnlyList<(TipologiaDp Tipologia, bool Procede)>> TipologiasAsync(Comparendo c, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(c);
        var estado = (await calendario.MotorAsync(ct).ConfigureAwait(false)).Evaluar(Plazos.Fechas(c), reloj.Hoy).Estado.ToString();
        var habilitadas = await (from t in db.Tipologias.AsNoTracking()
                                 join h in db.TipologiasEmpresa.AsNoTracking() on t.Id equals h.TipologiaId
                                 where h.TenantId == c.TenantId && h.Habilitada
                                 select t).ToListAsync(ct).ConfigureAwait(false);
        return habilitadas.Select(t => (t, t.EstadosLegalesPermitidos.Contains(estado))).OrderByDescending(x => x.Item2).ThenBy(x => x.t.Codigo).ToList();
    }

    /// <summary>
    /// HU #14608 (Epic #14606): qué tipología de derecho de petición aplica a un comparendo según las reglas de V1 y cuál se
    /// elegiría. Una tipología solo está disponible si la empresa la tiene habilitada y procede en el estado legal de hoy;
    /// con <paramref name="soloAutomatizables"/> (lo que haría el envío automático) además debe estar marcada como
    /// automatizable y su plantilla publicada tener revisión jurídica de un abogado. No envía ni guarda nada.
    /// </summary>
    public async Task<DecisionDp> DecidirAsync(Comparendo c, bool soloAutomatizables, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(c);
        var hoy = reloj.Hoy;
        var situacion = (await calendario.MotorAsync(ct).ConfigureAwait(false)).Evaluar(Plazos.Fechas(c), hoy);
        var candidatas = (await TipologiasAsync(c, ct).ConfigureAwait(false)).Where(x => x.Procede).Select(x => x.Tipologia).ToList();

        if (soloAutomatizables && candidatas.Count > 0)
        {
            var conjunto = (await capacidades.DeAsync(c.TenantId, ct).ConfigureAwait(false)).ConjuntoPlantillas;
            var automatizables = await db.TipologiasEmpresa.AsNoTracking()
                .Where(h => h.TenantId == c.TenantId && h.Habilitada && h.Automatizable)
                .Select(h => h.TipologiaId).ToListAsync(ct).ConfigureAwait(false);
            var revisadas = new List<TipologiaDp>();
            foreach (var t in candidatas.Where(t => automatizables.Contains(t.Id)))
            {
                var version = await plantillas.PublicadaAsync(conjunto, TipoPlantilla.DpDocumento, t.Id, ct).ConfigureAwait(false);
                if (version?.RevisadaJuridicamenteEn is not null)
                    revisadas.Add(t);
            }

            candidatas = revisadas;
        }

        var datos = new DatosDeSeleccion(
            c.CodigoInfraccion, c.FechaImposicion, c.FechaNotificacion, c.EsFotomulta, c.Activo, c.Pagado, c.TieneDp,
            PropietarioEsPersonaJuridica: PropietarioJuridico.Es(c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor, c.NitConsultado), situacion.DescuentoVigente);
        var disponibles = candidatas.Select(t => t.Codigo).ToHashSet(StringComparer.Ordinal);
        return new SelectorTipologiaDp(ReglasDpAutomatico.V1).Decidir(datos, hoy, disponibles);
    }

    /// <summary>Bloqueos de §6.8 en su orden, advertencias que no bloquean (S-54) y lo que se adjuntaría.</summary>
    public async Task<PreparacionDp> PrepararAsync(Comparendo c, Guid tipologiaId, bool masivo, bool reintento, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(c);
        var config = await capacidades.DeAsync(c.TenantId, ct).ConfigureAwait(false);
        var t = await db.Tipologias.AsNoTracking().FirstOrDefaultAsync(x => x.Id == tipologiaId, ct).ConfigureAwait(false) ?? throw ReglaException.NoEncontrado("La tipología");
        var habilitada = await db.TipologiasEmpresa.AnyAsync(h => h.TenantId == c.TenantId && h.TipologiaId == tipologiaId && h.Habilitada, ct).ConfigureAwait(false);
        var estado = (await calendario.MotorAsync(ct).ConfigureAwait(false)).Evaluar(Plazos.Fechas(c), reloj.Hoy).Estado;
        var ot = c.OrganismoTransitoId is { } otId ? await db.OrganismosTransito.AsNoTracking().FirstOrDefaultAsync(o => o.Id == otId, ct).ConfigureAwait(false) : null;
        var (propietarioEsDeLaEmpresa, rl) = await resolutor.DelPropietarioAsync(c, config.EmpresaNit, ParaFirmar.DerechoPeticion, ct).ConfigureAwait(false);
        var plantilla = await plantillas.PublicadaAsync(config.ConjuntoPlantillas, TipoPlantilla.DpDocumento, t.Id, ct).ConfigureAwait(false);

        var bloqueos = new List<Bloqueo>();
        void Si(bool condicion, string codigo, string mensaje)
        {
            if (condicion)
                bloqueos.Add(new Bloqueo(codigo, mensaje));
        }

        Si(!config.HasRightPetitionModule, "CAPACIDAD_DP_INACTIVA", "Tu empresa no tiene habilitados los derechos de petición.");
        Si(!c.Activo, "COMPARENDO_INACTIVO", "El comparendo está inactivo.");
        Si(c.Pagado, "COMPARENDO_PAGADO", "El comparendo está marcado como pagado: no admite derecho de petición.");
        Si(!reintento && await db.DerechosPeticion.AnyAsync(d => d.ComparendoId == c.Id, ct).ConfigureAwait(false), "YA_TIENE_DP", "El comparendo ya tiene un derecho de petición: solo admite uno.");
        // Epic #12977: desactivar una tesis del catálogo respeta a las empresas que ya la tenían; solo deja de ofrecerse.
        Si(!habilitada, "TIPOLOGIA_NO_HABILITADA", "La tipología no está habilitada para tu empresa.");
        Si(!t.EstadosLegalesPermitidos.Contains(estado.ToString()), "ESTADO_LEGAL_NO_PERMITIDO", $"«{t.Nombre}» no procede cuando el comparendo está {Formato.EstadoLegal(estado).ToLowerInvariant()}.");
        Si(masivo && !t.PermiteMasivo, "TIPOLOGIA_SIN_MASIVO", "La tipología no admite envío masivo.");
        Si(ot is null, "OT_SIN_MAPEAR", "El comparendo no tiene organismo de tránsito identificado.");
        Si(ot is { CorreosRadicacion.Count: 0 }, "OT_SIN_CORREO", "El organismo de tránsito no tiene correo de radicación.");
        // Hallazgo B9-1: el DP va a nombre del propietario y lo firma su representante; un propietario ajeno no se representa.
        Si(!propietarioEsDeLaEmpresa, "PROPIETARIO_AJENO", "El propietario del vehículo según la fuente no es la empresa ni uno de sus NITs vigilados.");
        Si(propietarioEsDeLaEmpresa && rl is null && config.RequiereRepresentanteLegal, "SIN_REPRESENTANTE_LEGAL", "La empresa exige representante legal y no hay uno activo del propietario (el del NIT, o el de la empresa si el propietario es la empresa) con permiso para firmar derechos de petición.");
        Si(plantilla is null, "SIN_PLANTILLA", "No hay una plantilla publicada para esta tipología.");
        // Hallazgo B9-2: el DP dice a qué correo responder; sin el de la empresa ni el del RL la respuesta no llega.
        Si(propietarioEsDeLaEmpresa && (rl is not null || !config.RequiereRepresentanteLegal) && string.IsNullOrWhiteSpace(config.CorreoRespuesta ?? rl?.Correo), "SIN_CORREO_RESPUESTA", "No hay un correo para recibir la respuesta del organismo: configura el correo de respuesta de la empresa o el del representante legal.");

        // Anexos del representante según la tipología; lo que falta solo advierte [Excel J7].
        var (anexos, advertencias) = AnexosDe(rl, t.AdjuntosRequeridos, _ => true);
        return new PreparacionDp(t, bloqueos, advertencias, ot, rl, anexos, config, estado);
    }

    /// <summary>Lo que acompaña la carta de un representante y lo que le falta.</summary>
    /// <param name="existe">Falso = el archivo ya no está: se avisa como si no lo hubieran cargado.</param>
    internal (IReadOnlyList<(string Nombre, Guid ArchivoId)> Anexos, IReadOnlyList<string> Advertencias) AnexosDe(RepresentanteLegal? rl, IEnumerable<string> requeridos, Func<Guid, bool> existe)
    {
        if (rl is null)
            return ([], []);
        var advertencias = new List<string>();
        var anexos = new List<(string, Guid)>();
        foreach (var adjunto in requeridos)
        {
            var (archivo, nombre) = adjunto switch
            {
                "Cedula" => (rl.CedulaArchivoId, "cedula-representante"),
                "CertificadoRepresentacion" => (rl.CertificadoArchivoId, "certificado-representacion"),
                _ => (rl.EscrituraArchivoId, "escritura-poder"),
            };
            if (archivo is { } id && existe(id))
                anexos.Add((nombre, id));
            else
                advertencias.Add($"Falta {NombreAnexo(nombre)}: se envía sin ese anexo.");
        }

        if (rl.FechaExpedicionCertificado is { } f && f.AddDays(30) < reloj.Hoy)
            advertencias.Add("El certificado de representación tiene más de 30 días (no bloquea el envío).");
        if (rl.FirmaArchivoId is null)
            advertencias.Add("El representante no tiene imagen de firma cargada: el documento sale sin firma gráfica.");
        return (anexos, advertencias);
    }

    /// <summary>El anexo del representante como lo lee el usuario (hallazgo B10-3).</summary>
    public static string EtiquetaAnexo(string clave) => clave switch
    {
        "cedula-representante" => "Cédula del representante legal",
        "certificado-representacion" => "Certificado de existencia y representación",
        "escritura-poder" => "Escritura o poder",
        _ => clave.Replace('-', ' '),
    };

    public static string NombreAnexo(string clave) => clave switch
    {
        "cedula-representante" => "la cédula del representante legal",
        "certificado-representacion" => "el certificado de existencia y representación",
        "escritura-poder" => "la escritura o el poder",
        _ => clave.Replace('-', ' '),
    };
}
