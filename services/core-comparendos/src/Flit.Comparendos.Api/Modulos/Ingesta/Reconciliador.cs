using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Catalogos;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Plazos;
using Flit.Comparendos.Domain.Textos;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Ingesta;

/// <summary>La clave monitoreada de una empresa que se está reconciliando (un NIT con sus variantes, o una placa).</summary>
/// <param name="Documento">Identificación consultada (sin DV), para <c>nit_consultado</c>; null en los canales por placa.</param>
public sealed record ClaveEmpresa(Guid TenantId, CanalIngesta Canal, Guid? IdentificacionId, Guid? PlacaId, string? MunicipioCodigo, string Etiqueta, string? Documento = null, Guid? RevisionProveedor = null);

/// <summary>Contadores de una clave para el log de migración.</summary>
public sealed class Contadores
{
    public int Obtenidas { get; set; }
    public int Nuevas { get; set; }
    public int Actualizadas { get; set; }
    public int SinCambios { get; set; }
    public int DuplicadasOtraFuente { get; set; }
    public int Inactivadas { get; set; }
    public int Reactivadas { get; set; }
    public int DpFavorableAutomatico { get; set; }
    public bool ConsultaDeReferenciaProveedor { get; set; }
    public CoberturaCambioProveedor? CoberturaProveedor { get; set; }
    public bool DesaparicionMasivaPendiente { get; set; }
    public Guid[]? ComparendosEnRevisionPorAusencia { get; set; }
    /// <summary>
    /// HU #15219: faltan 5 o más de una clave municipal y nada prueba que la fuente los siga reportando, aunque esta consulta no
    /// pueda retenerlos (aplica una revisión aceptada, o es la de referencia de un proveedor). El registro queda sospechoso.
    /// </summary>
    public bool FaltanMuchosSinPrueba { get; set; }
    /// <summary>Si la consulta aplica una revisión aceptada: los únicos comparendos que puede marcar ausentes.</summary>
    public IReadOnlySet<Guid>? AusenciasAutorizadas { get; set; }
}

/// <summary>
/// Aplica a una empresa lo que una fuente devolvió para una de sus claves (§6.4.3). Reglas: la fuente sobrescribe todos
/// sus campos y cada cambio queda registrado [Excel C2]; solo se marcan ausentes los comparendos si la consulta fue
/// exitosa [Excel C3], y en las fuentes municipales solo tras dos consultas programadas seguidas sin ellos (HU #15219);
/// un comparendo se inactiva cuando no está en ninguna de sus fuentes y se reactiva si vuelve,
/// salvo que lo haya inactivado un operador [Excel C4 propuesta]; si tenía un DP enviado, el DP queda favorable
/// por confirmar y vuelve a esperar respuesta si reaparece (Frente 2, antes [Excel C14]).
/// </summary>
public sealed class Reconciliador(ComparendosDb db, Timeline timeline, MapeadorOt mapeador, Capacidades capacidades, Reloj reloj, Microsoft.Extensions.Configuration.IConfiguration configuration)
{
    private const int UmbralDesaparicionMasiva = 5;

    /// <summary>HU #15219: consultas programadas, completas y seguidas sin el comparendo que exige una fuente municipal.</summary>
    private const int AusenciasMunicipales = 2;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Prioridad para elegir la fuente principal cuando la actual deja de traerlo (S-51).</summary>
    private static readonly CanalIngesta[] Prioridad = [CanalIngesta.SimitNit, CanalIngesta.SimitPlaca, CanalIngesta.MunicipalNit, CanalIngesta.MunicipalPlaca];

    /// <param name="disparo">HU #15219: en las fuentes municipales solo los ciclos programados suman ausencias.</param>
    /// <param name="resolucionesFuente">
    /// Frente 7: las resoluciones de la consulta de resoluciones de esta identificación (solo canal SIMIT por NIT y empresas
    /// con la consulta encendida); null si no se consultaron. Se guardan en la misma transacción que los comparendos.
    /// </param>
    public async Task<Contadores> AplicarAsync(ClaveEmpresa clave, Guid cicloId, IReadOnlyList<ItemFuente> items, bool reconciliar, Disparo disparo, MotorDePlazos motor, CancellationToken ct,
        IReadOnlyList<ResolucionFuente>? resolucionesFuente = null, bool coberturaAcreditada = false)
    {
        ArgumentNullException.ThrowIfNull(clave);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(motor);
        var contadores = new Contadores();
        var config = await capacidades.DeAsync(clave.TenantId, ct).ConfigureAwait(false);
        var hoy = reloj.Hoy;

        // Ítems fusionados por número normalizado: gana el más completo (S-50).
        var porNumero = new Dictionary<string, ItemFuente>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (NumeroComparendo.Normalizar(item.Numero) is not { } n)
                continue;
            if (!porNumero.TryGetValue(n, out var previo) || item.CamposConValor > previo.CamposConValor)
                porNumero[n] = item;
        }

        contadores.Obtenidas = porNumero.Count;
        var numeros = porNumero.Keys.ToList();
        var existentes = await db.Comparendos.Include(c => c.Contraventor)
            .Where(c => c.TenantId == clave.TenantId && numeros.Contains(c.NumeroNormalizado))
            .ToDictionaryAsync(c => c.NumeroNormalizado, ct).ConfigureAwait(false);
        var fotos = await FotosDeLaClave(clave).ToListAsync(ct).ConfigureAwait(false);
        if (reconciliar && clave.RevisionProveedor is { } revision)
        {
            if (coberturaAcreditada)
                contadores.CoberturaProveedor = CoberturaCambioProveedor.Acreditada;
            else
            {
                var anteriores = fotos.Where(f => f.Presente && f.RevisionProveedor != revision).ToList();
                if (anteriores.Count == 0)
                    contadores.CoberturaProveedor = CoberturaCambioProveedor.SoloRevisionActual;
                else
                {
                    var vistos = existentes.Values.Select(c => c.Id).ToHashSet();
                    contadores.ConsultaDeReferenciaProveedor = await TieneCoincidenciaAcreditableAsync(clave, anteriores, vistos, ct).ConfigureAwait(false);
                    contadores.CoberturaProveedor = contadores.ConsultaDeReferenciaProveedor
                        ? CoberturaCambioProveedor.Acreditada : CoberturaCambioProveedor.Pendiente;
                }
            }
        }

