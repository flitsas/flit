using System.Collections.Concurrent;
using Flit.Comparendos.Api.Modulos.Calendario;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Ingesta;

/// <summary>Una consulta hecha en el ciclo, con lo que devolvió (la «caché» del ciclo compartida entre gestoras).</summary>
public sealed record ConsultaHecha(ClaveConsulta Clave, ConsultaFuente Registro, ResultadoParcial Parcial);

/// <summary>Avisos de fallos de integración (HU #13462). Sin destinatarios o con el interruptor apagado, no hace nada.</summary>
public interface IAlertasIntegracion
{
    Task FallosDelCicloAsync(CicloIngesta ciclo, IReadOnlyList<(ConsultaFuente Consulta, IReadOnlyList<Guid> Empresas)> fallos, CancellationToken ct);

    Task FalloDelTrabajoAsync(CicloIngesta ciclo, Exception falla, CancellationToken ct);
}

/// <summary>
/// Un ciclo de ingesta de un canal (§6.4.2): arma las claves únicas de todas las empresas (o de una, si es manual),
/// consulta cada clave una sola vez (RN-033), guarda cada consulta con su respuesta cruda, y reparte el resultado a
/// cada empresa con el <see cref="Reconciliador"/>, en una transacción por clave. Un fallo en una clave no detiene las
/// demás (RN-027).
/// </summary>
public sealed partial class CicloDeIngesta(
    IServiceScopeFactory scopes,
    IFuenteComparendos fuente,
    CalendarioService calendario,
    IAlertasIntegracion alertas,
    Reloj reloj,
    IConfiguration configuration,
    ColaTrabajos cola,
    ILogger<CicloDeIngesta> logger) : IEjecutorTrabajo
{
    private int Paralelismo => Math.Clamp(configuration.GetValue("Comparendos:Ingesta:Paralelismo", 4), 1, 16);

    public bool Atiende(TipoTrabajo tipo) => Canal(tipo) is not null;

    public static CanalIngesta? Canal(TipoTrabajo tipo) => tipo switch
    {
        TipoTrabajo.IngestaSimitNit => CanalIngesta.SimitNit,
        TipoTrabajo.IngestaSimitPlaca => CanalIngesta.SimitPlaca,
        TipoTrabajo.IngestaMunicipalNit => CanalIngesta.MunicipalNit,
        TipoTrabajo.IngestaMunicipalPlaca => CanalIngesta.MunicipalPlaca,
        _ => null,
    };

    public static TipoTrabajo Trabajo(CanalIngesta canal) => canal switch
    {
        CanalIngesta.SimitNit => TipoTrabajo.IngestaSimitNit,
        CanalIngesta.SimitPlaca => TipoTrabajo.IngestaSimitPlaca,
        CanalIngesta.MunicipalNit => TipoTrabajo.IngestaMunicipalNit,
        _ => TipoTrabajo.IngestaMunicipalPlaca,
    };

    public async Task EjecutarAsync(SolicitudTrabajo solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(solicitud);
        await EjecutarAsync(Canal(solicitud.Tipo)!.Value, solicitud.Disparo, solicitud.TenantId, solicitud.UsuarioId, ct).ConfigureAwait(false);
    }

    public async Task<Guid> EjecutarAsync(CanalIngesta canal, Disparo disparo, Guid? tenantManual, Guid? usuario, CancellationToken ct)
    {
        // HU #13521: solo empresas con el producto habilitado y el canal configurado (y activo, si es programado).
        Dictionary<Guid, ElegibilidadConsultas.ProveedorSeleccionado> proveedores;
        await using (var scope = scopes.CreateAsyncScope())
            proveedores = await scope.ServiceProvider.GetRequiredService<ElegibilidadConsultas>().ProveedoresAsync(canal, disparo, tenantManual, ct).ConfigureAwait(false);
        if (proveedores.Count == 0)
        {
            LogSinEmpresas(logger, canal);
            return Guid.Empty;
        }

        var ciclo = new CicloIngesta
        {
            Id = Guid.CreateVersion7(),
            Canal = canal,
            Disparo = disparo,
            TenantIdManual = tenantManual,
            SolicitadoPor = usuario,
            InicioEn = reloj.Ahora,
        };
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
            db.CiclosIngesta.Add(ciclo);
            try
            {
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
            }
            catch (DbUpdateException)
            {
                throw ReglaException.Conflicto("CICLO_EN_CURSO", $"Ya hay un ciclo de {Reconciliador.Etiqueta(canal)} en curso; espera a que termine.");
            }
        }

        try
        {
            await CorrerAsync(ciclo, proveedores, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFalloCiclo(logger, canal, ex);
            ciclo.Resultado = ResultadoCiclo.Fallido;
            ciclo.MensajeError = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
            await alertas.FalloDelTrabajoAsync(ciclo, ex, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            ciclo.FinEn = reloj.Ahora;
            if (ciclo.Resultado == ResultadoCiclo.EnCurso)
                ciclo.Resultado = ResultadoCiclo.Fallido;
            await CerrarAsync(ciclo, [.. proveedores.Keys]).ConfigureAwait(false);
        }

        return ciclo.Id;
    }

    /// <param name="Documento">Número de la identificación consultada (sin DV); null en los canales por placa.</param>
    /// <param name="EtiquetaLog">Etiqueta para logs y nombres de archivo: el documento de una persona va enmascarado (RN-011).</param>
    private sealed record ClaveMonitoreada(Guid TenantId, Guid? IdentificacionId, Guid? PlacaId, IReadOnlyList<ClaveConsulta> Variantes, string Etiqueta, string EtiquetaLog, string? Documento, string Proveedor = "", Guid? RevisionProveedor = null);

    private async Task CorrerAsync(CicloIngesta ciclo, Dictionary<Guid, ElegibilidadConsultas.ProveedorSeleccionado> proveedores, CancellationToken ct)
    {
        var porNit = ciclo.Canal is CanalIngesta.SimitNit or CanalIngesta.MunicipalNit;
        List<ClaveMonitoreada> monitoreadas;
        List<string> municipiosActivos;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
            municipiosActivos = await db.MunicipiosFuente.Where(m => m.Activo).Select(m => m.CodigoFuente).ToListAsync(ct).ConfigureAwait(false);
            if (porNit)
            {
                var nits = await db.IdentificacionesMonitoreadas.AsNoTracking().Where(n => n.Activo && n.EliminadoEn == null)
                    .Where(n => ciclo.TenantIdManual == null || n.TenantId == ciclo.TenantIdManual).ToListAsync(ct).ConfigureAwait(false);
                // Todas las fuentes se consultan con y sin dígito de verificación: la municipal guarda cada forma por separado y hay
                // comparendos que solo aparecen con el dígito (HU #15219).
                monitoreadas = nits.Select(n => new ClaveMonitoreada(n.TenantId, n.Id, null,
                    (n.TipoDocumento == TipoDocumento.NIT ? Nit.Variantes(n.NumeroBase) : [n.NumeroBase])
                        .Select(v => new ClaveConsulta(ciclo.Canal, n.TipoDocumento, v)).ToList(),
                    n.DigitoVerificacion is { } dv ? $"{n.TipoDocumento} {n.NumeroBase}-{dv}" : $"{n.TipoDocumento} {n.NumeroBase}",
                    n.TipoDocumento == TipoDocumento.NIT ? $"NIT {n.NumeroBase}" : $"{n.TipoDocumento} {HtmlCorreo.Enmascarar(n.NumeroBase)}",
                    n.NumeroBase)).ToList();
            }
            else
            {
                var placas = await db.PlacasMonitoreadas.AsNoTracking().Where(p => p.Activo)
                    .Where(p => ciclo.TenantIdManual == null || p.TenantId == ciclo.TenantIdManual).ToListAsync(ct).ConfigureAwait(false);
                monitoreadas = placas.Select(p => new ClaveMonitoreada(p.TenantId, null, p.Id, [new ClaveConsulta(ciclo.Canal, null, p.Placa)], $"placa {p.Placa}", $"placa {p.Placa}", null)).ToList();
            }
        }

        // Solo las empresas elegibles, cada una con el proveedor de su configuración (HU #13521).
        monitoreadas = monitoreadas.Where(m => proveedores.ContainsKey(m.TenantId)).Select(m =>
        {
            var proveedor = proveedores[m.TenantId];
            return m with { Proveedor = proveedor.Clave, RevisionProveedor = proveedor.Revision };
        }).ToList();
        // Una clave que vigilan varias empresas se consulta una vez, a nombre de una fija (la de menor id): core-consultas
        // registra la llamada real una sola vez (Excel S4).
        var unicas = monitoreadas.SelectMany(m => m.Variantes.Select(v => (Clave: v, m.Proveedor, m.TenantId)))
            .GroupBy(x => (x.Clave, x.Proveedor))
            .Select(g => (g.Key.Clave, g.Key.Proveedor, Empresa: g.Min(x => x.TenantId)))
            .ToList();
        ciclo.ClavesTotal = unicas.Count;

        // 1. Una sola llamada por clave única y proveedor, con paralelismo acotado.
        var documentos = monitoreadas.Select(m => m.Documento).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var cache = new ConcurrentDictionary<(ClaveConsulta Clave, string Proveedor), IReadOnlyList<ConsultaHecha>>();
        await Parallel.ForEachAsync(unicas, new ParallelOptions { MaxDegreeOfParallelism = Paralelismo, CancellationToken = ct }, async (u, token) =>
            cache[(u.Clave, u.Proveedor)] = await ConsultarAsync(ciclo, u.Clave, u.Proveedor, u.Empresa, ciclo.Canal is CanalIngesta.MunicipalNit or CanalIngesta.MunicipalPlaca ? municipiosActivos : [],
                conDigito: porNit && !documentos.Contains(u.Clave.Clave), token).ConfigureAwait(false))
            .ConfigureAwait(false);

        var errores = cache.Values.SelectMany(v => v).Where(h => h.Parcial.Resultado == ResultadoConsulta.Error).ToList();
        ciclo.ClavesError = cache.Count(kv => kv.Value.Any(h => h.Parcial.Resultado == ResultadoConsulta.Error));

        // Frente 7: resoluciones SIMIT de los NIT de las empresas con la consulta encendida, en este mismo ciclo.
        var resoluciones = await ConsultarResolucionesAsync(ciclo, monitoreadas, ct).ConfigureAwait(false);

        // 2. Repartir a cada empresa, una transacción por clave y municipio.
        var motor = await calendario.MotorAsync(ct).ConfigureAwait(false);
        foreach (var m in monitoreadas)
        {
            var hechas = m.Variantes.SelectMany(v => cache.TryGetValue((v, m.Proveedor), out var h) ? h : []).ToList();
            foreach (var grupo in hechas.GroupBy(h => h.Parcial.MunicipioCodigo))
            {
                // RN-027: un fallo al repartir una clave no detiene las demás. Si otra clave de la misma empresa creó el
                // mismo comparendo a la vez (índice único por número), se reintenta una vez: ahora entra como actualización.
                for (var intento = 1; ; intento++)
                {
                    try
                    {
                        if (!await RepartirAsync(ciclo, m, grupo.Key, grupo.ToList(), m.Variantes.Count, motor, resoluciones.GetValueOrDefault((m.TenantId, m.IdentificacionId)), ct).ConfigureAwait(false))
                            ciclo.ClavesError++;
                        break;
                    }
                    catch (DbUpdateException ex) when (intento == 1 && ex.InnerException is Npgsql.PostgresException { SqlState: "23505" })
                    {
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        LogFalloReparto(logger, ciclo.Canal, m.EtiquetaLog, ex);
                        ciclo.ClavesError++;
                        break;
                    }
                }
            }
        }

        ciclo.ClavesError = Math.Min(ciclo.ClavesError, ciclo.ClavesTotal);

        // §6.4.3: lo que entró nuevo y espera conductor por la API de contratos se consulta ya, sin esperar al trabajo diario.
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
            if (await db.Comparendos.AnyAsync(c => c.CreadoEn >= ciclo.InicioEn && c.EstadoConsultaContraventor == EstadoConsultaContraventor.Pendiente, ct).ConfigureAwait(false))
                await cola.EncolarAsync(new SolicitudTrabajo(TipoTrabajo.ReintentoContraventor, Disparo.Programado), ct).ConfigureAwait(false);
        }

        // Fallido solo si no respondió nada: en la API municipal Cali puede fallar siempre (SSL) y cada clave queda «con
        // error» aunque los demás municipios trajeron sus comparendos (prueba con la API real, 2026-10-19).
        var algoRespondio = cache.Values.SelectMany(v => v).Any(h => h.Parcial.Resultado != ResultadoConsulta.Error);
        ciclo.Resultado = ciclo.ClavesTotal == 0 || ciclo.ClavesError == 0 ? ResultadoCiclo.Exitoso
            : ciclo.ClavesError == ciclo.ClavesTotal && !algoRespondio ? ResultadoCiclo.Fallido
            : ResultadoCiclo.Parcial;

        if (errores.Count > 0)
        {
            var fallos = errores.Select(e => (e.Registro, (IReadOnlyList<Guid>)monitoreadas.Where(m => m.Variantes.Contains(e.Clave)).Select(m => m.TenantId).Distinct().ToList())).ToList();
            await alertas.FallosDelCicloAsync(ciclo, fallos, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Frente 7: solo en SIMIT por NIT y para las empresas con <c>consultar_resoluciones</c>. Una llamada por NIT (sin DV). Si falla,
    /// se avisa en el log y el ciclo sigue: las resoluciones son un complemento y su ausencia no cambia ningún comparendo.
    /// </summary>
    private async Task<Dictionary<(Guid Tenant, Guid? Identificacion), IReadOnlyList<ResolucionFuente>>> ConsultarResolucionesAsync(CicloIngesta ciclo, List<ClaveMonitoreada> monitoreadas, CancellationToken ct)
    {
        var resultado = new Dictionary<(Guid, Guid?), IReadOnlyList<ResolucionFuente>>();
        if (ciclo.Canal != CanalIngesta.SimitNit || monitoreadas.Count == 0)
            return resultado;

        HashSet<Guid> encendidas;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
            var tenants = monitoreadas.Select(m => m.TenantId).Distinct().ToList();
            encendidas = (await db.ConfiguracionesEmpresa.AsNoTracking().Where(c => c.ConsultarResoluciones && tenants.Contains(c.TenantId))
                .Select(c => c.TenantId).ToListAsync(ct).ConfigureAwait(false)).ToHashSet();
        }

        var proveedor = configuration["Comparendos:Resoluciones:Proveedor"] is { Length: > 0 } p ? p : "verifik";
        var pendientes = monitoreadas.Where(m => encendidas.Contains(m.TenantId) && m.Documento is not null && m.Variantes.Count > 0).ToList();
        var obtenidas = new ConcurrentDictionary<(Guid, Guid?), IReadOnlyList<ResolucionFuente>>();
        await Parallel.ForEachAsync(pendientes, new ParallelOptions { MaxDegreeOfParallelism = Paralelismo, CancellationToken = ct }, async (m, token) =>
        {
            try
            {
                var r = await fuente.ConsultarResolucionesAsync(m.Variantes[0].TipoDocumento ?? TipoDocumento.NIT, m.Documento!, proveedor, m.TenantId, token).ConfigureAwait(false);
                if (r.Exitosa)
                    obtenidas[(m.TenantId, m.IdentificacionId)] = r.Resoluciones;
                else
                    LogResolucionesSinDatos(logger, m.EtiquetaLog, r.Mensaje);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogResolucionesSinDatos(logger, m.EtiquetaLog, ex.Message);
            }
        }).ConfigureAwait(false);
        foreach (var kv in obtenidas)
            resultado[kv.Key] = kv.Value;
        return resultado;
    }

    /// <summary>Cuánto se recuerda que un NIT con dígito traía comparendos, para no leer como vacío que la fuente lo pierda.</summary>
    private const int DiasConDatosPrevios = 30;

    private async Task<bool> TrajoDatosAsync(ClaveConsulta clave, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        var desde = reloj.Ahora.AddDays(-DiasConDatosPrevios);
        return await db.ConsultasFuente.AnyAsync(c => c.Canal == clave.Canal && c.ClaveConsultada == clave.Clave
            && c.Resultado == ResultadoConsulta.ExitosaConDatos && c.ConsultadoEn >= desde, ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<ConsultaHecha>> ConsultarAsync(CicloIngesta ciclo, ClaveConsulta clave, string proveedor, Guid empresa, List<string> municipiosActivos, bool conDigito, CancellationToken ct)
    {
        RespuestaFuente respuesta;
        var inicio = reloj.Ahora;
        try
        {
            respuesta = await fuente.ConsultarAsync(clave, proveedor, empresa, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            respuesta = RespuestaFuente.Error(ex is TaskCanceledException or TimeoutException ? TipoErrorFuente.Timeout : TipoErrorFuente.Excepcion,
                ex.Message, duracionMs: (int)(reloj.Ahora - inicio).TotalMilliseconds);
        }

        // HU #15219: que la fuente no tenga registrado el NIT con dígito de verificación no es una falla, es «sin comparendos» en
        // cada municipio. Con el NIT base sí lo es: la empresa no está en la fuente y alguien tiene que saberlo. También si hace
        // poco traía comparendos: leerlo como vacío los inactivaría.
        if (conDigito && respuesta.DocumentoNoRegistrado && !await TrajoDatosAsync(clave, ct).ConfigureAwait(false))
        {
            respuesta = respuesta with
            {
                Parciales = [.. (municipiosActivos.Count == 0 ? [null] : municipiosActivos.Cast<string?>()).Select(m => new ResultadoParcial(m, ResultadoConsulta.ExitosaVacia, []))],
            };
        }

        // Municipal: un municipio activo que no vino en la respuesta cuenta como error de ese municipio (S-48), y lo que
        // traiga de un municipio desactivado en el parametrizador no se procesa (§6.4.1).
        var parciales = respuesta.Parciales.ToList();
        if (municipiosActivos.Count > 0 && parciales.All(p => p.MunicipioCodigo is not null))
        {
            parciales.RemoveAll(p => !municipiosActivos.Contains(p.MunicipioCodigo!));
            foreach (var faltante in municipiosActivos.Where(m => parciales.All(p => p.MunicipioCodigo != m)))
                parciales.Add(new ResultadoParcial(faltante, ResultadoConsulta.Error, [], TipoErrorFuente.RespuestaInvalida, "El municipio no vino en la respuesta."));
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        var respuestaError = parciales.Any(p => p.Resultado == ResultadoConsulta.Error) && respuesta.CuerpoCrudo is { Length: > 0 } cuerpo
            ? cuerpo[..Math.Min(cuerpo.Length, ConsultaFuente.MaxRespuestaError)]
            : null;

        var hechas = parciales.Select(p => new ConsultaHecha(clave, new ConsultaFuente
        {
            Id = Guid.CreateVersion7(),
            CicloId = ciclo.Id,
            Canal = clave.Canal,
            TipoDocumento = clave.TipoDocumento,
            ClaveConsultada = clave.Clave,
            MunicipioCodigo = p.MunicipioCodigo,
            HttpStatus = respuesta.HttpStatus,
            Resultado = p.Resultado,
            TipoError = p.TipoError,
            MensajeError = p.MensajeError,
            CantidadItems = p.Items.Count,
            RespuestaError = respuestaError,
            DuracionMs = respuesta.DuracionMs,
            ConsultadoEn = reloj.Ahora,
        }, p)).ToList();
        db.ConsultasFuente.AddRange(hechas.Select(h => h.Registro));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return hechas;
    }

    private async Task<bool> RepartirAsync(CicloIngesta ciclo, ClaveMonitoreada m, string? municipio, List<ConsultaHecha> hechas, int variantes, Domain.Plazos.MotorDePlazos motor, IReadOnlyList<ResolucionFuente>? resoluciones, CancellationToken ct)
    {
        var exitosas = hechas.Where(h => h.Parcial.Resultado != ResultadoConsulta.Error).ToList();
        // Una consulta completa exige una respuesta exitosa de cada variante de la clave (RN-034).
        var completa = exitosas.Count == hechas.Count && exitosas.Select(h => h.Clave).Distinct().Count() == variantes;
        var inicio = reloj.Ahora;
        var logId = Guid.CreateVersion7();
        const string configuracionCambio = "La configuración de consultas cambió durante el ciclo.";
        var intento = 0;

        // La estrategia de reintentos de Npgsql exige un contexto y una transacción nuevos por intento.
        await using var raiz = scopes.CreateAsyncScope();
        var estrategia = raiz.ServiceProvider.GetRequiredService<ComparendosDb>().Database.CreateExecutionStrategy();
        return await estrategia.ExecuteAsync(async () =>
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            if (intento++ > 0 && await db.LogMigracion.FindAsync([logId], ct).ConfigureAwait(false) is { } confirmado)
                return confirmado.MensajeError != configuracionCambio;

            // Serializa el reparto de esta empresa y canal con otro ciclo o con la edición del proveedor.
            var vigente = await BloquearConfiguracionAsync(db, m.TenantId, ciclo.Canal, ct).ConfigureAwait(false);
            var mismaRevision = vigente is not null && vigente.Proveedor == m.Proveedor && vigente.RevisionProveedor == m.RevisionProveedor;
            var log = new LogMigracion
            {
                Id = logId,
                CicloId = ciclo.Id,
                TenantId = m.TenantId,
                Canal = ciclo.Canal,
                IdentificacionMonitoreadaId = m.IdentificacionId,
                PlacaMonitoreadaId = m.PlacaId,
                Clave = m.Etiqueta.Length > 20 ? m.Etiqueta[^20..] : m.Etiqueta,
                MunicipioCodigo = municipio,
                InicioEn = inicio,
                Resultado = !mismaRevision || exitosas.Count == 0 ? ResultadoCiclo.Fallido : completa ? ResultadoCiclo.Exitoso : ResultadoCiclo.Parcial,
                MensajeError = !mismaRevision ? configuracionCambio
                    : string.Join(" · ", hechas.Where(h => h.Parcial.Resultado == ResultadoConsulta.Error).Select(h => $"{h.Clave.Clave}: {h.Parcial.MensajeError}").Distinct()) is { Length: > 0 } e ? e : null,
                RevisionProveedor = m.RevisionProveedor,
            };
            if (mismaRevision && exitosas.Count > 0)
            {
                var reconciliador = scope.ServiceProvider.GetRequiredService<Reconciliador>();
                var clave = new ClaveEmpresa(m.TenantId, ciclo.Canal, m.IdentificacionId, m.PlacaId, municipio, m.Etiqueta, m.Documento, m.RevisionProveedor);
                var coberturaAcreditada = completa && m.RevisionProveedor is { } revision
                    && await db.LogMigracion.AnyAsync(l => l.ConsultaDeReferenciaProveedor && l.CoberturaProveedor == CoberturaCambioProveedor.Acreditada
                        && l.RevisionProveedor == revision && l.TenantId == m.TenantId && l.Canal == ciclo.Canal
                        && l.IdentificacionMonitoreadaId == m.IdentificacionId && l.PlacaMonitoreadaId == m.PlacaId && l.MunicipioCodigo == municipio, ct).ConfigureAwait(false);
                var c = await reconciliador.AplicarAsync(clave, ciclo.Id, exitosas.SelectMany(h => h.Parcial.Items).ToList(),
                    completa, ciclo.Disparo, motor, ct, resoluciones, coberturaAcreditada).ConfigureAwait(false);
                log.DesaparicionMasivaPendiente = c.DesaparicionMasivaPendiente;
                log.ComparendosEnRevisionPorAusencia = c.ComparendosEnRevisionPorAusencia;
                log.CoberturaProveedor = c.CoberturaProveedor;
                log.ConsultaDeReferenciaProveedor = c.ConsultaDeReferenciaProveedor;
                (log.CantidadObtenidas, log.CantidadNuevas, log.CantidadActualizadas, log.CantidadSinCambios) = (c.Obtenidas, c.Nuevas, c.Actualizadas, c.SinCambios);
                (log.CantidadDuplicadasOtraFuente, log.CantidadInactivadas, log.CantidadReactivadas, log.CantidadDpFavorableAutomatico) = (c.DuplicadasOtraFuente, c.Inactivadas, c.Reactivadas, c.DpFavorableAutomatico);
            }

            log.FinEn = reloj.Ahora;
            db.LogMigracion.Add(log);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return mismaRevision;
        }).ConfigureAwait(false);
    }

    internal static async Task<ConfiguracionConsultaCanal?> BloquearConfiguracionAsync(ComparendosDb db, Guid empresa, CanalIngesta canal, CancellationToken ct)
    {
        var filas = await db.ConfiguracionConsultaCanales.FromSqlInterpolated($"""
            SELECT * FROM comparendos.configuracion_consulta_canal
            WHERE tenant_id = {empresa} AND canal = {canal.ToString()} FOR UPDATE
            """).AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        return filas.SingleOrDefault();
    }

    private async Task CerrarAsync(CicloIngesta ciclo, List<Guid> empresas)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        db.CiclosIngesta.Update(ciclo);
        var tipo = Trabajo(ciclo.Canal);
        await db.TrabajosProgramados.Where(t => t.Tipo == tipo)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UltimoResultado, ciclo.Resultado), CancellationToken.None).ConfigureAwait(false);
        {
            await db.ConfiguracionConsultaCanales.Where(c => empresas.Contains(c.TenantId) && c.Canal == ciclo.Canal)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.UltimoResultado, ciclo.Resultado), CancellationToken.None).ConfigureAwait(false);
        }
        await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        if (ciclo.Disparo == Disparo.Programado)
        {
            // El cierre debe estar persistido antes de evaluar la tercera consulta. El trabajo diario sirve de recuperación.
            foreach (var empresa in empresas)
            {
                try
                {
                    await using var confirmacion = scopes.CreateAsyncScope();
                    await confirmacion.ServiceProvider.GetRequiredService<DerechosPeticion.ConfirmacionDp>()
                        .ConfirmarAsync(empresa, CancellationToken.None).ConfigureAwait(false);
                }
#pragma warning disable CA1031 // El ciclo ya quedó persistido; el trabajo diario reintenta la confirmación.
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    LogFalloConfirmacion(logger, empresa, ex);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló la confirmación de DP de la empresa {Empresa} al cerrar el ciclo; la reintenta el trabajo diario.")]
    private static partial void LogFalloConfirmacion(ILogger logger, Guid empresa, Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No se obtuvieron las resoluciones de {Clave}: {Motivo}. El ciclo sigue sin ellas.")]
    private static partial void LogResolucionesSinDatos(ILogger logger, string clave, string? motivo);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló el reparto de {Canal} para {Clave}; el ciclo sigue con las demás.")]
    private static partial void LogFalloReparto(ILogger logger, CanalIngesta canal, string clave, Exception ex);

    [LoggerMessage(Level = LogLevel.Information, Message = "Ciclo de {Canal} omitido: ninguna empresa elegible (producto habilitado y consultas configuradas).")]
    private static partial void LogSinEmpresas(ILogger logger, CanalIngesta canal);

    [LoggerMessage(Level = LogLevel.Error, Message = "Falló el ciclo de ingesta {Canal}.")]
    private static partial void LogFalloCiclo(ILogger logger, CanalIngesta canal, Exception ex);
}
