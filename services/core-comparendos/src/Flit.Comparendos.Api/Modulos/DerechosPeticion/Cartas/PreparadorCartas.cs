using System.Security.Cryptography;
using System.Text;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Configuracion;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

internal sealed record CandidatoCarta(Comparendo Comparendo, string Propietario, RepresentanteLegal? Representante, IReadOnlyList<ArgumentoAplicable> Argumentos);

/// <summary>Una carta preparada, con lo que hace falta para crearla.</summary>
/// <param name="Flota">La del propietario. Vacío = no se sabe: la carta no afirma quién tiene los vehículos.</param>
/// <param name="TextoVersionId">El texto aprobado con que se armó. Vacío solo con el bloqueo <c>SIN_TEXTO_APROBADO</c>.</param>
internal sealed record GrupoCarta(
    CartaPreparadaDto Carta, IReadOnlyList<CandidatoCarta> Items, CanalOrganismo Canal, ConfiguracionEmpresa Config, TipoFlota? Flota, Guid? TextoVersionId, IReadOnlyList<AnexoDto> Anexos)
{
    public RepresentanteLegal? Representante => Items[0].Representante;
}

/// <summary>Lo que se sabe hoy de un comparendo frente a una carta. <see cref="Motivo"/> vacío = puede ir.</summary>
internal sealed record SituacionComparendo(Comparendo Comparendo, string? Propietario, RepresentanteLegal? Representante, IReadOnlyList<ArgumentoAplicable> Argumentos, FueraDto? Motivo);

