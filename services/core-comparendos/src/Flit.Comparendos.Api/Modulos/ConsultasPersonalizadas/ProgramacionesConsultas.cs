using System.Globalization;
using Flit.Comparendos.Api.Modulos.Catalogos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Tiempo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;

/// <summary>Cuerpo de <c>POST /programaciones</c> (CONTRATO §4). <see cref="Hora"/> en «HH:mm» de Colombia.</summary>
public sealed record GuardarProgramacionRequest(
    Guid? Id,
    Guid ConsultaId,
    string? Periodicidad,
    int? DiaSemana,
    int? DiaMes,
    string? Hora,
    IReadOnlyList<string>? Destinatarios,
    bool Activa = true,
    IReadOnlyList<string>? Cc = null,
    IReadOnlyList<int>? DiasSemana = null,
    string? Asunto = null,
    string? Cuerpo = null,
    bool AdjuntarExcel = true); // se acepta por compatibilidad y se ignora: el Excel va siempre adjunto

/// <summary>
/// Una programación tal como la ve la UI. <see cref="DiaSemana"/> es ISO (1 = lunes … 7 = domingo) y se conserva por
/// compatibilidad (es el primero de <see cref="DiasSemana"/>).
/// <see cref="UltimoResultado"/> va en términos de negocio («Enviado a 3 destinatarios»).
/// </summary>
public sealed record ConsultaProgramadaDto(
    Guid Id,
    Guid ConsultaId,
    string ConsultaNombre,
    string Periodicidad,
    int? DiaSemana,
    int? DiaMes,
    string Hora,
    IReadOnlyList<string> Destinatarios,
    bool Activa,
    DateTimeOffset? UltimaEjecucion,
    DateTimeOffset? ProximaEjecucion,
    string? UltimoResultado,
    IReadOnlyList<string> Cc,
    IReadOnlyList<int> DiasSemana,
    string? Asunto,
    string? Cuerpo,
    bool AdjuntarExcel,
    string? ProgramadoPor = null);

/// <summary>El pedido ya validado y en forma canónica (lo que se guarda).</summary>
public sealed record ProgramacionValida(
    string Periodicidad,
    int? DiaSemana,
    IReadOnlyList<int> DiasSemana,
    int? DiaMes,
    TimeOnly Hora,
    List<string> Destinatarios,
    List<string> Cc,
    string? Asunto,
    string? Cuerpo,
    bool AdjuntarExcel);

/// <summary>Reglas de la programación por correo de una consulta guardada (Reportes 2.0, ronda 2).</summary>
public static class Programaciones
{
    public const string Semanal = "semanal";
    public const string Mensual = "mensual";
    /// <summary>Igual que la programación de reportes de Trámites.</summary>
    public const int MaxDestinatarios = 10;
    public const int MaxPorEmpresa = 50;
    public const int MaxCc = 10;
    public const int MaxAsunto = 200;

    /// <summary>
    /// El siguiente instante (UTC) estrictamente después de <paramref name="ahora"/> que cae en el día y la hora de
    /// Colombia de la programación. <paramref name="diaSemana"/> es ISO (1 = lunes … 7 = domingo); en .NET el domingo es 0.
    /// </summary>
    public static DateTimeOffset Proxima(string periodicidad, int? diaSemana, int? diaMes, TimeOnly hora, DateTimeOffset ahora)
    {
        var local = ColombiaTime.From(ahora);
        var hoy = DateOnly.FromDateTime(local.DateTime);
        DateTimeOffset En(DateOnly dia) => new DateTimeOffset(dia.ToDateTime(hora), ColombiaTime.Offset).ToUniversalTime();

        if (periodicidad == Semanal)
        {
            var objetivo = (DayOfWeek)((diaSemana ?? 1) % 7);
            var dias = ((int)objetivo - (int)hoy.DayOfWeek + 7) % 7;
            var candidato = En(hoy.AddDays(dias));
            return candidato > ahora ? candidato : En(hoy.AddDays(dias + 7));
        }

        var dia = Math.Clamp(diaMes ?? 1, 1, 28);
        var esteMes = En(new DateOnly(hoy.Year, hoy.Month, dia));
        if (esteMes > ahora)
            return esteMes;
        var siguiente = new DateOnly(hoy.Year, hoy.Month, 1).AddMonths(1);
        return En(new DateOnly(siguiente.Year, siguiente.Month, dia));
    }

