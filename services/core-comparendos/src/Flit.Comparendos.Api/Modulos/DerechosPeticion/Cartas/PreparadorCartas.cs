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

/// <summary>
/// DP 2.0 (épica #15228): qué cartas saldrían con unos comparendos y quién queda fuera. Una carta es de UN propietario ante UN organismo,
/// con 1 a 250 comparendos. No guarda nada ni reserva radicado.
/// </summary>
/// <remarks>
/// Base del sprint: agrupa de verdad, con los motivos que ya existen en el envío de a uno. La pieza S1.1 completa las tipologías a mano,
/// los anexos y los bordes.
/// </remarks>
public sealed class PreparadorCartas(
    ComparendosDb db, Capacidades capacidades, ResolutorRepresentante resolutor, CanalesDp canales, IArgumentosDp argumentos, ITextosDp textos, RegistroArchivos archivos, Reloj reloj)
{
    public const string PrefijoCarta = "DP";
    public const string PrefijoInsistencia = "IDP";
    public const string RadicadoVistaPrevia = "DP-XXXXXXXXXXXX-XXX";
    public const int MaximoSeleccion = 1000;

    private sealed record Candidato(Comparendo Comparendo, string Propietario, RepresentanteLegal? Representante, IReadOnlyList<ArgumentoAplicable> Argumentos);

    private sealed record Grupo(CartaPreparadaDto Carta, IReadOnlyList<Candidato> Items, CanalOrganismo Canal, ConfiguracionEmpresa Config);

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
        var rl = g.Items[0].Representante;
        var firma = rl?.FirmaArchivoId is { } f ? (await archivos.LeerAsync(f, ct).ConfigureAwait(false))?.Contenido : null;
        var c = g.Items[0].Comparendo;
        return new SolicitudCarta(
            tenantId, RadicadoVistaPrevia, reloj.Hoy,
            new PeticionarioCarta(
                g.Carta.PropietarioNombre ?? g.Config.EmpresaNombre ?? string.Empty,
                EsNit(c) ? Nit.ConDigito(g.Carta.PropietarioDocumento) ?? g.Carta.PropietarioDocumento : g.Carta.PropietarioDocumento,
                rl?.Nombres, rl?.NumeroDocumento, rl?.Cargo, g.Config.CorreoRespuesta ?? rl?.Correo ?? string.Empty, rl?.DireccionNotificacion, rl?.CiudadNotificacion, firma),
            new DestinatarioCarta(g.Canal.Nombre, g.Canal.Organismo.Municipio, g.Canal.Direccion, g.Canal.Destino is [var correo, ..] ? correo : null),
            [.. g.Items.Select((x, i) => new RenglonCarta(
                x.Comparendo.Id, i + 1, x.Comparendo.Numero, x.Comparendo.Placa, x.Comparendo.FechaImposicion, x.Comparendo.CodigoInfraccion, x.Comparendo.ValorTotal,
                x.Comparendo.FechaNotificacion is not null, AcuerdoPago(x.Comparendo.EstadoCarteraCodigo), [.. x.Argumentos.Select(a => a.Letra)]))],
            await FlotaAsync(tenantId, g, ct).ConfigureAwait(false), g.Carta.Anexos, VistaPrevia: true);
    }

    /// <summary>La del propietario. La de la empresa solo vale para su propio NIT: sin dato, la carta no dice de quién era la tenencia.</summary>
    private async Task<TipoFlota?> FlotaAsync(Guid tenantId, Grupo g, CancellationToken ct)
    {
        var propietario = g.Carta.PropietarioDocumento;
        var suya = await db.IdentificacionesMonitoreadas.AsNoTracking()
            .Where(n => n.TenantId == tenantId && n.Activo && n.TipoDocumento == TipoDocumento.NIT && n.NumeroBase == propietario)
            .Select(n => n.TipoFlota).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return suya ?? (PropietarioCarta.Documento(TipoDocumento.NIT, g.Config.EmpresaNit, null) == propietario ? g.Config.TipoFlota : null);
    }

    /// <summary>Códigos de cartera del SIMIT con acuerdo de pago: 2, 14 y 19 (el 12 es cobro coactivo).</summary>
    public static bool AcuerdoPago(string? codigoCartera) => codigoCartera?.Trim().TrimStart('0') is "2" or "14" or "19";

    private static bool EsNit(Comparendo c) => Domain.Dp.PropietarioJuridico.Es(c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor ?? c.NitConsultado, c.NitConsultado);

    private async Task<(IReadOnlyList<Grupo> Grupos, IReadOnlyList<FueraDto> Fuera)> AgruparAsync(Guid tenantId, PedidoPreparar pedido, CancellationToken ct)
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
        var letras = await argumentos.DeAsync(tenantId, comparendos, reloj.Hoy, ct).ConfigureAwait(false);
        var texto = await textos.VigenteAsync(tenantId, ct).ConfigureAwait(false);
        var nombres = texto?.Contenido.Argumentos.ToDictionary(a => a.Letra, a => a.Corto) ?? [];

        var candidatos = new List<Candidato>();
        var fuera = new List<FueraDto>();
        // Muchos comparendos son del mismo dueño: el representante se busca una vez por dueño.
        var duenos = new Dictionary<(TipoDocumento?, string?, string?, Guid?), (bool Propio, RepresentanteLegal? Representante)>();
        foreach (var c in comparendos.OrderBy(c => c.FechaImposicion).ThenBy(c => c.NumeroNormalizado, StringComparer.Ordinal))
        {
            var clave = (c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor, c.NitConsultado, c.IdentificacionMonitoreadaId);
            if (!duenos.TryGetValue(clave, out var dueno))
                duenos[clave] = dueno = await resolutor.DelPropietarioAsync(c, config.EmpresaNit, ParaFirmar.DerechoPeticion, ct).ConfigureAwait(false);
            var propietario = PropietarioCarta.Documento(c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor, c.NitConsultado);
            (string Codigo, string Motivo)? motivo =
                !c.Activo ? ("COMPARENDO_INACTIVO", "El comparendo está inactivo.")
                : c.Pagado ? ("COMPARENDO_PAGADO", "El comparendo está marcado como pagado.")
                : conDp.Contains(c.Id) ? ("YA_TIENE_DP", "Ya tiene un derecho de petición: solo admite uno.")
                : c.OrganismoTransitoId is null ? ("OT_SIN_MAPEAR", "No tiene organismo de tránsito identificado.")
                : propietario is null || !dueno.Propio ? ("PROPIETARIO_AJENO", "El propietario según la fuente no es la empresa ni uno de sus NITs vigilados.")
                : letras[c.Id].Count == 0 ? ("SIN_ARGUMENTOS", "Hoy no aplica ninguno de los argumentos.")
                : null;
            if (motivo is { } m)
                fuera.Add(new FueraDto(c.Id, c.Numero, c.Placa, m.Codigo, m.Motivo));
            else
                candidatos.Add(new Candidato(c, propietario!, dueno.Representante, letras[c.Id]));
        }

        var porOrganismo = await canales.DeAsync([.. candidatos.Select(x => x.Comparendo.OrganismoTransitoId!.Value).Distinct()], ct).ConfigureAwait(false);
        var grupos = new List<Grupo>();
        foreach (var g in candidatos.GroupBy(x => (x.Propietario, Organismo: x.Comparendo.OrganismoTransitoId!.Value))
                     .OrderBy(g => porOrganismo[g.Key.Organismo].Organismo.Nombre, StringComparer.Ordinal).ThenBy(g => g.Key.Propietario, StringComparer.Ordinal))
        {
            var partes = g.Chunk(EnvioCartaDp.MaxComparendos).ToList();
            for (var i = 0; i < partes.Count; i++)
                grupos.Add(Armar(g.Key.Propietario, partes[i], i + 1, partes.Count, porOrganismo[g.Key.Organismo], config, texto is not null, nombres));
        }

        return (grupos, fuera);
    }

    private static Grupo Armar(
        string propietario, IReadOnlyList<Candidato> items, int parte, int partes, CanalOrganismo canal, ConfiguracionEmpresa config, bool hayTexto, Dictionary<LetraArgumento, string> nombres)
    {
        var rl = items[0].Representante;
        var bloqueos = new List<Bloqueo>();
        void Si(bool condicion, string codigo, string mensaje)
        {
            if (condicion)
                bloqueos.Add(new Bloqueo(codigo, mensaje));
        }

        Si(!config.HasRightPetitionModule, "CAPACIDAD_DP_INACTIVA", "Tu empresa no tiene habilitados los derechos de petición.");
        Si(!hayTexto, "SIN_TEXTO_APROBADO", "No hay un texto aprobado para los derechos de petición.");
        Si(rl is null && config.RequiereRepresentanteLegal, "SIN_REPRESENTANTE_LEGAL", "No hay un representante legal activo del propietario con permiso para firmar derechos de petición.");
        Si((rl is not null || !config.RequiereRepresentanteLegal) && string.IsNullOrWhiteSpace(config.CorreoRespuesta ?? rl?.Correo), "SIN_CORREO_RESPUESTA", "No hay un correo para recibir la respuesta del organismo: configura el de la empresa o el del representante legal.");
        Si(canal.Canal == CanalRadicacionDp.Correo && canal.Destino.Count == 0, "OT_SIN_CORREO", "El organismo de tránsito no tiene correo de radicación.");

        var advertencias = new List<string>();
        if (!canal.Comprobado)
            advertencias.Add("Nadie ha comprobado por dónde recibe peticiones este organismo.");
        if (rl is not null && rl.FirmaArchivoId is null)
            advertencias.Add("El representante no tiene imagen de firma cargada: el documento sale sin firma gráfica.");

        var carta = new CartaPreparadaDto(
            Clave(propietario, canal.Organismo.Id, items), propietario,
            items.Select(x => x.Comparendo.NombreInfractor).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)),
            canal.Organismo.Id, canal.Organismo.Nombre, parte, partes, canal.Canal.ToString(), canal.Comprobado, canal.EnlacePortal, canal.Instrucciones, canal.Destino, canal.Copia,
            rl?.Nombres, [], items.Count, items.Sum(x => x.Comparendo.ValorTotal ?? 0m),
            [.. items.Select((x, i) => new RenglonPreparadoDto(
                x.Comparendo.Id, i + 1, x.Comparendo.Numero, x.Comparendo.Placa, x.Comparendo.FechaImposicion, x.Comparendo.CodigoInfraccion, x.Comparendo.ValorTotal,
                [.. x.Argumentos.Select(a => new ArgumentoDto(a.Letra, nombres.GetValueOrDefault(a.Letra) ?? a.Letra.ToString(), a.Razon))]))],
            bloqueos, advertencias);
        return new Grupo(carta, items, canal, config);
    }

    private static string Clave(string propietario, Guid organismo, IEnumerable<Candidato> items) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{propietario}|{organismo}|{string.Join(',', items.Select(x => x.Comparendo.Id).Order())}")))[..24];
}
