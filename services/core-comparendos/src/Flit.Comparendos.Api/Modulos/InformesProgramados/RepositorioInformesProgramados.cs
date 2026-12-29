using System.Globalization;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.InformesProgramados;

/// <summary>
/// Los informes programados de una empresa. Todo se acota por el tenant que resolvió el endpoint. Misma visibilidad que los envíos
/// del Frente 7: un usuario ve y opera los suyos; el SuperAdmin, con la empresa elegida, todos los de esa empresa.
/// Cada repositorio trabaja un solo <paramref name="tipo"/>: por las rutas del informe gerencial no se ve ni se toca un seguimiento.
/// </summary>
public sealed class RepositorioInformesProgramados(ComparendosDb db, Reloj reloj, string tipo = InformeProgramado.Gerencial)
{
    /// <summary>Entidad en la auditoría. La marca <c>por_superadmin</c> y las acciones son las de <see cref="ProgramacionesDeFlit"/>.</summary>
    public const string Entidad = "informe_programado";

    /// <summary>La de los seguimientos. Aparte, para que cada uno tenga su cupo de «enviar ahora».</summary>
    public const string EntidadSeguimiento = "seguimiento_programado";

    internal static string EntidadDe(string tipo) => tipo == InformeProgramado.Seguimiento ? EntidadSeguimiento : Entidad;

    /// <summary>La empresa ve su auditoría: la del seguimiento se anota como interna de FLIT, sin empresa.</summary>
    internal static Guid? EmpresaDeAuditoria(string tipo, Guid tenant) => tipo == InformeProgramado.Seguimiento ? null : tenant;

    /// <summary>Acción con la que se anota cómo terminó un «enviar ahora». El cupo lo consume la fila ENVIAR_AHORA, que se escribe antes.</summary>
    public const string ResultadoEnvioAhora = "ENVIO_RESULTADO";