    /// <summary>Con varios días de la semana: el más próximo de todos. En mensual, igual que la de un solo día.</summary>
    public static DateTimeOffset ProximaConDias(string periodicidad, IReadOnlyList<int> diasSemana, int? diaMes, TimeOnly hora, DateTimeOffset ahora) =>
        periodicidad == Semanal && diasSemana.Count > 0
            ? diasSemana.Select(d => Proxima(periodicidad, d, diaMes, hora, ahora)).Min()
            : Proxima(periodicidad, (int?)null, diaMes, hora, ahora);

    /// <summary>La próxima ejecución de una programación guardada (usa sus varios días si los tiene).</summary>
    public static DateTimeOffset Proxima(ConsultaProgramada p, DateTimeOffset ahora) =>
        p.Periodicidad == Semanal && p.DiasSemana.Count == 0
            ? Proxima(p.Periodicidad, p.DiaSemana, p.DiaMes, p.Hora, ahora)
            : ProximaConDias(p.Periodicidad, p.DiasSemana, p.DiaMes, p.Hora, ahora);

    /// <summary>Valida y deja el pedido en forma canónica. 422 <c>PROGRAMACION_INVALIDA</c> con un mensaje que nombra el problema.</summary>
    public static ProgramacionValida Validar(GuardarProgramacionRequest? p)
    {
        if (p is null)
            throw Invalida("Falta la programación.");
        var periodicidad = p.Periodicidad?.Trim().ToLowerInvariant();
        List<int> dias = [];
        switch (periodicidad)
        {
            case Semanal:
                // diaSemana suelto se sigue aceptando: es [diaSemana].
                IReadOnlyList<int> pedidos = p.DiasSemana is { Count: > 0 } varios ? varios : p.DiaSemana is { } uno ? new[] { uno } : Array.Empty<int>();
                if (pedidos.Count == 0 || pedidos.Any(d => d is < 1 or > 7) || p.DiaMes is not null)
                    throw Invalida("Una programación semanal lleva los días de la semana (1 = lunes … 7 = domingo) y no el día del mes.");
                dias = pedidos.Distinct().Order().ToList();
                break;
            case Mensual when p.DiaMes is not (>= 1 and <= 28) || p.DiaSemana is not null || p.DiasSemana is { Count: > 0 }:
                throw Invalida("Una programación mensual lleva el día del mes (del 1 al 28) y no el día de la semana.");
            case Mensual:
                break;
            default:
                throw Invalida("La periodicidad es «semanal» o «mensual».");
        }

        if (!TimeOnly.TryParseExact(p.Hora?.Trim(), ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var hora))
            throw Invalida("La hora va en formato HH:mm (hora de Colombia).");
        var destinatarios = CatalogosEndpoints.NormalizarCorreos(p.Destinatarios ?? []);
        if (destinatarios.Count == 0)
            throw Invalida("Agrega al menos un destinatario.");
        if (destinatarios.Count > MaxDestinatarios)
            throw Invalida($"Se puede enviar a {MaxDestinatarios} destinatarios como máximo.");
        // Quien ya va en «Para» no se repite en copia.
        var cc = CatalogosEndpoints.NormalizarCorreos(p.Cc ?? []).Where(c => !destinatarios.Contains(c)).ToList();
        if (cc.Count > MaxCc)
            throw Invalida($"Se puede enviar con copia a {MaxCc} correos como máximo.");
        var asunto = CuerpoCorreo.LimpiarAsunto(p.Asunto);
        if (asunto is { Length: > MaxAsunto })
            throw Invalida($"El asunto admite hasta {MaxAsunto} caracteres.");
        var cuerpo = string.IsNullOrWhiteSpace(p.Cuerpo) ? null : p.Cuerpo;
        if (cuerpo is { Length: > CuerpoCorreo.MaxCuerpo })
            throw Invalida($"El cuerpo admite hasta {CuerpoCorreo.MaxCuerpo:N0} caracteres.".Replace(',', '.'));
        return new ProgramacionValida(periodicidad, dias.Count > 0 ? dias[0] : null, dias, p.DiaMes, new TimeOnly(hora.Hour, hora.Minute),
            destinatarios, cc, asunto, cuerpo, AdjuntarExcel: true);
    }

    private static ReglaException Invalida(string mensaje) => new("PROGRAMACION_INVALIDA", mensaje);

