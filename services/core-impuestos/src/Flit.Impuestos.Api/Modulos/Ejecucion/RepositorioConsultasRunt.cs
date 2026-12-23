using System.Security.Cryptography;
using System.Text.Json;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Ejecucion;

/// <summary>
/// Lo que se guarda cifrado de una consulta al RUNT (ADR-0098, formato <see cref="FormatoActual"/>): el <see cref="DatosRunt"/>
/// completo, campo por campo, con su número de formato. Solo vive en memoria al cifrar o descifrar; <see cref="ToString"/> no
/// imprime ningún dato.
/// </summary>
/// <example>
/// <code>
/// var json = JsonSerializer.Serialize(DatosRuntGuardados.De(datos));
/// var datos = JsonSerializer.Deserialize&lt;DatosRuntGuardados&gt;(json)!.ADatosRunt();
/// </code>
/// </example>
public sealed record DatosRuntGuardados(
    int Formato,
    string? TipoDocumento,
    string? NumeroDocumento,
    string? NombrePropietario,
    string? Modelo,
    string? Marca,
    string? OrganismoNombre,
    string? Correo,
    string? Telefono,
    string? DireccionDepartamento,
    string? DireccionCiudad,
    string? Direccion,
    string? TipoServicio,
    string? Cuerpo = null,
    string? Marcador = null)
{
    /// <summary>Marcador de una consulta cuyo JSON completo no se pudo formatear (C7).</summary>
    public const string CuerpoNoDisponible = "cuerpo_no_disponible";

    /// <summary>Formato vigente: el mismo número que <see cref="ConsultaRuntGuardada.FormatoActual"/>.</summary>
    public const int FormatoActual = ConsultaRuntGuardada.FormatoActual;

    public static DatosRuntGuardados De(DatosRunt datos, string? cuerpo = null)
    {
        ArgumentNullException.ThrowIfNull(datos);
        return new DatosRuntGuardados(
            FormatoActual, datos.TipoDocumento, datos.NumeroDocumento, datos.NombrePropietario, datos.Modelo, datos.Marca, datos.OrganismoNombre,
            datos.Correo, datos.Telefono, datos.DireccionDepartamento, datos.DireccionCiudad, datos.Direccion, datos.TipoServicio, cuerpo,
            cuerpo is null ? CuerpoNoDisponible : null);
    }

    public DatosRunt ADatosRunt() => new(
        TipoDocumento, NumeroDocumento, NombrePropietario, Modelo, Marca, OrganismoNombre, Correo, Telefono, DireccionDepartamento, DireccionCiudad,
        Direccion, TipoServicio);

    public override string ToString() => $"DatosRuntGuardados {{ Formato = {Formato}, [REDACTADO: PII] }}";
}

/// <summary>
/// La respuesta del RUNT para una placa y, si fue <see cref="ConsultaRunt.Encontrado"/>, el id de la fila de
/// <c>impuestos.consultas_runt</c> que la guarda. <see cref="Reutilizada"/> si salió de la consulta del día sin llamar al RUNT.
/// </summary>
public sealed record ConsultaRuntDelDia(ConsultaRunt Consulta, Guid? ConsultaRuntId, bool Reutilizada);