        var puedeMarcarAusencias = reconciliar && !contadores.ConsultaDeReferenciaProveedor
            && contadores.CoberturaProveedor != CoberturaCambioProveedor.Pendiente;
        var yaExistentes = existentes.Values.Select(c => c.Id).ToHashSet();
        if (puedeMarcarAusencias)
        {
            if (EsMunicipal(clave.Canal) && disparo == Disparo.Programado)
            {
                foreach (var foto in fotos.Where(f => f.Presente && !yaExistentes.Contains(f.ComparendoId) && f.AusenciasConsecutivas < AusenciasMunicipales))
                    foto.AusenciasConsecutivas++;
            }

            await EvaluarDesaparicionMasivaAsync(clave, fotos, yaExistentes, contadores, ct).ConfigureAwait(false);
        }
        else if (EsMunicipal(clave.Canal))
        {
            contadores.FaltanMuchosSinPrueba = await FaltanMuchosSinPruebaAsync(clave, fotos, yaExistentes, ct).ConfigureAwait(false);
        }

        await BloquearDpsAsync(existentes.Values, fotos, puedeMarcarAusencias && !contadores.DesaparicionMasivaPendiente, contadores, ct).ConfigureAwait(false);
        foreach (var (numero, item) in porNumero)
        {
            if (existentes.TryGetValue(numero, out var c))
                await ActualizarAsync(c, clave, cicloId, item, fotos.FirstOrDefault(f => f.ComparendoId == c.Id), reconciliar, motor, contadores, ct).ConfigureAwait(false);
            else
                existentes[numero] = await CrearAsync(clave, cicloId, numero, item, config, motor, contadores, ct).ConfigureAwait(false);
        }

        // HU #14757: las resoluciones que trae la fuente, en la misma transacción que los comparendos.
        await Resoluciones.RegistrarAsync(db, clave, cicloId, reloj.Ahora, porNumero, existentes, ct).ConfigureAwait(false);
        var vinculadas = resolucionesFuente is { Count: > 0 }
            ? await Resoluciones.RegistrarDeFuenteAsync(db, clave, cicloId, reloj.Ahora, resolucionesFuente, existentes, ct).ConfigureAwait(false)
            : [];

        // Frente 7: lista y etapa en SIMIT de todo lo que trajo este ciclo, cambie o no su foto (así se calculan también los ya existentes).
        await AplicarEtapasAsync(clave, porNumero, existentes, vinculadas, ct).ConfigureAwait(false);

        if (puedeMarcarAusencias && !contadores.DesaparicionMasivaPendiente)
        {
            await MarcarAusentesAsync(clave, fotos, numeros.ToHashSet(StringComparer.Ordinal), hoy, motor, contadores, ct).ConfigureAwait(false);
            // Los ausentes que no estaban en la revisión aceptada abren otra: esta consulta no acredita que ya no estén.
            contadores.DesaparicionMasivaPendiente = contadores.ComparendosEnRevisionPorAusencia is not null;
        }