    /// <summary>
    /// Corre <paramref name="accion"/> en una transacción con un candado de la empresa: los topes por empresa (10 informes, 20 envíos
    /// inmediatos por hora) son «contar y luego escribir», y sin turno N peticiones a la vez leen el mismo conteo y pasan todas.
    /// La estrategia de reintentos puede repetir la acción: arranca siempre con el contexto limpio.
    /// </summary>
    internal static Task<T> EnTurnoAsync<T>(ComparendosDb db, Guid tenant, Func<Task<T>> accion, CancellationToken ct, string tipo = InformeProgramado.Gerencial) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            var candado = $"{EntidadDe(tipo)}:{EmpresaDeAuditoria(tipo, tenant)}";
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({candado}, 0))", ct).ConfigureAwait(false);
            var resultado = await accion().ConfigureAwait(false);
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return resultado;
        });

    public async Task<IReadOnlyList<InformeProgramadoDto>> ListarAsync(Guid tenant, Guid quienMira, bool esSuperAdmin, CancellationToken ct)
    {
        var filas = await db.InformesProgramados.AsNoTracking()
            .Where(p => p.TenantId == tenant && p.Tipo == tipo && (esSuperAdmin || p.CreadoPor == quienMira))
            .OrderBy(p => p.CreadoEn).ToListAsync(ct).ConfigureAwait(false);
        var origen = await OrigenAsync(db, tenant, filas, ct, tipo).ConfigureAwait(false);
        return filas.Select(p => ReglasInformes.Dto(p, p.CreadoPor == quienMira ? null : origen[p.Id].Nombre)).ToList();
    }

    /// <summary>El informe, si es de <paramref name="tenant"/> y <paramref name="quien"/> puede usarlo; si no, null (igual que si no existiera).</summary>
    public Task<InformeProgramado?> ParaUsarAsync(Guid tenant, Guid id, Guid quien, bool esSuperAdmin, CancellationToken ct) =>
        db.InformesProgramados.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenant && x.Tipo == tipo && (esSuperAdmin || x.CreadoPor == quien), ct);

    public Task<InformeProgramadoDto> GuardarAsync(Guid tenant, Guid usuario, GuardarInformeProgramadoRequest? pedido, bool esSuperAdmin, Auditoria auditoria, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(auditoria);
        var valida = ReglasInformes.Validar(pedido, tipo);
        return EnTurnoAsync(db, tenant, () => GuardarEnTurnoAsync(tenant, usuario, pedido, valida, esSuperAdmin, auditoria, ct), ct, tipo);
    }

    private async Task<InformeProgramadoDto> GuardarEnTurnoAsync(Guid tenant, Guid usuario, GuardarInformeProgramadoRequest? pedido, ProgramacionValida valida, bool esSuperAdmin, Auditoria auditoria, CancellationToken ct)
    {
        var alta = pedido!.Id is null;
        InformeProgramado p;
        if (pedido.Id is { } id)
        {
            p = await db.InformesProgramados.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenant && x.Tipo == tipo && (esSuperAdmin || x.CreadoPor == usuario), ct).ConfigureAwait(false)
                ?? throw ReglaException.NoEncontrado("La programación");
        }
        else
        {
            // El SuperAdmin no pasa por Capacidades: sin esto, un ?empresa= cualquiera dejaría programaciones de una empresa que no existe.
            if (!await db.ConfiguracionesEmpresa.AnyAsync(e => e.TenantId == tenant, ct).ConfigureAwait(false))
                throw ReglaException.NoEncontrado("La empresa");
            if (await db.InformesProgramados.CountAsync(x => x.TenantId == tenant && x.Tipo == tipo, ct).ConfigureAwait(false) >= ReglasInformes.MaxPorEmpresa)
                throw new ReglaException("LIMITE_PROGRAMACIONES", $"La empresa ya tiene {ReglasInformes.MaxPorEmpresa} {(tipo == InformeProgramado.Seguimiento ? "seguimientos" : "informes")} programados. Borra alguno para programar otro.", StatusCodes.Status409Conflict);
            p = new InformeProgramado { Id = Guid.CreateVersion7(), TenantId = tenant, Tipo = tipo, CreadoPor = usuario, CreadoEn = reloj.Ahora };
            db.InformesProgramados.Add(p);
        }

        // Ni la empresa ni el dueño cambian al editar.
        (p.Periodicidad, p.DiasSemana, p.DiaMes, p.Hora, p.Destinatarios, p.Cc, p.Asunto, p.Cuerpo, p.Activa) =
            (valida.Periodicidad, [.. valida.DiasSemana], valida.DiaMes, valida.Hora, valida.Destinatarios, valida.Cc, valida.Asunto, valida.Cuerpo, pedido.Activa);
        p.ProximaEjecucion = p.Activa ? ReglasInformes.Proxima(p, reloj.Ahora) : null;
        auditoria.Registrar(EmpresaDeAuditoria(tipo, tenant), EntidadDe(tipo), p.Id, alta ? ProgramacionesDeFlit.Crear : ProgramacionesDeFlit.Actualizar,
            ProgramacionesDeFlit.Cambios(esSuperAdmin, "programacion", $"{p.Periodicidad} {string.Join(',', p.DiasSemana)} {p.Hora.ToString("HH:mm", CultureInfo.InvariantCulture)}".Replace("  ", " ").Trim()));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return ReglasInformes.Dto(p);
    }

    public async Task BorrarAsync(Guid tenant, Guid usuario, Guid id, bool esSuperAdmin, Auditoria auditoria, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(auditoria);
        var p = await db.InformesProgramados.FirstOrDefaultAsync(x => x.Id == id && x.TenantId == tenant && x.Tipo == tipo && (esSuperAdmin || x.CreadoPor == usuario), ct).ConfigureAwait(false)
            ?? throw ReglaException.NoEncontrado("La programación");
        db.InformesProgramados.Remove(p);
        auditoria.Registrar(EmpresaDeAuditoria(tipo, tenant), EntidadDe(tipo), id, ProgramacionesDeFlit.Borrar, ProgramacionesDeFlit.Cambios(esSuperAdmin, "programacion", null));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Quién dejó así cada informe y si fue el SuperAdmin de FLIT: la última fila de crear/editar hecha por su dueño (misma regla
    /// que <see cref="ProgramacionesDeFlit.OrigenAsync"/>, sobre la entidad de los informes). Acotado a <paramref name="tenant"/>.
    /// </summary>
    internal static async Task<Dictionary<Guid, (bool PorFlit, string? Nombre)>> OrigenAsync(ComparendosDb db, Guid tenant, IReadOnlyCollection<InformeProgramado> informes, CancellationToken ct,
        string tipo = InformeProgramado.Gerencial)
    {
        var resultado = new Dictionary<Guid, (bool, string?)>();
        if (informes.Count == 0)
            return resultado;
        var ids = informes.Select(p => p.Id.ToString()).ToList();
        var (entidad, empresa) = (EntidadDe(tipo), EmpresaDeAuditoria(tipo, tenant));
        var filas = await db.AuditoriasConfiguracion.AsNoTracking()
            .Where(a => a.TenantId == empresa && a.Entidad == entidad && (a.Accion == ProgramacionesDeFlit.Crear || a.Accion == ProgramacionesDeFlit.Actualizar) && ids.Contains(a.EntidadId))
            .Select(a => new { a.EntidadId, a.UsuarioId, a.UsuarioNombre, a.RegistradoEn, a.Cambios })
            .ToListAsync(ct).ConfigureAwait(false);
        foreach (var p in informes)
        {
            var ultima = filas.Where(f => f.EntidadId == p.Id.ToString() && f.UsuarioId == p.CreadoPor).OrderByDescending(f => f.RegistradoEn).FirstOrDefault();
            resultado[p.Id] = ultima is null ? (false, null) : (ultima.Cambios.Contains(ProgramacionesDeFlit.CampoPorSuperAdmin, StringComparison.Ordinal), ultima.UsuarioNombre);
        }

        return resultado;
    }
}
