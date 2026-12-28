using System.Security.Cryptography;
using System.Text;
using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Configuracion;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Plazos;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;

internal sealed record CandidatoCarta(Comparendo Comparendo, RepresentanteLegal? Representante, IReadOnlyList<ArgumentoAplicable> Argumentos, bool ConDescuento);

/// <param name="Titular">El nombre con que se registró su NIT entre los vigilados.</param>
/// <param name="NombreEmpresa">El de la empresa, solo si el propietario es ella misma.</param>
internal sealed record DatosPropietario(string Documento, string? Titular, string? NombreEmpresa, TipoFlota? Flota);

/// <summary>Una carta preparada, con lo que hace falta para crearla.</summary>
/// <param name="Flota">La del propietario. Vacío = no se sabe: la carta no afirma quién tiene los vehículos.</param>
/// <param name="TextoVersionId">El texto aprobado con que se armó. Vacío solo con el bloqueo <c>SIN_TEXTO_APROBADO</c>.</param>
internal sealed record GrupoCarta(
    CartaPreparadaDto Carta, IReadOnlyList<CandidatoCarta> Items, CanalOrganismo Canal, ConfiguracionEmpresa Config, TipoFlota? Flota, Guid? TextoVersionId, IReadOnlyList<AnexoDto> Anexos)
{
    public RepresentanteLegal? Representante => Items[0].Representante;

    /// <summary>Con valor = es uno de los tres escritos a mano, y su texto sale de las plantillas (<see cref="EscritosAMano"/>).</summary>
    public PreparacionDp? Escrito { get; init; }
}

/// <summary>Lo que se sabe hoy de un comparendo frente a una carta. <see cref="Motivo"/> vacío = puede ir.</summary>
internal sealed record SituacionComparendo(Comparendo Comparendo, string? Propietario, RepresentanteLegal? Representante, IReadOnlyList<ArgumentoAplicable> Argumentos, FueraDto? Motivo);