    public static ConsultaProgramadaDto Dto(ConsultaProgramada p, string consultaNombre, string? programadoPor = null) => new(
        p.Id, p.ConsultaId, consultaNombre, p.Periodicidad, p.DiaSemana, p.DiaMes, p.Hora.ToString("HH:mm", CultureInfo.InvariantCulture),
        p.Destinatarios, p.Activa, p.UltimaEjecucion, p.ProximaEjecucion, p.UltimoResultado,
        p.Cc, DiasDe(p), p.Asunto, p.Cuerpo, AdjuntarExcel: true, programadoPor);

    /// <summary>Una fila anterior al Frente 7 solo tiene <c>dia_semana</c>: se lee como [diaSemana].</summary>
    public static IReadOnlyList<int> DiasDe(ConsultaProgramada p) =>
        p.DiasSemana.Count > 0 ? p.DiasSemana : p.DiaSemana is { } d && p.Periodicidad == Semanal ? [d] : [];
}

/// <summary>Las programaciones de una empresa: solo sobre consultas guardadas de la empresa, nunca sobre una de fábrica.</summary>
public sealed class RepositorioProgramaciones(ComparendosDb db, Reloj reloj)
{
    /// <summary>
    /// Los envíos de la empresa que <paramref name="quienMira"/> ve: el SuperAdmin (con la empresa elegida) todos; un usuario solo los
    /// suyos. Nadie ve los de otra empresa: todo se acota por <paramref name="tenant"/>.
    /// </summary>
    public async Task<IReadOnlyList<ConsultaProgramadaDto>> ListarAsync(Guid tenant, Guid quienMira, bool esSuperAdmin, CancellationToken ct)
    {
        var filas = await (from p in db.ConsultasProgramadas.AsNoTracking()
                           join q in db.ConsultasGuardadas.AsNoTracking() on p.ConsultaId equals q.Id
                           where p.TenantId == tenant
                           orderby q.Nombre, p.CreadoEn
                           select new { p, q.Nombre }).ToListAsync(ct).ConfigureAwait(false);
        var origen = await ProgramacionesDeFlit.OrigenAsync(db, tenant, filas.Select(x => x.p).ToList(), ct).ConfigureAwait(false);
        return filas.Where(x => esSuperAdmin || x.p.CreadoPor == quienMira)
            .Select(x => Programaciones.Dto(x.p, x.Nombre, ProgramacionesDeFlit.ProgramadoPor(x.p, quienMira, origen[x.p.Id]))).ToList();
    }