        contadores.DesaparicionMasivaPendiente |= contadores.FaltanMuchosSinPrueba;
        return contadores;
    }

    /// <summary>
    /// Frente 7 (contrato §2.1): guarda la lista de origen y calcula la etapa en SIMIT. Al pasar a multa queda «Resolución
    /// sancionatoria {número}» en la línea de tiempo, con la fecha de la fuente (el cobro coactivo lo registra la
    /// detección del coactivo). Solo escribe cuando algo cambia.
    /// </summary>
    private async Task AplicarEtapasAsync(ClaveEmpresa clave, Dictionary<string, ItemFuente> items, Dictionary<string, Comparendo> comparendos,
        IReadOnlyList<ResolucionVinculada> vinculadas, CancellationToken ct)
    {
        var estados = EtapaSimitCalculo.EstadosConfigurados(configuration);
        var objetivos = comparendos.Where(kv => items.ContainsKey(kv.Key)).Select(kv => kv.Value).Concat(vinculadas.Select(v => v.Comparendo))
            .GroupBy(c => c.Id).Select(g => g.First()).ToList();
        if (objetivos.Count == 0)
            return;

        // Resolución confirmada de cada comparendo: las ya guardadas (ciclos anteriores), la que trae este ítem y la de la consulta de resoluciones.
        var ids = objetivos.Select(c => c.Id).ToList();
        var guardadas = await db.Resoluciones.AsNoTracking().Where(r => r.TenantId == clave.TenantId && r.ComparendoId != null && ids.Contains(r.ComparendoId.Value))
            .OrderBy(r => r.FechaResolucion == null).ThenByDescending(r => r.FechaResolucion).ThenBy(r => r.Numero)
            .Select(r => new { Id = r.ComparendoId!.Value, r.Numero, r.FechaResolucion }).ToListAsync(ct).ConfigureAwait(false);
        var evidencia = new Dictionary<Guid, (string Numero, DateOnly? Fecha)>();
        // La más reciente (las sin fecha al final), la misma que muestran la bandeja, el detalle y el reporte.
        foreach (var r in guardadas)
            evidencia.TryAdd(r.Id, (r.Numero, r.FechaResolucion));
        // «Resolución sancionatoria {número}» ya registrada: no se repite aunque cambie la etapa (de coactivo a multa y al revés).
        var yaRegistradas = (await db.Timeline.AsNoTracking().Where(t => t.TenantId == clave.TenantId && t.Tipo == TipoEventoTimeline.ResolucionSancionatoria && ids.Contains(t.ComparendoId))
            .Select(t => new { t.ComparendoId, t.Descripcion }).ToListAsync(ct).ConfigureAwait(false)).Select(t => (t.ComparendoId, t.Descripcion)).ToHashSet();
        foreach (var (numero, item) in items)
        {
            if (!string.IsNullOrWhiteSpace(item.NumeroResolucion) && comparendos.TryGetValue(numero, out var c))
                evidencia[c.Id] = (item.NumeroResolucion.Trim(), item.FechaResolucion ?? (evidencia.TryGetValue(c.Id, out var previa) ? previa.Fecha : null));
        }

        foreach (var v in vinculadas)
            evidencia[v.Comparendo.Id] = (v.Numero, v.Fecha);

        var ahora = reloj.Ahora;
        var simit = clave.Canal is CanalIngesta.SimitNit or CanalIngesta.SimitPlaca;
        foreach (var c in objetivos)
        {
            if (simit && c.FuentePrincipal == clave.Canal && items.TryGetValue(c.NumeroNormalizado, out var item))
                c.ListaSimit = EtapaSimitCalculo.Combinar(c.ListaSimit, EtapaSimitCalculo.Lista(item.ListaOrigen));

            var tiene = evidencia.TryGetValue(c.Id, out var prueba);
            var nueva = EtapaSimitCalculo.Calcular(c, tiene, estados);
            if (nueva != c.EtapaSimit)
            {
                // El primer cálculo (de «sin etapa» a una) no es un cambio de estado: el reporte por correo toma esta fecha como tal.
                if (c.EtapaSimit is not null)
                    c.EtapaSimitCambiadaEn = ahora;
                c.EtapaSimit = nueva;
            }

            // Con resolución en multa o en coactivo queda «Resolución sancionatoria {número}» una sola vez por número.
            if (nueva is EtapaSimit.Multa or EtapaSimit.CobroCoactivo && (tiene || nueva == EtapaSimit.Multa))
            {
                var descripcion = tiene ? $"Resolución sancionatoria {prueba.Numero}" : "Resolución sancionatoria";
                if (yaRegistradas.Add((c.Id, descripcion)))
                {
                    timeline.Agregar(c, TipoEventoTimeline.ResolucionSancionatoria, descripcion, Actor.Sistema,
                        new { numero = tiene ? prueba.Numero : null, fecha = prueba.Fecha, lista = c.ListaSimit?.ToString() }, ocurridoEn: DeLaFuente(tiene ? prueba.Fecha : null));
                }
            }
        }
    }

    private static string DescribirCoactivo(Comparendo c) =>
        string.IsNullOrWhiteSpace(c.NumeroCoactivo) || c.NumeroCoactivo.Trim().TrimStart('0').Length == 0 ? "Cobro coactivo" : $"Cobro coactivo {c.NumeroCoactivo.Trim()}";

    /// <summary>La fecha de la fuente como momento del evento (a mediodía de Colombia, para que ninguna zona la corra de día).</summary>
    private static DateTimeOffset? DeLaFuente(DateOnly? fecha) => fecha is { } d ? new DateTimeOffset(d.Year, d.Month, d.Day, 12, 0, 0, TimeSpan.FromHours(-5)).ToUniversalTime() : null;

    /// <summary>Las observaciones de una revisión pendiente no pueden acreditar a otro proveedor.</summary>
    private async Task<bool> TieneCoincidenciaAcreditableAsync(ClaveEmpresa clave, IEnumerable<ComparendoFuente> anteriores, HashSet<Guid> vistos, CancellationToken ct)
    {
        var revisionesVistas = anteriores.Where(f => vistos.Contains(f.ComparendoId)).Select(f => f.RevisionProveedor).Distinct().ToArray();
        if (revisionesVistas.Contains(null))
            return true;

        return revisionesVistas.Length > 0 && await db.LogMigracion.AnyAsync(l =>
            l.TenantId == clave.TenantId && l.Canal == clave.Canal && l.IdentificacionMonitoreadaId == clave.IdentificacionId
            && l.PlacaMonitoreadaId == clave.PlacaId && l.MunicipioCodigo == clave.MunicipioCodigo
            && l.Resultado == ResultadoCiclo.Exitoso && !l.DesaparicionMasivaPendiente && revisionesVistas.Contains(l.RevisionProveedor)
            && (l.CoberturaProveedor == CoberturaCambioProveedor.Acreditada || l.CoberturaProveedor == CoberturaCambioProveedor.SoloRevisionActual),
            ct).ConfigureAwait(false);
    }

    private static bool EsMunicipal(CanalIngesta canal) => canal is CanalIngesta.MunicipalNit or CanalIngesta.MunicipalPlaca;

    /// <summary>Si una foto que no vino en esta consulta ya puede pasar a ausente: en SIMIT a la primera, en las municipales a la segunda.</summary>
    private static bool AusenciaAcreditada(ComparendoFuente foto) => !EsMunicipal(foto.Canal) || foto.AusenciasConsecutivas >= AusenciasMunicipales;

    /// <summary>
    /// Si alguno de los que vinieron prueba que la fuente sigue reportando la clave. En las municipales no lo prueba el que
    /// llegó por última vez en una consulta sospechosa: entró cuando los demás ya faltaban (HU #15219), y sin esto la segunda
    /// consulta los marcaría ausentes sin revisión.
    /// </summary>
    private async Task<bool> AlgunoPruebaCoberturaAsync(ClaveEmpresa clave, List<ComparendoFuente> vistas, CancellationToken ct)
    {
        if (vistas.Count == 0 || !EsMunicipal(clave.Canal))
            return vistas.Count > 0;

        var ciclos = vistas.Select(f => f.UltimoCicloId).Distinct().ToList();
        var sospechosos = await db.LogMigracion.Where(l => ciclos.Contains(l.CicloId) && l.DesaparicionMasivaPendiente
            && l.TenantId == clave.TenantId && l.Canal == clave.Canal
            && l.IdentificacionMonitoreadaId == clave.IdentificacionId && l.PlacaMonitoreadaId == clave.PlacaId
            && l.MunicipioCodigo == clave.MunicipioCodigo).Select(l => l.CicloId).Distinct().CountAsync(ct).ConfigureAwait(false);
        return sospechosos < ciclos.Count;
    }

    /// <summary>Si de estas fotos presentes faltan tantas como el umbral y ninguna de las que vinieron prueba cobertura.</summary>
    private async Task<bool> FaltanMuchosSinPruebaAsync(ClaveEmpresa clave, List<ComparendoFuente> fotos, HashSet<Guid> vistos, CancellationToken ct)
    {
        var presentes = fotos.Where(f => f.Presente).ToLookup(f => vistos.Contains(f.ComparendoId));
        return presentes[false].Count() >= UmbralDesaparicionMasiva
            && !await AlgunoPruebaCoberturaAsync(clave, [.. presentes[true]], ct).ConfigureAwait(false);
    }

    private async Task EvaluarDesaparicionMasivaAsync(ClaveEmpresa clave, List<ComparendoFuente> fotos, HashSet<Guid> vistos,
        Contadores contadores, CancellationToken ct)
    {
        var anteriores = fotos.Where(f => f.Presente).ToList();
        // Antes del umbral: una revisión abierta sigue reteniendo aunque ya queden pocos.
        // Sin filtrar por proveedor: cambiarlo no libera lo que quedó retenido con el anterior.
        var abiertas = await db.LogMigracion.Where(l => l.ComparendosEnRevisionPorAusencia != null
            && l.TenantId == clave.TenantId && l.Canal == clave.Canal
            && l.IdentificacionMonitoreadaId == clave.IdentificacionId && l.PlacaMonitoreadaId == clave.PlacaId
            && l.MunicipioCodigo == clave.MunicipioCodigo).ToListAsync(ct).ConfigureAwait(false);
        var revision = abiertas.SingleOrDefault(l => l.RevisionProveedor == clave.RevisionProveedor);
        var deOtroProveedor = abiertas.Where(l => l != revision).ToList();
        var ausentes = anteriores.Where(f => !vistos.Contains(f.ComparendoId)).Select(f => f.ComparendoId).ToHashSet();
        var acreditadas = anteriores.Where(f => ausentes.Contains(f.ComparendoId) && AusenciaAcreditada(f)).Select(f => f.ComparendoId).ToHashSet();
        var heredados = deOtroProveedor.SelectMany(l => l.ComparendosEnRevisionPorAusencia!).Where(ausentes.Contains).ToHashSet();
        if (revision is not null)
        {
            var retenidos = revision.ComparendosEnRevisionPorAusencia!.Where(ausentes.Contains).ToArray();
            if (retenidos.Length > 0)
            {
                if (!revision.AusenciasMasivasAceptadas)
                {
                    // Los que reaparecen salen de la revisión; los demás esperan la aceptación.
                    if (retenidos.Length != revision.ComparendosEnRevisionPorAusencia!.Length)
                        revision.ComparendosEnRevisionPorAusencia = retenidos;
                    contadores.DesaparicionMasivaPendiente = true;
                    return;
                }

                revision.ComparendosEnRevisionPorAusencia = null;
                deOtroProveedor.ForEach(l => l.ComparendosEnRevisionPorAusencia = null);
                contadores.AusenciasAutorizadas = retenidos.ToHashSet();
                acreditadas.ExceptWith(retenidos);
                if (acreditadas.Count > 0)
                    contadores.ComparendosEnRevisionPorAusencia = [.. acreditadas];
                // Los que faltan y no estaban en lo aceptado siguen bajo sospecha: si no, la próxima consulta los inactivaría sin revisión.
                contadores.FaltanMuchosSinPrueba = await FaltanMuchosSinPruebaAsync(clave,
                    [.. anteriores.Where(f => !contadores.AusenciasAutorizadas.Contains(f.ComparendoId))], vistos, ct).ConfigureAwait(false);
                return;
            }

            revision.ComparendosEnRevisionPorAusencia = null;
        }

        deOtroProveedor.ForEach(l => l.ComparendosEnRevisionPorAusencia = null);
        if (heredados.Count > 0)
        {
            // Se reabre con el proveedor actual, para que se pueda revisar; la aceptación anterior no se hereda.
            contadores.DesaparicionMasivaPendiente = true;
            contadores.ComparendosEnRevisionPorAusencia = [.. heredados];
            return;
        }

        if (await FaltanMuchosSinPruebaAsync(clave, anteriores, vistos, ct).ConfigureAwait(false))
        {
            // HU #15219: la primera consulta municipal sin ninguno no abre revisión, pero tampoco inactiva ni sirve de evidencia para un DP.
            contadores.DesaparicionMasivaPendiente = true;
            if (acreditadas.Count >= UmbralDesaparicionMasiva)
                contadores.ComparendosEnRevisionPorAusencia = [.. acreditadas];
        }
    }

    private IQueryable<ComparendoFuente> FotosDeLaClave(ClaveEmpresa clave) =>
        db.ComparendoFuentes.Where(f => f.TenantId == clave.TenantId && f.Canal == clave.Canal
            && f.IdentificacionMonitoreadaId == clave.IdentificacionId && f.PlacaMonitoreadaId == clave.PlacaId
            && f.MunicipioCodigo == clave.MunicipioCodigo);

    private async Task<Comparendo> CrearAsync(ClaveEmpresa clave, Guid cicloId, string numero, ItemFuente item, ConfiguracionEmpresa config, MotorDePlazos motor, Contadores contadores, CancellationToken ct)
    {
        var ahora = reloj.Ahora;
        var c = new Comparendo
        {
            Id = Guid.CreateVersion7(),
            TenantId = clave.TenantId,
            Numero = item.Numero.Trim(),
            NumeroNormalizado = numero,
            TipoIngreso = Codigo(clave.Canal),
            FuentePrincipal = clave.Canal,
            IdentificacionMonitoreadaId = clave.IdentificacionId,
            PlacaMonitoreadaId = clave.PlacaId,
            EstadoCambioContraventor = config.AllowsContravenerChange ? EstadoCambioContraventor.SinSolicitar : EstadoCambioContraventor.NoAplica,
            CreadoEn = ahora,
            UltimoEventoEn = ahora,
        };
        AplicarCampos(c, item);
        c.NitConsultado = clave.Documento;
        // HU #13712: la API de contratos solo para los NIT que el SuperAdmin marcó (y la empresa con la integración encendida).
        c.EstadoConsultaContraventor = await Contraventor.ConsultaPorApi.EstadoInicialAsync(db, config, c, ct).ConfigureAwait(false);
        c.EnCobroCoactivo = EsCobroCoactivo(c);
        var coactivoAlIngresar = c.EnCobroCoactivo;
        // Sin nombre, o con el enmascarado de la fuente («NO*** FI***»): el titular de la identificación vigilada, si lo hay.
        if ((c.NombreInfractor is null || EsNombreEnmascarado(c.NombreInfractor)) && clave.IdentificacionId is { } idNit)
        {
            c.NombreInfractor = await db.IdentificacionesMonitoreadas.Where(n => n.Id == idNit).Select(n => n.NombreTitular).FirstOrDefaultAsync(ct).ConfigureAwait(false)
                ?? c.NombreInfractor;
        }

        c.OrganismoTransitoId = await mapeador.MapearAsync(item.Secretaria, ct, c.NumeroNormalizado).ConfigureAwait(false);
        Plazos.Recalcular(c, motor, ahora);
        db.Comparendos.Add(c);
        db.ComparendoFuentes.Add(NuevaFoto(c, clave, cicloId, item, ahora));
        timeline.Agregar(c, TipoEventoTimeline.Ingreso, $"Ingresó por {Etiqueta(clave.Canal)} ({clave.Etiqueta}).", Actor.Sistema,
            new { canal = clave.Canal.ToString(), clave = clave.Etiqueta, municipio = clave.MunicipioCodigo, ciclo = cicloId });
        timeline.Agregar(c, TipoEventoTimeline.PlazosCalculados, DescribirPlazos(c), Actor.Sistema, PlazosDatos(null, c));
        if (coactivoAlIngresar)
            timeline.Agregar(c, TipoEventoTimeline.CobroCoactivoDetectado, DescribirCoactivo(c), Actor.Sistema, ocurridoEn: DeLaFuente(c.FechaCoactivo));
        contadores.Nuevas++;
        return c;
    }

    private async Task ActualizarAsync(Comparendo c, ClaveEmpresa clave, Guid cicloId, ItemFuente item, ComparendoFuente? foto, bool consultaCompleta, MotorDePlazos motor, Contadores contadores, CancellationToken ct)
    {
        var ahora = reloj.Ahora;
        var reaparece = foto is null || !foto.Presente;
        var hash = Hash(item);
        if (foto is null)
        {
            foto = NuevaFoto(c, clave, cicloId, item, ahora);
            db.ComparendoFuentes.Add(foto);
            if (c.FuentePrincipal is { } principal && principal != clave.Canal)
            {
                timeline.Agregar(c, TipoEventoTimeline.FuenteAdicional, $"También lo reporta {Etiqueta(clave.Canal)} ({clave.Etiqueta}).", Actor.Sistema,
                    new { canal = clave.Canal.ToString(), clave = clave.Etiqueta });
            }
        }

        // La identificación que lo trajo primero se conserva; si entró por placa, la primera que lo reporte la llena.
        c.NitConsultado ??= clave.Documento;
        // Un resultado parcial aporta datos, pero conserva una presencia anterior como referencia para el cambio.
        if (consultaCompleta || !foto.Presente)
            foto.RevisionProveedor = clave.RevisionProveedor;
        foto.Presente = true;
        foto.AusenteDesde = null;
        foto.AusenciasConsecutivas = 0;
        foto.UltimaVezVistaEn = ahora;
        foto.UltimoCicloId = cicloId;
        var fotoCambio = foto.HashDatos != hash;
        if (fotoCambio)
        {
            foto.DatosNormalizados = JsonSerializer.Serialize(item, Json);
            foto.HashDatos = hash;
        }

        // Un comparendo que solo existía por OCR pasa a tomar sus datos de la fuente automática (S-46).
        c.FuentePrincipal ??= clave.Canal;
        if (c.FuentePrincipal == clave.Canal)
        {
            var cambios = AplicarYRegistrar(c, clave, cicloId, item, true);
            if (cambios.Count > 0)
            {
                await DespuesDeCambiosAsync(c, cambios, motor, ct).ConfigureAwait(false);
                contadores.Actualizadas++;
            }
            else
            {
                contadores.SinCambios++;
            }
        }
        else
        {
            if (fotoCambio)
                AplicarYRegistrar(c, clave, cicloId, item, false);
            contadores.DuplicadasOtraFuente++;
        }

        // Frente 2 (HU #15030): si vuelve a aparecer, la respuesta automática (por confirmar o confirmada) era falsa.
        if (reaparece && await DpConCandadoAsync(c.Id, ct).ConfigureAwait(false) is { } dp)
            DerechosPeticion.RespuestaAutomaticaDp.Revertir(c, dp, TipoEventoTimeline.DpRevertidoReaparicion, Actor.Sistema, timeline);

        if (!c.Activo && reaparece)
        {
            if (c.MotivoInactivacion == MotivoInactivacion.DesaparecidoFuente)
            {
                c.Activo = true;
                c.MotivoInactivacion = null;
                c.InactivadoEn = null;
                c.InactivadoPor = null;
                timeline.Agregar(c, TipoEventoTimeline.Reactivado, $"Volvió a aparecer en {Etiqueta(clave.Canal)}: se reactivó.", Actor.Sistema);
                contadores.Reactivadas++;
            }
            else
            {
                timeline.Agregar(c, TipoEventoTimeline.ReaparecioInactivoOperador,
                    $"Volvió a aparecer en {Etiqueta(clave.Canal)}, pero sigue inactivo porque lo inactivó un usuario.", Actor.Sistema);
            }
        }
    }

    /// <summary>Compara campo por campo; registra cada diferencia y, si el canal es la fuente principal, la escribe en el maestro.</summary>
    private List<(string Campo, string? Antes, string? Despues)> AplicarYRegistrar(Comparendo c, ClaveEmpresa clave, Guid cicloId, ItemFuente item, bool aplicar)
    {
        var copia = new Comparendo();
        CopiarCampos(c, copia);
        AplicarCampos(copia, item);
        var cambios = Diferencias(c, copia);
        var ahora = reloj.Ahora;
        foreach (var (campo, antes, despues) in cambios)
        {
            db.ComparendoCambios.Add(new ComparendoCambio
            {
                Id = Guid.CreateVersion7(),
                TenantId = c.TenantId,
                ComparendoId = c.Id,
                Canal = clave.Canal,
                CicloId = cicloId,
                Campo = campo,
                ValorAnterior = antes,
                ValorNuevo = despues,
                AplicadoAMaestro = aplicar,
                RegistradoEn = ahora,
            });
        }

        if (aplicar && cambios.Count > 0)
        {
            AplicarCampos(c, item);
            c.ActualizadoEn = ahora;
        }

        return aplicar ? cambios : [];
    }

    private async Task DespuesDeCambiosAsync(Comparendo c, List<(string Campo, string? Antes, string? Despues)> cambios, MotorDePlazos motor, CancellationToken ct)
    {
        var campos = cambios.Select(x => x.Campo).ToHashSet(StringComparer.Ordinal);
        timeline.Agregar(c, TipoEventoTimeline.DatosActualizados, $"La fuente actualizó: {string.Join(", ", campos)}.", Actor.Sistema,
            cambios.Select(x => new { campo = x.Campo, anterior = x.Antes, nuevo = x.Despues }));

        if (campos.Overlaps(["fecha_notificacion", "fecha_imposicion", "es_fotomulta"]))
        {
            var antes = Plazos.Recalcular(c, motor, reloj.Ahora);
            if (antes is not null)
                timeline.Agregar(c, TipoEventoTimeline.PlazosCalculados, "Se recalcularon los plazos. " + DescribirPlazos(c), Actor.Sistema, PlazosDatos(antes, c));
        }

        if (campos.Contains("secretaria_texto"))
            c.OrganismoTransitoId = await mapeador.MapearAsync(c.SecretariaTexto, ct, c.NumeroNormalizado).ConfigureAwait(false) ?? c.OrganismoTransitoId;

        if (campos.Overlaps(["estado_fuente", "estado_cartera", "numero_coactivo"]))
        {
            var coactivo = EsCobroCoactivo(c);
            if (coactivo != c.EnCobroCoactivo)
            {
                c.EnCobroCoactivo = coactivo;
                timeline.Agregar(c, TipoEventoTimeline.CobroCoactivoDetectado,
                    coactivo ? DescribirCoactivo(c) : "La fuente ya no lo reporta en cobro coactivo.", Actor.Sistema,
                    ocurridoEn: coactivo ? DeLaFuente(c.FechaCoactivo) : null);
            }
        }
    }

    private async Task MarcarAusentesAsync(ClaveEmpresa clave, List<ComparendoFuente> fotos, HashSet<string> presentes, DateOnly hoy, MotorDePlazos motor, Contadores contadores, CancellationToken ct)
    {
        var ausentes = fotos.Where(f => f.Presente).ToList();
        if (ausentes.Count == 0)
            return;

        var ids = ausentes.Select(f => f.ComparendoId).ToList();
        var comparendos = await db.Comparendos.Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct).ConfigureAwait(false);
        var ahora = reloj.Ahora;
        foreach (var foto in ausentes)
        {
            var c = comparendos[foto.ComparendoId];
            if (presentes.Contains(c.NumeroNormalizado))
                continue;
            if (!SeAceptaAusente(foto, contadores))
                continue;

            foto.Presente = false;
            foto.AusenteDesde = ahora;
            var otras = await db.ComparendoFuentes.Where(f => f.ComparendoId == c.Id && f.Id != foto.Id && f.Presente).ToListAsync(ct).ConfigureAwait(false);
            otras = [.. otras.Where(o => o.Presente)];
            if (otras.Count == 0)
            {
                if (c.Activo)
                {
                    c.Activo = false;
                    c.MotivoInactivacion = MotivoInactivacion.DesaparecidoFuente;
                    c.InactivadoEn = ahora;
                    await db.PortalEnlaces.Where(p => p.ComparendoId == c.Id && p.RevocadoEn == null)
                        .ExecuteUpdateAsync(u => u.SetProperty(p => p.RevocadoEn, ahora).SetProperty(p => p.MotivoRevocacion, "COMPARENDO_INACTIVO"), ct).ConfigureAwait(false);
                    timeline.Agregar(c, TipoEventoTimeline.InactivadoDesaparicion, $"Ya no aparece en ninguna fuente (último canal: {Etiqueta(clave.Canal)}). Se inactivó y se conserva su gestión.", Actor.Sistema);
                    contadores.Inactivadas++;
                }

                // Frente 2 (HU #15030): queda «favorable por confirmar», salvo que esté pagado o trasladado (entonces sigue Enviado).
                var dp = await DpConCandadoAsync(c.Id, ct).ConfigureAwait(false);
                if (dp is { Estado: EstadoDp.Enviado }
                    && !DerechosPeticion.RespuestaAutomaticaDp.ImpideFavorable(c, await db.Pagos.AnyAsync(p => p.ComparendoId == c.Id, ct).ConfigureAwait(false)))
                {
                    DerechosPeticion.RespuestaAutomaticaDp.MarcarPorConfirmar(c, dp, hoy, ahora, timeline);
                    contadores.DpFavorableAutomatico++;
                }
            }
            else if (c.FuentePrincipal == foto.Canal)
            {
                var nueva = otras.OrderBy(o => Array.IndexOf(Prioridad, o.Canal)).First();
                var anterior = c.FuentePrincipal;
                c.FuentePrincipal = nueva.Canal;
                if (JsonSerializer.Deserialize<ItemFuente>(nueva.DatosNormalizados, Json) is { } datos)
                {
                    var cambios = AplicarYRegistrar(c, clave with { Canal = nueva.Canal }, foto.UltimoCicloId, datos, true);
                    if (cambios.Count > 0)
                        await DespuesDeCambiosAsync(c, cambios, motor, ct).ConfigureAwait(false);
                }

                timeline.Agregar(c, TipoEventoTimeline.CambioFuentePrincipal,
                    $"{Etiqueta(anterior!.Value)} dejó de reportarlo; ahora sus datos vienen de {Etiqueta(nueva.Canal)}.", Actor.Sistema);
            }
        }
    }

    /// <summary>
    /// Toma de una vez, y por id, los candados de <see cref="DpConCandadoAsync"/>: quien gestiona una carta también los toma por id, y así ninguno
    /// espera al otro teniendo lo que el otro necesita.
    /// </summary>
    private async Task BloquearDpsAsync(IEnumerable<Comparendo> vistos, List<ComparendoFuente> fotos, bool marcaAusentes, Contadores contadores, CancellationToken ct)
    {
        var presentes = fotos.Where(f => f.Presente).Select(f => f.ComparendoId).ToHashSet();
        var deEstaConsulta = vistos.Select(c => c.Id).ToHashSet();
        var ids = deEstaConsulta.Where(id => !presentes.Contains(id)).ToList();
        if (marcaAusentes)
            ids.AddRange(fotos.Where(f => f.Presente && !deEstaConsulta.Contains(f.ComparendoId) && SeAceptaAusente(f, contadores)).Select(f => f.ComparendoId));
        if (ids.Count == 0)
            return;
        await db.Database.SqlQuery<Guid>($"""
            SELECT c.id AS "Value" FROM comparendos.comparendo c
            JOIN comparendos.derecho_peticion d ON d.comparendo_id = c.id
            WHERE c.id = ANY({ids}) ORDER BY c.id FOR UPDATE OF c, d
            """).ToListAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Lo aceptado en una revisión no espera otra consulta; lo demás, según su fuente (HU #15219).</summary>
    private static bool SeAceptaAusente(ComparendoFuente foto, Contadores contadores) => contadores.AusenciasAutorizadas?.Contains(foto.ComparendoId) ?? AusenciaAcreditada(foto);

    /// <summary>
    /// El derecho de petición, con candado sobre él y su comparendo (los mismos que toma quien responde, confirma o anula): entre leerlo y
    /// guardar el ciclo, una persona puede registrar lo que contestó el organismo, y eso no se pisa.
    /// </summary>
    private async Task<DerechoPeticion?> DpConCandadoAsync(Guid comparendoId, CancellationToken ct)
    {
        await db.Database.SqlQuery<Guid>($"""
            SELECT c.id AS "Value" FROM comparendos.comparendo c
            JOIN comparendos.derecho_peticion d ON d.comparendo_id = c.id
            WHERE c.id = {comparendoId} FOR UPDATE OF c, d
            """).ToListAsync(ct).ConfigureAwait(false);
        return await db.DerechosPeticion.FirstOrDefaultAsync(d => d.ComparendoId == comparendoId, ct).ConfigureAwait(false);
    }

    private static ComparendoFuente NuevaFoto(Comparendo c, ClaveEmpresa clave, Guid cicloId, ItemFuente item, DateTimeOffset ahora) => new()
    {
        Id = Guid.CreateVersion7(),
        TenantId = c.TenantId,
        ComparendoId = c.Id,
        Canal = clave.Canal,
        IdentificacionMonitoreadaId = clave.IdentificacionId,
        PlacaMonitoreadaId = clave.PlacaId,
        MunicipioCodigo = clave.MunicipioCodigo,
        Presente = true,
        DatosNormalizados = JsonSerializer.Serialize(item, Json),
        HashDatos = Hash(item),
        PrimeraVezEn = ahora,
        UltimaVezVistaEn = ahora,
        UltimoCicloId = cicloId,
        RevisionProveedor = clave.RevisionProveedor,
    };

    public static TipoIngreso Codigo(CanalIngesta canal) => canal switch
    {
        CanalIngesta.SimitNit => TipoIngreso.SimitNit,
        CanalIngesta.SimitPlaca => TipoIngreso.SimitPlaca,
        CanalIngesta.MunicipalNit => TipoIngreso.MunicipalNit,
        _ => TipoIngreso.MunicipalPlaca,
    };

    public static string Etiqueta(CanalIngesta canal) => canal switch
    {
        CanalIngesta.SimitNit => "SIMIT por NIT",
        CanalIngesta.SimitPlaca => "SIMIT por placa",
        CanalIngesta.MunicipalNit => "la fuente municipal por NIT",
        _ => "la fuente municipal por placa",
    };

    /// <summary>Cobro coactivo: el estado de la fuente contiene «COACTIV» (S-52; el patrón se ajusta cuando se conozcan los valores reales).</summary>
    public static bool EsCobroCoactivo(string? estado) => TextoNormalizado.De(estado).Contains("COACTIV", StringComparison.Ordinal);

    /// <summary>
    /// Frente 2 (HU #15036): en cobro coactivo si lo dice el estado de la fuente o el estado de cartera. El número de
    /// coactivo solo decide cuando no hay estado de cartera: una multa que salió del coactivo (acuerdo, pendiente) lo
    /// conserva, y como lo ausente no borra, la marca quedaría encendida para siempre. «0» es relleno, no un número.
    /// </summary>
    public static bool EsCobroCoactivo(Comparendo c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (EsCobroCoactivo(c.EstadoFuente))
            return true;
        return string.IsNullOrWhiteSpace(c.EstadoCartera)
            ? c.NumeroCoactivo is { } n && n.Trim().TrimStart('0').Length > 0
            : EsCobroCoactivo(c.EstadoCartera);
    }

    /// <summary>Nombre que la fuente entrega enmascarado con asteriscos (Verifik: «NO*** FI***»). No es un nombre real.</summary>
    public static bool EsNombreEnmascarado(string? nombre) => nombre?.Contains('*', StringComparison.Ordinal) == true;

    private static string Hash(ItemFuente item) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(item, Json))));

    /// <summary>La fuente sobrescribe todos sus campos (RN-024); el número normalizado no cambia.</summary>
    /// <summary>
    /// Escribe en el comparendo lo que trae la fuente (sobrescritura, Excel C2) sin borrar lo que no trae (D6, decisión
    /// del 2026-10-13): un dato ausente en la fuente nunca deja en blanco lo que ya se tenía (por ejemplo lo que leyó el
    /// OCR antes de que el comparendo apareciera en SIMIT).
    /// </summary>
    public static void AplicarCampos(Comparendo c, ItemFuente i)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(i);
        static string? Texto(string? nuevo, string? actual) => string.IsNullOrWhiteSpace(nuevo) ? actual : nuevo.Trim();
        // GDC-ASOC §8: si el comparendo ya existe y la fuente trae el mismo número con otra letra o formato (misma llave),
        // se respeta el que ya tiene (el de un escaneado va sin letra). Una llave distinta sí se actualiza.
        if (string.IsNullOrEmpty(c.Numero) || string.IsNullOrEmpty(c.NumeroNormalizado) || NumeroComparendo.Normalizar(i.Numero) != c.NumeroNormalizado)
            c.Numero = i.Numero.Trim();
        c.Placa = Placa.Normalizar(i.Placa) ?? (string.IsNullOrWhiteSpace(i.Placa) ? c.Placa : i.Placa.Trim().ToUpperInvariant());
        c.TipoDocumentoInfractor = i.TipoDocumentoInfractor ?? c.TipoDocumentoInfractor;
        c.NumeroDocumentoInfractor = Texto(i.NumeroDocumentoInfractor, c.NumeroDocumentoInfractor);
        // Un nombre enmascarado nunca pisa uno completo (de otra fuente, del OCR o del titular vigilado).
        c.NombreInfractor = EsNombreEnmascarado(i.NombreInfractor) && !string.IsNullOrWhiteSpace(c.NombreInfractor) && !EsNombreEnmascarado(c.NombreInfractor)
            ? c.NombreInfractor
            : Texto(i.NombreInfractor, c.NombreInfractor);
        c.CodigoInfraccion = i.CodigoInfraccion is { Length: > 10 } largo ? largo[..10] : Texto(i.CodigoInfraccion, c.CodigoInfraccion);
        c.DescripcionInfraccion = Texto(i.DescripcionInfraccion, c.DescripcionInfraccion);
        c.DireccionInfraccion = Texto(i.DireccionInfraccion, c.DireccionInfraccion);
        c.FechaImposicion = i.FechaImposicion ?? c.FechaImposicion;
        c.HoraImposicion = i.HoraImposicion ?? c.HoraImposicion;
        c.FechaNotificacion = (i.FechaNotificacion == Plazos.FechaVaciaDeLasFuentes ? null : i.FechaNotificacion) ?? c.FechaNotificacion;
        c.EsFotomulta = i.EsFotomulta ?? c.EsFotomulta;
        c.SecretariaTexto = Texto(i.Secretaria, c.SecretariaTexto);
        c.TipoVehiculo = Texto(i.TipoVehiculo, c.TipoVehiculo);
        c.ServicioVehiculo = Texto(i.ServicioVehiculo, c.ServicioVehiculo);
        c.ValorCapital = i.ValorCapital ?? c.ValorCapital;
        c.ValorAdicional = i.ValorAdicional ?? c.ValorAdicional;
        c.ValorTotal = i.ValorTotal ?? c.ValorTotal;
        c.EstadoFuente = Texto(i.EstadoFuente, c.EstadoFuente);
        c.FotoEvidenciaUrl = Texto(i.FotoEvidenciaUrl, c.FotoEvidenciaUrl);

        // Frente 2 (HU #15036): ausente no borra (D6). Los textos se recortan al largo de su columna: un valor raro de la
        // fuente no debe tumbar el guardado del ciclo.
        static string? Corto(string? nuevo, string? actual, int largo) => string.IsNullOrWhiteSpace(nuevo) ? actual : nuevo.Trim() is var t && t.Length > largo ? t[..largo] : t;
        c.NumeroCoactivo = Corto(i.NumeroCoactivo, c.NumeroCoactivo, 60);
        c.FechaCoactivo = (i.FechaCoactivo == Plazos.FechaVaciaDeLasFuentes ? null : i.FechaCoactivo) ?? c.FechaCoactivo;
        c.EstadoCartera = Corto(i.EstadoCartera, c.EstadoCartera, 120);
        c.EstadoCarteraCodigo = Corto(i.EstadoCarteraCodigo, c.EstadoCarteraCodigo, 10);
        c.EstadoPago = Corto(i.EstadoPago, c.EstadoPago, 60);
        c.ReferenciaPago = Corto(i.ReferenciaPago, c.ReferenciaPago, 60);
        c.LiquidacionImpresa = i.LiquidacionImpresa ?? c.LiquidacionImpresa;
        c.ValorIntereses = i.ValorIntereses ?? c.ValorIntereses;
        c.PoseeCurso = i.PoseeCurso ?? c.PoseeCurso;
    }

    private static void CopiarCampos(Comparendo de, Comparendo a)
    {
        a.Numero = de.Numero;
        a.NumeroNormalizado = de.NumeroNormalizado;
        a.Placa = de.Placa;
        a.TipoDocumentoInfractor = de.TipoDocumentoInfractor;
        a.NumeroDocumentoInfractor = de.NumeroDocumentoInfractor;
        a.NombreInfractor = de.NombreInfractor;
        a.CodigoInfraccion = de.CodigoInfraccion;
        a.DescripcionInfraccion = de.DescripcionInfraccion;
        a.DireccionInfraccion = de.DireccionInfraccion;
        a.FechaImposicion = de.FechaImposicion;
        a.HoraImposicion = de.HoraImposicion;
        a.FechaNotificacion = de.FechaNotificacion;
        a.EsFotomulta = de.EsFotomulta;
        a.SecretariaTexto = de.SecretariaTexto;
        a.TipoVehiculo = de.TipoVehiculo;
        a.ServicioVehiculo = de.ServicioVehiculo;
        a.ValorCapital = de.ValorCapital;
        a.ValorAdicional = de.ValorAdicional;
        a.ValorTotal = de.ValorTotal;
        a.EstadoFuente = de.EstadoFuente;
        a.FotoEvidenciaUrl = de.FotoEvidenciaUrl;
        a.NumeroCoactivo = de.NumeroCoactivo;
        a.FechaCoactivo = de.FechaCoactivo;
        a.EstadoCartera = de.EstadoCartera;
        a.EstadoCarteraCodigo = de.EstadoCarteraCodigo;
        a.EstadoPago = de.EstadoPago;
        a.ReferenciaPago = de.ReferenciaPago;
        a.LiquidacionImpresa = de.LiquidacionImpresa;
        a.ValorIntereses = de.ValorIntereses;
        a.PoseeCurso = de.PoseeCurso;
    }

    private static List<(string Campo, string? Antes, string? Despues)> Diferencias(Comparendo a, Comparendo b)
    {
        var lista = new List<(string, string?, string?)>();
        void Comparar(string campo, object? x, object? y)
        {
            var sx = Texto(x);
            var sy = Texto(y);
            if (!string.Equals(sx, sy, StringComparison.Ordinal))
                lista.Add((campo, sx, sy));
        }

        Comparar("numero", a.Numero, b.Numero);
        Comparar("placa", a.Placa, b.Placa);
        Comparar("tipo_documento_infractor", a.TipoDocumentoInfractor, b.TipoDocumentoInfractor);
        Comparar("numero_documento_infractor", a.NumeroDocumentoInfractor, b.NumeroDocumentoInfractor);
        Comparar("nombre_infractor", a.NombreInfractor, b.NombreInfractor);
        Comparar("codigo_infraccion", a.CodigoInfraccion, b.CodigoInfraccion);
        Comparar("descripcion_infraccion", a.DescripcionInfraccion, b.DescripcionInfraccion);
        Comparar("direccion_infraccion", a.DireccionInfraccion, b.DireccionInfraccion);
        Comparar("fecha_imposicion", a.FechaImposicion, b.FechaImposicion);
        Comparar("hora_imposicion", a.HoraImposicion, b.HoraImposicion);
        Comparar("fecha_notificacion", a.FechaNotificacion, b.FechaNotificacion);
        Comparar("es_fotomulta", a.EsFotomulta, b.EsFotomulta);
        Comparar("secretaria_texto", a.SecretariaTexto, b.SecretariaTexto);
        Comparar("tipo_vehiculo", a.TipoVehiculo, b.TipoVehiculo);
        Comparar("servicio_vehiculo", a.ServicioVehiculo, b.ServicioVehiculo);
        Comparar("valor_capital", a.ValorCapital, b.ValorCapital);
        Comparar("valor_adicional", a.ValorAdicional, b.ValorAdicional);
        Comparar("valor_total", a.ValorTotal, b.ValorTotal);
        Comparar("estado_fuente", a.EstadoFuente, b.EstadoFuente);
        Comparar("foto_evidencia_url", a.FotoEvidenciaUrl, b.FotoEvidenciaUrl);
        Comparar("numero_coactivo", a.NumeroCoactivo, b.NumeroCoactivo);
        Comparar("fecha_coactivo", a.FechaCoactivo, b.FechaCoactivo);
        Comparar("estado_cartera", a.EstadoCartera, b.EstadoCartera);
        Comparar("estado_cartera_codigo", a.EstadoCarteraCodigo, b.EstadoCarteraCodigo);
        Comparar("estado_pago", a.EstadoPago, b.EstadoPago);
        Comparar("referencia_pago", a.ReferenciaPago, b.ReferenciaPago);
        Comparar("liquidacion_impresa", a.LiquidacionImpresa, b.LiquidacionImpresa);
        Comparar("valor_intereses", a.ValorIntereses, b.ValorIntereses);
        Comparar("posee_curso", a.PoseeCurso, b.PoseeCurso);
        return lista;
    }

    private static string? Texto(object? v) => v switch
    {
        null => null,
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly t => t.ToString("HH:mm", CultureInfo.InvariantCulture),
        decimal m => m.ToString("0.00", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        _ => v.ToString(),
    };

    public static string DescribirPlazos(Comparendo c)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (c.FechaLimiteGestion is null)
            return "Sin fecha de notificación: todavía no corre ningún plazo.";
        string F(DateOnly? d) => Plantillas.Formato.Fecha(d) ?? "—"; // «19 de octubre de 2026» (hallazgo B6-3)
        return $"Límite de gestión {F(c.FechaLimiteGestion)}; 50% hasta {F(c.FechaFinDescuento50)}; 25% hasta {F(c.FechaFinDescuento25)}; caducidad {F(c.FechaCaducidad)}; prescripción {F(c.FechaPrescripcion)}.";
    }

    public static object PlazosDatos(FechasLegales? antes, Comparendo c) => new
    {
        anteriores = antes,
        nuevas = Plazos.Fechas(c),
    };
}