/// <summary>
/// Consulta del RUNT del día (ADR-0098). Antes de llamar a <see cref="IClienteRunt"/> busca la consulta más reciente de la MISMA
/// compañía y la MISMA placa cuyo <c>dia_consulta</c> sea hoy en <c>America/Bogota</c> (con <see cref="TimeProvider"/>; si la zona no
/// resuelve, el desfase fijo −05:00, porque Colombia no tiene horario de verano). Si la encuentra y la descifra, la devuelve sin
/// llamar al RUNT. Si no hay, si se pide <c>forzarConsulta</c> (relanzar un <c>DATOS_INCOMPLETOS</c>) o la fila no se descifra
/// (aviso sin datos), consulta el RUNT; un <see cref="ConsultaRunt.Encontrado"/> se guarda cifrado con
/// <see cref="IProteccionImpuestos.ProtegerPii"/> (<c>impuestos.pii.v1</c>, el mismo de <c>propietario_nombre_cifrado</c>) en su propio
/// contexto, que se confirma ya, y pasa a ser la consulta del día. <see cref="ConsultaRunt.NoEncontrado"/> y
/// <see cref="ConsultaRunt.Transitorio"/> no se guardan. El contexto lleva la compañía fijada: el reuso nunca cruza compañías.
/// Logs: solo ids (compañía y consulta), nunca la placa ni los datos.
/// </summary>
/// <example>
/// <code>
/// var r = await repositorio.ObtenerAsync(empresa, item.Placa, forzarConsulta: false, ct);
/// if (r.Consulta is ConsultaRunt.Encontrado e) { item.ConsultaRuntId = r.ConsultaRuntId; }
/// </code>
/// </example>
public sealed partial class RepositorioConsultasRunt(
    AlmacenCredenciales almacen, IClienteRunt runt, IProteccionImpuestos proteccion, TimeProvider reloj, ILogger<RepositorioConsultasRunt> log)
{
    /// <summary>Texto fijo del log del reuso (las pruebas lo buscan).</summary>
    public const string MarcaLogReuso = "reutiliza la consulta RUNT del día";

    /// <summary>Zona del día calendario del reuso.</summary>
    public const string ZonaColombia = "America/Bogota";

    private static readonly TimeSpan DesfaseColombia = TimeSpan.FromHours(-5);

    private static readonly TimeZoneInfo? Zona = TimeZoneInfo.TryFindSystemTimeZoneById(ZonaColombia, out var zona) ? zona : null;

    /// <summary>Día calendario de <paramref name="instante"/> en Colombia (la llave <c>dia_consulta</c>).</summary>
    public static DateOnly DiaEnColombia(DateTimeOffset instante)
    {
        var local = Zona is null ? instante.ToOffset(DesfaseColombia) : TimeZoneInfo.ConvertTime(instante, Zona);
        return DateOnly.FromDateTime(local.DateTime);
    }

    public async Task<ConsultaRuntDelDia> ObtenerAsync(Guid tenant, string placa, bool forzarConsulta, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(placa);
        await using var db = almacen.ContextoDe(tenant);
        if (!forzarConsulta && await DelDiaAsync(db, tenant, placa, ct).ConfigureAwait(false) is { } guardada)
            return guardada;

        var consulta = await runt.ConsultarPorPlacaAsync(tenant, placa, ct).ConfigureAwait(false);
        if (consulta is not ConsultaRunt.Encontrado encontrado)
            return new ConsultaRuntDelDia(consulta, null, false);

        var ahora = reloj.GetUtcNow();
        var fila = new ConsultaRuntGuardada
        {
            TenantId = tenant,
            Placa = placa,
            ConsultadoEn = ahora,
            DiaConsulta = DiaEnColombia(ahora),
            DatosCifrado = proteccion.ProtegerPii(JsonSerializer.Serialize(DatosRuntGuardados.De(encontrado.Datos, encontrado.CuerpoCompleto))),
            Formato = ConsultaRuntGuardada.FormatoActual,
        };
        db.Add(fila);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        Guardada(log, tenant, fila.Id, forzarConsulta);
        if (encontrado.CuerpoNoFormateado)
            CuerpoNoFormateado(log, tenant, fila.Id);
        return new ConsultaRuntDelDia(consulta, fila.Id, false);
    }

    /// <summary>La consulta más reciente de hoy en Colombia para la compañía y la placa, descifrada; null si no hay o no se descifra.</summary>
    private async Task<ConsultaRuntDelDia?> DelDiaAsync(ImpuestosDb db, Guid tenant, string placa, CancellationToken ct)
    {
        var hoy = DiaEnColombia(reloj.GetUtcNow());
        var fila = await db.Set<ConsultaRuntGuardada>().AsNoTracking()
            .Where(c => c.TenantId == tenant && c.Placa == placa && c.DiaConsulta == hoy)
            .OrderByDescending(c => c.ConsultadoEn).ThenByDescending(c => c.Id)
            .Select(c => new { c.Id, c.DatosCifrado, c.Formato })
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (fila is null)
            return null;

        DatosRuntGuardados? datos = null;
        try
        {
            if (fila.Formato == ConsultaRuntGuardada.FormatoActual)
                datos = JsonSerializer.Deserialize<DatosRuntGuardados>(proteccion.DesprotegerPii(fila.DatosCifrado));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            datos = null;
        }

        if (datos is null || datos.Formato != DatosRuntGuardados.FormatoActual)
        {
            Ilegible(log, tenant, fila.Id);
            return null;
        }

        Reutilizada(log, tenant, fila.Id);
        return new ConsultaRuntDelDia(new ConsultaRunt.Encontrado(datos.ADatosRunt()) { CuerpoCompleto = datos.Cuerpo }, fila.Id, true);
    }

    /// <summary>C7: evento <c>runt_cuerpo_no_formateado</c>; solo ids, nunca la placa ni los datos.</summary>
    [LoggerMessage(Level = LogLevel.Warning, Message = "Evento runt_cuerpo_no_formateado: la compañía {Empresa}, consulta {ConsultaId}; se guarda el marcador cuerpo_no_disponible.")]
    private static partial void CuerpoNoFormateado(ILogger logger, Guid empresa, Guid consultaId);

    [LoggerMessage(Level = LogLevel.Information, Message = "RUNT: la compañía {Empresa} " + MarcaLogReuso + " {ConsultaId}; no se llama al RUNT.")]
    private static partial void Reutilizada(ILogger logger, Guid empresa, Guid consultaId);

    [LoggerMessage(Level = LogLevel.Information, Message = "RUNT: la compañía {Empresa} guardó la consulta {ConsultaId} (forzada: {Forzada}).")]
    private static partial void Guardada(ILogger logger, Guid empresa, Guid consultaId, bool forzada);

    [LoggerMessage(Level = LogLevel.Warning, Message = "RUNT: la consulta del día {ConsultaId} de la compañía {Empresa} no se pudo descifrar; se consulta el RUNT.")]
    private static partial void Ilegible(ILogger logger, Guid empresa, Guid consultaId);
}
