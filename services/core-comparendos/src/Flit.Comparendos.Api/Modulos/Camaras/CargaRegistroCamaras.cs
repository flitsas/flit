using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Camaras;

/// <summary>
/// DP 2.0 (S3.5): cada día baja el registro público de cámaras autorizadas y reemplaza la copia entera. Una carga que no convence no toca la
/// copia: queda anotada con su motivo, y si pasan <see cref="ReglasCamaras.DiasDeUso"/> días sin una buena, los argumentos I y J dejan de usarse.
/// </summary>
internal sealed partial class CargaRegistroCamaras(ComparendosDb db, IHttpClientFactory http, IConfiguration configuration, Reloj reloj, ILogger<CargaRegistroCamaras> logger) : IEjecutorTrabajo
{
    public const string ClienteHttp = "registro-camaras";
    public const string Url = "https://fotodeteccion.ansv.gov.co/data/sast.json";

    /// <summary>Las que tenía el registro el 2026-12-23. Las vencidas no se borran, así que solo puede crecer.</summary>
    internal const int UbicacionesConocidas = 1342;

    /// <summary>Los organismos nuestros que ese día tenían ubicaciones: 74 municipales y 57 departamentales.</summary>
    internal const int OrganismosConocidos = 131;

    /// <summary>El 95 % de las conocidas: que retiren unas pocas no deja la primera carga bloqueada. Los organismos sí se piden completos.</summary>
    internal const int MinimoPrimeraCarga = (UbicacionesConocidas * 95 / 100) + 1;

    public bool Atiende(TipoTrabajo tipo) => tipo == TipoTrabajo.RegistroCamaras;

    public async Task EjecutarAsync(SolicitudTrabajo solicitud, CancellationToken ct)
    {
        var resultado = await CargarAsync(ct).ConfigureAwait(false) is { Aceptada: false } ? ResultadoCiclo.Fallido : ResultadoCiclo.Exitoso;
        await db.TrabajosProgramados.Where(t => t.Tipo == TipoTrabajo.RegistroCamaras)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UltimoResultado, resultado), CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Vacío = otra copia del servicio la está haciendo.</summary>
    internal async Task<CamaraCarga?> CargarAsync(CancellationToken ct)
    {
        (DateTimeOffset Corte, IReadOnlyList<CamaraAutorizada> Camaras)? leido = null;
        string? falla = null;
        try
        {
            leido = LectorRegistro.Leer(await http.CreateClient(ClienteHttp).GetByteArrayAsync(new Uri(configuration["Comparendos:Camaras:Url"] ?? Url), ct).ConfigureAwait(false), reloj.Ahora);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or FormatException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            LogFallo(logger, ex);
            falla = ex is FormatException ? ex.Message : ex is JsonException ? "El archivo no se pudo leer." : "No se pudo descargar el registro.";
        }

        // La descarga va por fuera: la transacción solo guarda.
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            if (!(await db.Database.SqlQueryRaw<bool>("SELECT pg_try_advisory_xact_lock(hashtextextended('comparendos.registro_camaras', 0)) AS \"Value\"").ToListAsync(ct).ConfigureAwait(false))[0])
                return null;
            var carga = new CamaraCarga { Id = Guid.CreateVersion7(), Corte = leido?.Corte, CargadaEn = reloj.Ahora, Ubicaciones = leido?.Camaras.Count ?? 0, Detalle = falla };
            if (leido is { } nuevo)
            {
                await RelacionarOrganismosAsync(ct).ConfigureAwait(false);
                var motivo = await MotivoDeRechazoAsync(nuevo.Corte, nuevo.Camaras, ct).ConfigureAwait(false);
                carga.Aceptada = motivo is null;
                carga.Detalle = motivo is { Length: > 500 } ? $"{motivo[..499]}…" : motivo;
                if (carga.Aceptada)
                {
                    await db.CamarasAutorizadas.ExecuteDeleteAsync(ct).ConfigureAwait(false);
                    db.CamarasAutorizadas.AddRange(nuevo.Camaras);
                }
            }

            db.CamaraCargas.Add(carga);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            LogCarga(logger, carga.Aceptada, carga.Ubicaciones, carga.Detalle);
            return carga;
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Un archivo incompleto, o un nombre que el registro escriba distinto, haría decir en una carta que un organismo no figura.
    /// </summary>
    private async Task<string?> MotivoDeRechazoAsync(DateTimeOffset corte, IReadOnlyList<CamaraAutorizada> nuevas, CancellationToken ct)
    {
        var anterior = await db.CamaraCargas.AsNoTracking().Where(c => c.Aceptada).OrderByDescending(c => c.CargadaEn).Select(c => c.Corte).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (corte < anterior)
            return "El archivo es más viejo que la copia guardada.";
        var guardadas = await db.CamarasAutorizadas.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        var primera = guardadas.Count == 0;
        var esperadas = primera ? MinimoPrimeraCarga : Math.Max(guardadas.Count, UbicacionesConocidas);
        if (nuevas.Count < (primera ? esperadas : esperadas / 2))
            return $"El archivo trae {nuevas.Count} ubicaciones y se esperaban {(primera ? "al menos" : "cerca de")} {esperadas}.";
        if (primera)
        {
            // Sin una copia no se ve quién desaparece: se cuenta cuántos organismos aparecen. Sobre la lista del sistema, porque el catálogo cambia por ambiente.
            var aparecen = OrganismosDelRegistro.Filas.Count(f => ReglasCamaras.De([.. f], nuevas).Count > 0);
            return aparecen >= OrganismosConocidos ? null : $"El archivo trae ubicaciones de {aparecen} organismos y se esperaban al menos {OrganismosConocidos}.";
        }

        var nombres = await db.OrganismosTransito.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Nombre, ct).ConfigureAwait(false);
        var perdidos = (await db.OrganismosCamara.AsNoTracking().ToListAsync(ct).ConfigureAwait(false)).GroupBy(o => o.OrganismoTransitoId)
            .Where(g => ReglasCamaras.De([.. g], guardadas).Count > 0 && ReglasCamaras.De([.. g], nuevas).Count == 0)
            .Select(g => nombres[g.Key]).Order(StringComparer.Ordinal).ToList();
        return perdidos.Count == 0 ? null : $"Desaparecen todas las ubicaciones de: {string.Join(", ", perdidos)}.";
    }