    /// <summary>Si <paramref name="quien"/> puede usar la programación (vista previa con su corte, «Enviar ahora»): el SuperAdmin las de la empresa; un usuario solo las suyas (las que armó FLIT las gestiona solo FLIT). Si no, null.</summary>
    public static async Task<ConsultaProgramada?> ParaUsarAsync(ComparendosDb db, Guid tenant, Guid id, Guid quien, bool esSuperAdmin, CancellationToken ct)
    {
        var p = await db.ConsultasProgramadas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenant, ct).ConfigureAwait(false);
        return p is null || esSuperAdmin || p.CreadoPor == quien ? p : null;
    }

    /// <param name="esSuperAdmin">El SuperAdmin de FLIT que programa POR la empresa <paramref name="tenant"/> (la de <c>?empresa=</c>): edita cualquier envío de ESA empresa. La empresa de un envío existente nunca cambia.</param>
    /// <param name="auditoria">Se anota en el MISMO guardado que la programación: nunca queda una sin su marca de quién la hizo.</param>
    public async Task<ConsultaProgramadaDto> GuardarAsync(Guid tenant, Guid usuario, GuardarProgramacionRequest pedido, CancellationToken ct, bool esSuperAdmin = false, Auditoria? auditoria = null)
    {
        var valida = Programaciones.Validar(pedido);
        var consulta = await db.ConsultasGuardadas.AsNoTracking().FirstOrDefaultAsync(q => q.Id == pedido.ConsultaId, ct).ConfigureAwait(false);

        ConsultaProgramada? p = null;
        // Solo su dueño la edita (el SuperAdmin, las de la empresa que eligió): con el id de otro usuario de la empresa, la
        // reasignaría y le cambiaría el envío sin saberlo. Con el id de otra empresa responde igual que si no existiera.
        if (pedido.Id is { } id)
            p = await db.ConsultasProgramadas.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenant && (esSuperAdmin || x.CreadoPor == usuario), ct).ConfigureAwait(false)
                ?? throw ReglaException.NoEncontrado("La programación");

        // Una guardada es de su usuario (/saved solo le muestra las suyas): programar la de otro haría que sus cambios o su
        // borrado le cambiaran o le quitaran el envío sin saberlo. Siempre de la MISMA empresa del envío. Editando, el SuperAdmin
        // puede dejar la consulta que el envío ya tenía aunque sea de otro usuario de esa empresa.
        // Una consulta guardada sin empresa (las de «todas las empresas» del SuperAdmin) sirve para analizar, no para programar.
        if (consulta is { DeFabrica: false, TenantId: null })
            throw new ReglaException("PROGRAMACION_INVALIDA", "Elige una empresa para programar el envío.");
        var heredada = esSuperAdmin && p is not null && consulta is not null && p.ConsultaId == consulta.Id;
        if (consulta is null || consulta.DeFabrica || consulta.TenantId != tenant || (consulta.UsuarioId != usuario && !heredada))
            throw new ReglaException("PROGRAMACION_INVALIDA", consulta?.DeFabrica == true
                ? "Las consultas de fábrica no se programan: guarda una copia y prográmala."
                : "Solo se programan tus propias consultas guardadas.");

        if (p is null)
        {
            if (await db.ConsultasProgramadas.CountAsync(x => x.TenantId == tenant, ct).ConfigureAwait(false) >= Programaciones.MaxPorEmpresa)
                throw new ReglaException("LIMITE_PROGRAMACIONES", $"La empresa ya tiene {Programaciones.MaxPorEmpresa} envíos programados. Borra alguno para programar otro.", StatusCodes.Status409Conflict);
            p = new ConsultaProgramada { Id = Guid.CreateVersion7(), TenantId = tenant, CreadoPor = usuario, CreadoEn = reloj.Ahora };
            db.ConsultasProgramadas.Add(p);
        }

        // El dueño del envío (a quien se le verifica el permiso antes de cada envío) es quien lo creó y no cambia al editar: si el
        // SuperAdmin edita el de un usuario de la empresa, sigue siendo de ese usuario.
        // Otra consulta es otro corte: lo «ya enviado» de una no dice nada de la otra.
        if (p.ConsultaId != consulta.Id)
            p.UltimoCorte = null;
        (p.ConsultaId, p.Periodicidad, p.DiaSemana, p.DiasSemana, p.DiaMes, p.Hora, p.Destinatarios, p.Cc, p.Asunto, p.Cuerpo, p.AdjuntarExcel, p.Activa) =
            (consulta.Id, valida.Periodicidad, valida.DiaSemana, [.. valida.DiasSemana], valida.DiaMes, valida.Hora, valida.Destinatarios, valida.Cc,
                valida.Asunto, valida.Cuerpo, valida.AdjuntarExcel, pedido.Activa);
        p.ProximaEjecucion = p.Activa ? Programaciones.Proxima(p, reloj.Ahora) : null;
        // La auditoría (quién la creó o editó, y si fue el SuperAdmin) va en este mismo SaveChanges. El Id ya existe (CreateVersion7).
        auditoria?.Registrar(tenant, ProgramacionesDeFlit.Entidad, p.Id, pedido.Id is null ? ProgramacionesDeFlit.Crear : ProgramacionesDeFlit.Actualizar,
            ProgramacionesDeFlit.Cambios(esSuperAdmin, "programacion", $"{p.Periodicidad} {string.Join(',', Programaciones.DiasDe(p))} {p.Hora.ToString("HH:mm", CultureInfo.InvariantCulture)}".Replace("  ", " ").Trim()));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Programaciones.Dto(p, consulta.Nombre);
    }

    /// <summary>Solo su dueño la borra (el SuperAdmin, las de la empresa que eligió); la de otro usuario o la de otra empresa responde igual que una que no existe.</summary>
    public async Task BorrarAsync(Guid tenant, Guid usuario, Guid id, CancellationToken ct, bool esSuperAdmin = false)
    {
        var borradas = await db.ConsultasProgramadas.Where(x => x.Id == id && x.TenantId == tenant && (esSuperAdmin || x.CreadoPor == usuario))
            .ExecuteDeleteAsync(ct).ConfigureAwait(false);
        if (borradas == 0)
            throw ReglaException.NoEncontrado("La programación");
    }
}