/// <summary>
/// DP 2.0 (épica #15228): qué cartas saldrían con unos comparendos y quién queda fuera. Una carta es de UN propietario ante UN organismo,
/// con 1 a 250 comparendos. No guarda nada ni reserva radicado.
/// </summary>
/// <remarks>
/// El número de consultas es fijo: no crece con los comparendos, los propietarios, los organismos ni las cartas.
/// </remarks>
public sealed class PreparadorCartas(
    ComparendosDb db, Capacidades capacidades, ResolutorRepresentante resolutor, CanalesDp canales, IArgumentosDp argumentos, ITextosDp textos, RegistroArchivos archivos,
    CalendarioService calendario, ServicioDp servicio, EscritosAMano escritos, IConfiguration configuration, Reloj reloj)
{
    /// <summary>
    /// A dónde pide la carta que contesten, que es el mismo «responder a» del correo con que sale (<see cref="RemitenteDp.CorreoDeRespuesta"/>):
    /// el de la empresa o, si no tiene, el buzón que lee FLIT. El del representante, solo si ese buzón se apagó en la configuración.
    /// </summary>
    internal string? CorreoDeRespuesta(ConfiguracionEmpresa config, RepresentanteLegal? rl) => RemitenteDp.CorreoDeRespuesta(config.CorreoRespuesta, configuration) ?? rl?.Correo;

    public const string PrefijoCarta = "DP";
    public const string PrefijoInsistencia = "IDP";
    public const string RadicadoVistaPrevia = "DP-XXXXXXXXXXXX-XXX";
    public const int MaximoSeleccion = 1000;

    /// <summary>Los documentos del representante que acompañan una carta con argumentos, como en las tipologías de siempre.</summary>
    internal static readonly string[] Adjuntos = ["Cedula", "CertificadoRepresentacion", "EscrituraPoder"];

    public async Task<PreparacionCartasDto> PrepararAsync(Guid tenantId, PedidoPreparar pedido, CancellationToken ct)
    {
        var (grupos, fuera) = await AgruparAsync(tenantId, pedido, ct).ConfigureAwait(false);
        return new PreparacionCartasDto([.. grupos.Select(g => g.Carta)], fuera);
    }

    /// <summary>Lo que necesita el compositor para una de las cartas preparadas, con el radicado enmascarado.</summary>
    public async Task<SolicitudCarta> VistaPreviaAsync(Guid tenantId, PedidoVistaPrevia pedido, CancellationToken ct) =>
        await VistaPreviaAsync(tenantId, await GrupoAsync(tenantId, pedido, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    /// <summary>Una de las cartas preparadas, tal como está hoy.</summary>
    internal async Task<GrupoCarta> GrupoAsync(Guid tenantId, PedidoVistaPrevia pedido, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        var (grupos, _) = await AgruparAsync(tenantId, new PedidoPreparar(pedido.ComparendoIds, pedido.TipologiaId), ct).ConfigureAwait(false);
        return grupos.FirstOrDefault(x => x.Carta.Clave == pedido.Clave)
            ?? throw ReglaException.Conflicto("CARTA_CAMBIO", "Los comparendos de esta carta cambiaron. Vuelve a armarla para ver cómo queda.");
    }

    internal async Task<SolicitudCarta> VistaPreviaAsync(Guid tenantId, GrupoCarta g, CancellationToken ct)
    {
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

    internal async Task<SolicitudCarta> SolicitudAsync(Guid tenantId, string radicado, PeticionarioCongelado p, DatosDocumentoCarta d, IReadOnlyList<AnexoDto> anexos, CancellationToken ct)
    {
        var firma = p.FirmaArchivoId is { } f ? (await archivos.LeerAsync(f, ct).ConfigureAwait(false))?.Contenido : null;
        return new SolicitudCarta(
            tenantId, radicado, d.Fecha,
            new PeticionarioCarta(p.Nombre, p.Documento, p.RepresentanteNombre, p.RepresentanteDocumento, p.RepresentanteCargo, p.CorreoRespuesta, p.Direccion, p.Ciudad, firma),
            d.Destinatario, d.Renglones, d.Flota, [.. anexos.Select(a => a.Nombre)]);
    }

    /// <summary>Todo lo que afirma la carta, para guardarlo con ella.</summary>
    internal (PeticionarioCongelado Peticionario, DatosDocumentoCarta Datos) Congelar(GrupoCarta g, DateOnly fecha)
    {
        var rl = g.Representante;
        var peticionario = new PeticionarioCongelado(
            g.Carta.PropietarioNombre ?? string.Empty,
            EsNit(g.Items[0].Comparendo) ? Nit.ConDigito(g.Carta.PropietarioDocumento) ?? g.Carta.PropietarioDocumento : g.Carta.PropietarioDocumento,
            rl?.Nombres, rl?.NumeroDocumento, rl?.Cargo, CorreoDeRespuesta(g.Config, rl) ?? string.Empty, rl?.DireccionNotificacion, rl?.CiudadNotificacion, rl?.FirmaArchivoId);
        var datos = new DatosDocumentoCarta(
            fecha, new DestinatarioCarta(g.Canal.Nombre, g.Canal.Organismo.Municipio, g.Canal.Direccion, g.Canal.CorreoEnLaCarta), g.Flota,
            [.. g.Items.Select((x, i) => Renglon(x.Comparendo, i + 1, x.Comparendo.ValorTotal, [.. x.Argumentos.Select(a => a.Letra)]))]);
        return (peticionario, datos);
    }

    internal static RenglonCarta Renglon(Comparendo c, int orden, decimal? valor, IReadOnlyList<LetraArgumento> letras) => new(
        c.Id, orden, c.Numero, c.Placa, c.FechaImposicion, c.CodigoInfraccion, valor, c.FechaNotificacion is not null, AcuerdoPago.Consta(c.EstadoCarteraCodigo, c.EstadoCartera, c.EstadoFuente), letras);

    /// <summary>
    /// Lo que se sabe de cada propietario además de sus comparendos. El nombre y el tipo de flota de la empresa solo valen para su propio
    /// NIT: con el de otro, la carta uniría el nombre de la gestora con un NIT ajeno.
    /// </summary>
    internal static async Task<Dictionary<string, DatosPropietario>> PropietariosAsync(ComparendosDb db, Guid tenantId, IReadOnlyList<string> propietarios, ConfiguracionEmpresa config, CancellationToken ct)
    {
        var vigilados = (await db.IdentificacionesMonitoreadas.AsNoTracking()
                .Where(n => n.TenantId == tenantId && n.Activo && n.TipoDocumento == TipoDocumento.NIT && propietarios.Contains(n.NumeroBase))
                .Select(n => new { n.NumeroBase, n.NombreTitular, n.TipoFlota }).ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(n => n.NumeroBase).ToDictionary(g => g.Key, g => g.First());
        var propio = PropietarioCarta.Documento(TipoDocumento.NIT, config.EmpresaNit, null);
        return propietarios.ToDictionary(p => p, p =>
        {
            var suyo = vigilados.GetValueOrDefault(p);
            return new DatosPropietario(p, suyo?.NombreTitular, p == propio ? config.EmpresaNombre : null, suyo?.TipoFlota ?? (p == propio ? config.TipoFlota : null));
        });
    }

    internal static bool EsNit(Comparendo c) => Domain.Dp.PropietarioJuridico.Es(c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor ?? c.NitConsultado, c.NitConsultado);

    internal async Task<(IReadOnlyList<GrupoCarta> Grupos, IReadOnlyList<FueraDto> Fuera)> AgruparAsync(Guid tenantId, PedidoPreparar pedido, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pedido);
        var ids = (pedido.ComparendoIds ?? []).Distinct().ToList();
        if (ids.Count is 0 or > MaximoSeleccion)
            throw new ReglaException("SELECCION_INVALIDA", $"Selecciona entre 1 y {MaximoSeleccion} comparendos.");
        var comparendos = await db.Comparendos.AsNoTracking().Where(c => c.TenantId == tenantId && ids.Contains(c.Id)).ToListAsync(ct).ConfigureAwait(false);
        if (comparendos.Count != ids.Count)
            throw ReglaException.NoEncontrado("Uno de los comparendos");
        var motor = await calendario.MotorAsync(ct).ConfigureAwait(false);
        bool ConDescuento(Comparendo c) => motor.Evaluar(Plazos.Fechas(c), reloj.Hoy).DescuentoVigente != Descuento.Ninguno;
        if (pedido.TipologiaId is { } tipologia)
            return await escritos.AgruparAsync(comparendos, tipologia, ConDescuento(comparendos[0]), ct).ConfigureAwait(false);

        var config = await capacidades.DeAsync(tenantId, ct).ConfigureAwait(false);
        var texto = await textos.VigenteAsync(tenantId, ct).ConfigureAwait(false);
        var conDp = (await db.DerechosPeticion.AsNoTracking().Where(d => d.TenantId == tenantId && ids.Contains(d.ComparendoId)).Select(d => d.ComparendoId).ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
        var nombres = texto?.Contenido.Argumentos.ToDictionary(a => a.Letra, a => a.Corto) ?? [];
        var situaciones = await EvaluarAsync(tenantId, comparendos, conDp, config, ct).ConfigureAwait(false);
        var fuera = situaciones.Where(x => x.Motivo is not null).Select(x => x.Motivo!).ToList();
        var candidatos = situaciones.Where(x => x.Motivo is null).Select(x => (Propietario: x.Propietario!, Carta: new CandidatoCarta(x.Comparendo, x.Representante, x.Argumentos, ConDescuento(x.Comparendo)))).ToList();

        var porOrganismo = await canales.DeAsync([.. candidatos.Select(x => x.Carta.Comparendo.OrganismoTransitoId!.Value).Distinct()], ct).ConfigureAwait(false);
        var propietarios = await PropietariosAsync(db, tenantId, [.. candidatos.Select(x => x.Propietario).Distinct()], config, ct).ConfigureAwait(false);
        var pesos = await PesosAsync(db, tenantId, candidatos.Select(x => x.Carta.Representante), ct).ConfigureAwait(false);
        var grupos = new List<GrupoCarta>();
        foreach (var g in candidatos.GroupBy(x => (x.Propietario, Organismo: x.Carta.Comparendo.OrganismoTransitoId!.Value), x => x.Carta)
                     .OrderBy(g => porOrganismo[g.Key.Organismo].Organismo.Nombre, StringComparer.Ordinal).ThenBy(g => g.Key.Propietario, StringComparer.Ordinal))
        {
            var partes = g.Chunk(EnvioCartaDp.MaxComparendos).ToList();
            for (var i = 0; i < partes.Count; i++)
                grupos.Add(Armar(propietarios[g.Key.Propietario], partes[i], i + 1, partes.Count, porOrganismo[g.Key.Organismo], config, texto?.VersionId, nombres, pesos));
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
        var suyos = await db.DerechosPeticion.AsNoTracking().Where(d => d.TenantId == carta.TenantId && d.CartaId == carta.Id)
            .Select(d => new { d.ComparendoId, d.Argumentos }).ToDictionaryAsync(d => d.ComparendoId, d => d.Argumentos, ct).ConfigureAwait(false);
        var ids = suyos.Keys.ToList();
        var comparendos = await db.Comparendos.AsNoTracking().Where(c => c.TenantId == carta.TenantId && ids.Contains(c.Id)).ToListAsync(ct).ConfigureAwait(false);
        // Un escrito a mano no lleva argumentos: solo se mira si el comparendo lo sigue admitiendo.
        if (carta.TipologiaId is { } tipologia)
        {
            var c = comparendos[0];
            return (await escritos.YaNoAplicaAsync(c, tipologia, ct).ConfigureAwait(false) ?? Cambio(c, PropietarioCarta.Documento(c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor, c.NitConsultado))) is { } motivo ? [motivo] : [];
        }

        var config = await capacidades.DeAsync(carta.TenantId, ct).ConfigureAwait(false);
        var situaciones = await EvaluarAsync(carta.TenantId, comparendos, [], config, ct).ConfigureAwait(false);
        return [.. situaciones.Select(x => x.Motivo ?? Cambio(x.Comparendo, x.Propietario)
            ?? (suyos[x.Comparendo.Id].Except(x.Argumentos.Select(a => a.Letra.ToString())).ToList() is { Count: > 0 } perdidos
                ? Fuera(x.Comparendo, "ARGUMENTO_NO_APLICA", $"Ya no aplica el argumento {string.Join(", ", perdidos)}.")
                : null)).OfType<FueraDto>()];

        FueraDto? Cambio(Comparendo c, string? propietario) =>
            c.OrganismoTransitoId != carta.OrganismoTransitoId ? Fuera(c, "CAMBIO_ORGANISMO", "Ahora es de otro organismo de tránsito.")
            : propietario != carta.PropietarioDocumento ? Fuera(c, "CAMBIO_PROPIETARIO", "Ahora es de otro propietario.")
            : null;
    }

    /// <summary>Si cada comparendo puede ir en una carta y, si no, por qué. En el orden en que van en la tabla de la carta.</summary>
    private async Task<IReadOnlyList<SituacionComparendo>> EvaluarAsync(Guid tenantId, List<Comparendo> comparendos, HashSet<Guid> conDp, ConfiguracionEmpresa config, CancellationToken ct)
    {
        var letras = await argumentos.DeAsync(tenantId, comparendos, reloj.Hoy, ct).ConfigureAwait(false);
        var propietarios = await resolutor.PropietariosAsync(tenantId, config.EmpresaNit, ParaFirmar.DerechoPeticion, ct).ConfigureAwait(false);
        var situaciones = new List<SituacionComparendo>();
        foreach (var c in comparendos.OrderBy(c => c.FechaImposicion).ThenBy(c => c.NumeroNormalizado, StringComparer.Ordinal))
        {
            var dueno = propietarios.De(c);
            var propietario = PropietarioCarta.Documento(c.TipoDocumentoInfractor, c.NumeroDocumentoInfractor, c.NitConsultado);
            var motivo =
                !c.Activo ? Fuera(c, "COMPARENDO_INACTIVO", "El comparendo está inactivo.")
                : c.Pagado ? Fuera(c, "COMPARENDO_PAGADO", "El comparendo está marcado como pagado.")
                : conDp.Contains(c.Id) ? Fuera(c, "YA_TIENE_DP", "Ya tiene un derecho de petición: solo admite uno.")
                : c.OrganismoTransitoId is null ? Fuera(c, "OT_SIN_MAPEAR", "No tiene organismo de tránsito identificado.")
                : propietario is null || !dueno.EsDeLaEmpresa ? Fuera(c, "PROPIETARIO_AJENO", "El propietario según la fuente no es la empresa ni uno de sus NITs vigilados.")
                : letras[c.Id].Count == 0 ? Fuera(c, "SIN_ARGUMENTOS", "Hoy no aplica ninguno de los argumentos.")
                : null;
            situaciones.Add(new SituacionComparendo(c, propietario, dueno.Representante, letras[c.Id], motivo));
        }

        return situaciones;
    }

    private static FueraDto Fuera(Comparendo c, string codigo, string motivo) => new(c.Id, c.Numero, c.Placa, codigo, motivo);

    /// <summary>Lo que pesa cada anexo de esos representantes. El que no aparece ya no está guardado.</summary>
    internal static async Task<Dictionary<Guid, long>> PesosAsync(ComparendosDb db, Guid tenantId, IEnumerable<RepresentanteLegal?> representantes, CancellationToken ct)
    {
        var ids = representantes.SelectMany(r => new[] { r?.CedulaArchivoId, r?.CertificadoArchivoId, r?.EscrituraArchivoId }).OfType<Guid>().Distinct().ToList();
        return ids.Count == 0 ? [] : await db.Archivos.AsNoTracking().Where(a => a.TenantId == tenantId && ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.TamanoBytes, ct).ConfigureAwait(false);
    }

    private GrupoCarta Armar(
        DatosPropietario propietario, CandidatoCarta[] items, int parte, int partes, CanalOrganismo canal, ConfiguracionEmpresa config, Guid? texto, Dictionary<LetraArgumento, string> nombres, Dictionary<Guid, long> pesos)
    {
        var rl = items[0].Representante;
        var (anexos, advertencias) = servicio.AnexosDe(rl, Adjuntos, pesos.ContainsKey);
        var bloqueos = new List<Bloqueo>();
        void Si(bool condicion, string codigo, string mensaje)
        {
            if (condicion)
                bloqueos.Add(new Bloqueo(codigo, mensaje));
        }

        Si(!config.HasRightPetitionModule, "CAPACIDAD_DP_INACTIVA", "Tu empresa no tiene habilitados los derechos de petición.");
        Si(texto is null, "SIN_TEXTO_APROBADO", "No hay un texto aprobado para los derechos de petición.");
        Si(rl is null && config.RequiereRepresentanteLegal, "SIN_REPRESENTANTE_LEGAL", "No hay un representante legal activo del propietario con permiso para firmar derechos de petición.");
        Si((rl is not null || !config.RequiereRepresentanteLegal) && string.IsNullOrWhiteSpace(CorreoDeRespuesta(config, rl)), "SIN_CORREO_RESPUESTA", "No hay un correo para recibir la respuesta del organismo: configura el de la empresa o el del representante legal.");
        bloqueos.AddRange(DelCorreo(canal, anexos.Sum(a => pesos[a.ArchivoId])));
        return Componer(propietario, items, parte, partes, canal, config, [.. anexos.Select(a => new AnexoDto(ServicioDp.EtiquetaAnexo(a.Nombre), a.ArchivoId))], nombres, bloqueos, advertencias) with { TextoVersionId = texto };
    }

    /// <summary>Lo que impide mandarla por correo. Por portal no aplica nada de esto.</summary>
    internal static IEnumerable<Bloqueo> DelCorreo(CanalOrganismo canal, long pesoAnexos, string que = "Los anexos del representante")
    {
        if (canal.Canal != CanalRadicacionDp.Correo)
            yield break;
        if (canal.Destino.Count == 0)
            yield return new Bloqueo("OT_SIN_CORREO", "El organismo de tránsito no tiene correo de radicación.");
        if (pesoAnexos > EnvioCartas.TopeCorreoBytes)
            yield return new Bloqueo("ANEXOS_MUY_PESADOS", $"{que} pesan más de {EnvioCartas.TopeCorreoBytes / 1_000_000} MB y no caben en un correo: carga unos más livianos.");
    }

    /// <summary>Lo que no se sabe de cómo recibe el organismo. No impide enviar.</summary>
    internal static IEnumerable<string> DelCanal(CanalOrganismo canal)
    {
        if (canal is { SoloJudicial: true, Canal: CanalRadicacionDp.Correo })
            yield return "De este organismo solo tenemos el correo de notificaciones judiciales: puede que ahí no reciba peticiones.";
        else if (!canal.Comprobado)
            yield return "Nadie ha comprobado por dónde recibe peticiones este organismo.";
    }

    internal static GrupoCarta Componer(
        DatosPropietario propietario, CandidatoCarta[] items, int parte, int partes, CanalOrganismo canal, ConfiguracionEmpresa config, IReadOnlyList<AnexoDto> anexos, Dictionary<LetraArgumento, string> nombres,
        IReadOnlyList<Bloqueo> bloqueos, IReadOnlyList<string> advertencias)
    {
        // Primero el titular registrado, como en las plantillas (HU #13883): el SIMIT corta los nombres largos.
        string?[] posibles = [propietario.Titular, .. items.Select(x => x.Comparendo.NombreInfractor), propietario.NombreEmpresa];
        var nombre = posibles.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
        if (nombre is null)
            bloqueos = [.. bloqueos, new Bloqueo("SIN_NOMBRE_PROPIETARIO", $"No sabemos el nombre del propietario con NIT {Nit.ConDigito(propietario.Documento) ?? propietario.Documento}: agrégalo en los NITs vigilados.")];
        advertencias = [.. advertencias, .. DelCanal(canal)];
        var conDescuento = items.Count(x => x.ConDescuento);
        if (conDescuento > 0)
            advertencias = [.. advertencias, conDescuento == 1 ? "1 comparendo todavía tiene descuento por pago." : $"{conDescuento} comparendos todavía tienen descuento por pago."];
        var sinValor = items.Count(x => x.Comparendo.ValorTotal is null);
        if (sinValor > 0)
            advertencias = [.. advertencias, sinValor == 1 ? "1 comparendo no trae valor: el total no lo incluye." : $"{sinValor} comparendos no traen valor: el total no los incluye."];
        var carta = new CartaPreparadaDto(
            Clave(propietario.Documento, canal.Organismo.Id, items), propietario.Documento, nombre,
            canal.Organismo.Id, canal.Organismo.Nombre, parte, partes, canal.Canal.ToString(), canal.Comprobado, canal.EnlacePortal, canal.Instrucciones, canal.Destino, canal.Copia,
            items[0].Representante?.Nombres, [.. anexos.Select(a => a.Nombre)], items.Length, items.Sum(x => x.Comparendo.ValorTotal ?? 0m),
            [.. items.Select((x, i) => new RenglonPreparadoDto(
                x.Comparendo.Id, i + 1, x.Comparendo.Numero, x.Comparendo.Placa, x.Comparendo.FechaImposicion, x.Comparendo.CodigoInfraccion, x.Comparendo.ValorTotal,
                [.. x.Argumentos.Select(a => new ArgumentoDto(a.Letra, nombres.GetValueOrDefault(a.Letra) ?? a.Letra.ToString(), a.Razon))]))],
            bloqueos, advertencias);
        return new GrupoCarta(carta, items, canal, config, propietario.Flota, null, anexos);
    }

    /// <summary>Cambia si cambian los comparendos o los argumentos de alguno: quien aprobó una carta no envía otra.</summary>
    private static string Clave(string propietario, Guid organismo, IEnumerable<CandidatoCarta> items) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{propietario}|{organismo}|{string.Join(',', items.OrderBy(x => x.Comparendo.Id).Select(x => $"{x.Comparendo.Id}:{string.Concat(x.Argumentos.Select(a => a.Letra).Order())}"))}")))[..24];
}