    /// <summary>Pone al día la correspondencia que trae el sistema. Un organismo que ajustó una persona no se toca.</summary>
    private async Task RelacionarOrganismosAsync(CancellationToken ct)
    {
        var organismos = await db.OrganismosTransito.AsNoTracking().Select(o => new { o.Id, o.Codigo }).ToListAsync(ct).ConfigureAwait(false);
        var actuales = (await db.OrganismosCamara.ToListAsync(ct).ConfigureAwait(false)).ToLookup(o => o.OrganismoTransitoId);
        foreach (var o in organismos.Where(o => actuales[o.Id].All(x => x.Origen == OrganismosDelRegistro.Origen)))
        {
            var debidas = OrganismosDelRegistro.Filas[o.Codigo.Trim()].ToList();
            db.OrganismosCamara.RemoveRange(actuales[o.Id].Where(x => !debidas.Any(d => Igual(d, x))));
            db.OrganismosCamara.AddRange(debidas.Where(d => !actuales[o.Id].Any(x => Igual(d, x))).Select(d => new OrganismoCamara
            {
                Id = Guid.CreateVersion7(), OrganismoTransitoId = o.Id, Departamento = d.Departamento, Municipio = d.Municipio, Solicitante = d.Solicitante, Origen = d.Origen,
            }));
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        static bool Igual(OrganismoCamara a, OrganismoCamara b) => (a.Departamento, a.Municipio, a.Solicitante) == (b.Departamento, b.Municipio, b.Solicitante);
    }

    [LoggerMessage(EventId = 7351, Level = LogLevel.Warning, Message = "Registro de cámaras: no se pudo traer")]
    private static partial void LogFallo(ILogger logger, Exception ex);

    [LoggerMessage(EventId = 7352, Level = LogLevel.Information, Message = "Registro de cámaras: aceptada {Aceptada}, {Ubicaciones} ubicaciones. {Detalle}")]
    private static partial void LogCarga(ILogger logger, bool aceptada, int ubicaciones, string? detalle);
}