/// <summary>
/// DP 2.0 (épica #15228): qué cartas saldrían con unos comparendos y quién queda fuera. Una carta es de UN propietario ante UN organismo,
/// con 1 a 250 comparendos. No guarda nada ni reserva radicado.
/// </summary>
/// <remarks>La pieza S1.1 completa las tipologías a mano, los anexos y los bordes.</remarks>
public sealed class PreparadorCartas(
    ComparendosDb db, Capacidades capacidades, ResolutorRepresentante resolutor, CanalesDp canales, IArgumentosDp argumentos, ITextosDp textos, RegistroArchivos archivos, Reloj reloj)
{
    public const string PrefijoCarta = "DP";
    public const string PrefijoInsistencia = "IDP";
    public const string RadicadoVistaPrevia = "DP-XXXXXXXXXXXX-XXX";
    public const int MaximoSeleccion = 1000;

    public async Task<PreparacionCartasDto> PrepararAsync(Guid tenantId, PedidoPreparar pedido, CancellationToken ct)
    {
        var (grupos, fuera) = await AgruparAsync(tenantId, pedido, ct).ConfigureAwait(false);
        return new PreparacionCartasDto([.. grupos.Select(g => g.Carta)], fuera);
    }

    /// <summary>Lo que necesita el compositor para una de las cartas preparadas, con el radicado enmascarado.</summary>
    public async Task<SolicitudCarta> VistaPreviaAsync(Guid tenantId, PedidoVistaPrevia pedido, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        var (grupos, _) = await AgruparAsync(tenantId, new PedidoPreparar(pedido.ComparendoIds, pedido.TipologiaId), ct).ConfigureAwait(false);
        var g = grupos.FirstOrDefault(x => x.Carta.Clave == pedido.Clave)
            ?? throw ReglaException.Conflicto("CARTA_CAMBIO", "Los comparendos de esta carta cambiaron. Vuelve a armarla para ver cómo queda.");
        // Los mismos datos que se guardan al enviar: lo que se ve aquí es lo que sale.
        var (peticionario, datos) = Congelar(g, reloj.Hoy);
        return await SolicitudAsync(tenantId, RadicadoVistaPrevia, peticionario, datos, g.Anexos, ct).ConfigureAwait(false) with { VistaPrevia = true };
    }

    /// <summary>La carta ya creada, con el texto y el membrete con que se creó.</summary>
    internal async Task<SolicitudCarta> SolicitudAsync(CartaDp carta, CancellationToken ct)
    {
        var datos = DatosCongelados.Leer<DatosDocumentoCarta>(carta.DatosDocumento ?? "null");
        var peticionario = DatosCongelados.Leer<PeticionarioCongelado>(carta.PeticionarioSnapshot);
        var solicitud = await SolicitudAsync(carta.TenantId, carta.Radicado, peticionario, datos, DatosCongelados.Leer<List<AnexoDto>>(carta.Anexos), ct).ConfigureAwait(false);
        return solicitud with { TextoVersionId = carta.TextoVersionId, Marca = new MarcaCongelada(carta.MembreteId) };
    }

    private async Task<SolicitudCarta> SolicitudAsync(Guid tenantId, string radicado, PeticionarioCongelado p, DatosDocumentoCarta d, IReadOnlyList<AnexoDto> anexos, CancellationToken ct)
    {
        var firma = p.FirmaArchivoId is { } f ? (await archivos.LeerAsync(f, ct).ConfigureAwait(false))?.Contenido : null;
        return new SolicitudCarta(
            tenantId, radicado, d.Fecha,
            new PeticionarioCarta(p.Nombre, p.Documento, p.RepresentanteNombre, p.RepresentanteDocumento, p.RepresentanteCargo, p.CorreoRespuesta, p.Direccion, p.Ciudad, firma),
            d.Destinatario, d.Renglones, d.Flota, [.. anexos.Select(a => a.Nombre)]);
    }

    /// <summary>Todo lo que afirma la carta, para guardarlo con ella.</summary>
    internal static (PeticionarioCongelado Peticionario, DatosDocumentoCarta Datos) Congelar(GrupoCarta g, DateOnly fecha)
    {
        var rl = g.Representante;
        var peticionario = new PeticionarioCongelado(
            g.Carta.PropietarioNombre ?? g.Config.EmpresaNombre ?? string.Empty,
            EsNit(g.Items[0].Comparendo) ? Nit.ConDigito(g.Carta.PropietarioDocumento) ?? g.Carta.PropietarioDocumento : g.Carta.PropietarioDocumento,
            rl?.Nombres, rl?.NumeroDocumento, rl?.Cargo, g.Config.CorreoRespuesta ?? rl?.Correo ?? string.Empty, rl?.DireccionNotificacion, rl?.CiudadNotificacion, rl?.FirmaArchivoId);
        var datos = new DatosDocumentoCarta(
            fecha, new DestinatarioCarta(g.Canal.Nombre, g.Canal.Organismo.Municipio, g.Canal.Direccion, g.Canal.Destino is [var correo, ..] ? correo : null), g.Flota,
            [.. g.Items.Select((x, i) => new RenglonCarta(
                x.Comparendo.Id, i + 1, x.Comparendo.Numero, x.Comparendo.Placa, x.Comparendo.FechaImposicion, x.Comparendo.CodigoInfraccion, x.Comparendo.ValorTotal,
                x.Comparendo.FechaNotificacion is not null, AcuerdoPago(x.Comparendo.EstadoCarteraCodigo), [.. x.Argumentos.Select(a => a.Letra)]))]);
        return (peticionario, datos);
    }

    /// <summary>
    /// El tipo de flota de cada propietario. El de la empresa solo vale para su propio NIT: sin dato, la carta no dice de quién era la
    /// tenencia.
    /// </summary>
    private async Task<Dictionary<string, TipoFlota?>> FlotasAsync(Guid tenantId, List<string> propietarios, ConfiguracionEmpresa config, CancellationToken ct)
    {
        var suyas = (await db.IdentificacionesMonitoreadas.AsNoTracking()
                .Where(n => n.TenantId == tenantId && n.Activo && n.TipoDocumento == TipoDocumento.NIT && n.TipoFlota != null && propietarios.Contains(n.NumeroBase))
                .Select(n => new { n.NumeroBase, n.TipoFlota }).ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(n => n.NumeroBase).ToDictionary(g => g.Key, g => g.First().TipoFlota);
        var propio = PropietarioCarta.Documento(TipoDocumento.NIT, config.EmpresaNit, null);
        return propietarios.ToDictionary(p => p, p => suyas.GetValueOrDefault(p) ?? (p == propio ? config.TipoFlota : null));
    }

    /// <summary>Códigos de cartera del SIMIT con acuerdo de pago: 2, 14 y 19 (el 12 es cobro coactivo).</summary>
    public static bool AcuerdoPago(string? codigoCartera) => codigoCartera?.Trim().TrimStart('0') is "2" or "14" or "19";

    private static bool EsNit(Comparendo c) => Domain.Dp.PropietarioJuridico.Es(c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor ?? c.NitConsultado, c.NitConsultado);

    internal async Task<(IReadOnlyList<GrupoCarta> Grupos, IReadOnlyList<FueraDto> Fuera)> AgruparAsync(Guid tenantId, PedidoPreparar pedido, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        if (pedido.TipologiaId is not null)
            throw ReglaException.EnConstruccion("S1.1");
        var ids = (pedido.ComparendoIds ?? []).Distinct().ToList();
        if (ids.Count is 0 or > MaximoSeleccion)
            throw new ReglaException("SELECCION_INVALIDA", $"Selecciona entre 1 y {MaximoSeleccion} comparendos.");
        var comparendos = await db.Comparendos.AsNoTracking().Where(c => c.TenantId == tenantId && ids.Contains(c.Id)).ToListAsync(ct).ConfigureAwait(false);
        if (comparendos.Count != ids.Count)
            throw ReglaException.NoEncontrado("Uno de los comparendos");

        var config = await capacidades.DeAsync(tenantId, ct).ConfigureAwait(false);
        var conDp = (await db.DerechosPeticion.AsNoTracking().Where(d => d.TenantId == tenantId && ids.Contains(d.ComparendoId)).Select(d => d.ComparendoId).ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
        var texto = await textos.VigenteAsync(tenantId, ct).ConfigureAwait(false);
        var nombres = texto?.Contenido.Argumentos.ToDictionary(a => a.Letra, a => a.Corto) ?? [];
        var situaciones = await EvaluarAsync(tenantId, comparendos, conDp, config, ct).ConfigureAwait(false);
        var fuera = situaciones.Where(x => x.Motivo is not null).Select(x => x.Motivo!).ToList();
        var candidatos = situaciones.Where(x => x.Motivo is null).Select(x => new CandidatoCarta(x.Comparendo, x.Propietario!, x.Representante, x.Argumentos)).ToList();

        var porOrganismo = await canales.DeAsync([.. candidatos.Select(x => x.Comparendo.OrganismoTransitoId!.Value).Distinct()], ct).ConfigureAwait(false);
        var flotas = await FlotasAsync(tenantId, [.. candidatos.Select(x => x.Propietario).Distinct()], config, ct).ConfigureAwait(false);
        var grupos = new List<GrupoCarta>();
        foreach (var g in candidatos.GroupBy(x => (x.Propietario, Organismo: x.Comparendo.OrganismoTransitoId!.Value))
                     .OrderBy(g => porOrganismo[g.Key.Organismo].Organismo.Nombre, StringComparer.Ordinal).ThenBy(g => g.Key.Propietario, StringComparer.Ordinal))
        {
            var partes = g.Chunk(EnvioCartaDp.MaxComparendos).ToList();
            for (var i = 0; i < partes.Count; i++)
                grupos.Add(Armar(g.Key.Propietario, partes[i], i + 1, partes.Count, porOrganismo[g.Key.Organismo], config, flotas[g.Key.Propietario], texto?.VersionId, nombres));
        }

        return (grupos, fuera);
    }

    /// <summary>
    /// Los comparendos de una carta que hoy ya no podrían ir en ella, con el motivo: se pagó, cambió de dueño u organismo, o dejó de
    /// aplicar alguno de los argumentos que la carta afirma.
    /// </summary>
    internal async Task<IReadOnlyList<FueraDto>> YaNoAplicanAsync(CartaDp carta, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(carta);
        var letras = await db.DerechosPeticion.AsNoTracking().Where(d => d.TenantId == carta.TenantId && d.CartaId == carta.Id)
            .Select(d => new { d.ComparendoId, d.Argumentos }).ToDictionaryAsync(d => d.ComparendoId, d => d.Argumentos, ct).ConfigureAwait(false);
        var ids = letras.Keys.ToList();
        var comparendos = await db.Comparendos.AsNoTracking().Where(c => c.TenantId == carta.TenantId && ids.Contains(c.Id)).ToListAsync(ct).ConfigureAwait(false);
        var config = await capacidades.DeAsync(carta.TenantId, ct).ConfigureAwait(false);
        var situaciones = await EvaluarAsync(carta.TenantId, comparendos, [], config, ct).ConfigureAwait(false);
        return [.. situaciones.Select(x => x.Motivo
            ?? (x.Comparendo.OrganismoTransitoId != carta.OrganismoTransitoId ? Fuera(x.Comparendo, "CAMBIO_ORGANISMO", "Ahora es de otro organismo de tránsito.")
                : x.Propietario != carta.PropietarioDocumento ? Fuera(x.Comparendo, "CAMBIO_PROPIETARIO", "Ahora es de otro propietario.")
                : letras[x.Comparendo.Id].Except(x.Argumentos.Select(a => a.Letra.ToString())).ToList() is { Count: > 0 } perdidos
                    ? Fuera(x.Comparendo, "ARGUMENTO_NO_APLICA", $"Ya no aplica el argumento {string.Join(", ", perdidos)}.")
                : null)).OfType<FueraDto>()];
    }

    /// <summary>Si cada comparendo puede ir en una carta y, si no, por qué. En el orden en que van en la tabla de la carta.</summary>
    private async Task<IReadOnlyList<SituacionComparendo>> EvaluarAsync(Guid tenantId, List<Comparendo> comparendos, HashSet<Guid> conDp, ConfiguracionEmpresa config, CancellationToken ct)
    {
        var letras = await argumentos.DeAsync(tenantId, comparendos, reloj.Hoy, ct).ConfigureAwait(false);
        // Muchos comparendos son del mismo dueño: el representante se busca una vez por dueño.
        var duenos = new Dictionary<(TipoDocumento?, string?, string?, Guid?), (bool Propio, RepresentanteLegal? Representante)>();
        var situaciones = new List<SituacionComparendo>();
        foreach (var c in comparendos.OrderBy(c => c.FechaImposicion).ThenBy(c => c.NumeroNormalizado, StringComparer.Ordinal))
        {
            var clave = (c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor, c.NitConsultado, c.IdentificacionMonitoreadaId);
            if (!duenos.TryGetValue(clave, out var dueno))
                duenos[clave] = dueno = await resolutor.DelPropietarioAsync(c, config.EmpresaNit, ParaFirmar.DerechoPeticion, ct).ConfigureAwait(false);
            var propietario = PropietarioCarta.Documento(c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor, c.NitConsultado);
            var motivo =
                !c.Activo ? Fuera(c, "COMPARENDO_INACTIVO", "El comparendo está inactivo.")
                : c.Pagado ? Fuera(c, "COMPARENDO_PAGADO", "El comparendo está marcado como pagado.")
                : conDp.Contains(c.Id) ? Fuera(c, "YA_TIENE_DP", "Ya tiene un derecho de petición: solo admite uno.")
                : c.OrganismoTransitoId is null ? Fuera(c, "OT_SIN_MAPEAR", "No tiene organismo de tránsito identificado.")
                : propietario is null || !dueno.Propio ? Fuera(c, "PROPIETARIO_AJENO", "El propietario según la fuente no es la empresa ni uno de sus NITs vigilados.")
                : letras[c.Id].Count == 0 ? Fuera(c, "SIN_ARGUMENTOS", "Hoy no aplica ninguno de los argumentos.")
                : null;
            situaciones.Add(new SituacionComparendo(c, propietario, dueno.Representante, letras[c.Id], motivo));
        }

        return situaciones;
    }

    private static FueraDto Fuera(Comparendo c, string codigo, string motivo) => new(c.Id, c.Numero, c.Placa, codigo, motivo);

    private static GrupoCarta Armar(
        string propietario, CandidatoCarta[] items, int parte, int partes, CanalOrganismo canal, ConfiguracionEmpresa config, TipoFlota? flota, Guid? texto,
        Dictionary<LetraArgumento, string> nombres)
    {
        var rl = items[0].Representante;
        var bloqueos = new List<Bloqueo>();
        void Si(bool condicion, string codigo, string mensaje)
        {
            if (condicion)
                bloqueos.Add(new Bloqueo(codigo, mensaje));
        }

        Si(!config.HasRightPetitionModule, "CAPACIDAD_DP_INACTIVA", "Tu empresa no tiene habilitados los derechos de petición.");
        Si(texto is null, "SIN_TEXTO_APROBADO", "No hay un texto aprobado para los derechos de petición.");
        Si(rl is null && config.RequiereRepresentanteLegal, "SIN_REPRESENTANTE_LEGAL", "No hay un representante legal activo del propietario con permiso para firmar derechos de petición.");
        Si((rl is not null || !config.RequiereRepresentanteLegal) && string.IsNullOrWhiteSpace(config.CorreoRespuesta ?? rl?.Correo), "SIN_CORREO_RESPUESTA", "No hay un correo para recibir la respuesta del organismo: configura el de la empresa o el del representante legal.");
        Si(canal.Canal == CanalRadicacionDp.Correo && canal.Destino.Count == 0, "OT_SIN_CORREO", "El organismo de tránsito no tiene correo de radicación.");

        var advertencias = new List<string>();
        if (!canal.Comprobado)
            advertencias.Add("Nadie ha comprobado por dónde recibe peticiones este organismo.");
        if (rl is not null && rl.FirmaArchivoId is null)
            advertencias.Add("El representante no tiene imagen de firma cargada: el documento sale sin firma gráfica.");

        var anexos = new List<AnexoDto>();
        var carta = new CartaPreparadaDto(
            Clave(propietario, canal.Organismo.Id, items), propietario,
            items.Select(x => x.Comparendo.NombreInfractor).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)),
            canal.Organismo.Id, canal.Organismo.Nombre, parte, partes, canal.Canal.ToString(), canal.Comprobado, canal.EnlacePortal, canal.Instrucciones, canal.Destino, canal.Copia,
            rl?.Nombres, [.. anexos.Select(a => a.Nombre)], items.Length, items.Sum(x => x.Comparendo.ValorTotal ?? 0m),
            [.. items.Select((x, i) => new RenglonPreparadoDto(
                x.Comparendo.Id, i + 1, x.Comparendo.Numero, x.Comparendo.Placa, x.Comparendo.FechaImposicion, x.Comparendo.CodigoInfraccion, x.Comparendo.ValorTotal,
                [.. x.Argumentos.Select(a => new ArgumentoDto(a.Letra, nombres.GetValueOrDefault(a.Letra) ?? a.Letra.ToString(), a.Razon))]))],
            bloqueos, advertencias);
        return new GrupoCarta(carta, items, canal, config, flota, texto, anexos);
    }

    /// <summary>Cambia si cambian los comparendos o los argumentos de alguno: quien aprobó una carta no envía otra.</summary>
    private static string Clave(string propietario, Guid organismo, IEnumerable<CandidatoCarta> items) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{propietario}|{organismo}|{string.Join(',', items.OrderBy(x => x.Comparendo.Id).Select(x => $"{x.Comparendo.Id}:{string.Concat(x.Argumentos.Select(a => a.Letra).Order())}"))}")))[..24];
}
