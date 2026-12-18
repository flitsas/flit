using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.ConsultasPersonalizadas;

/// <summary>
/// Los envíos que el SuperAdmin de FLIT arma y programa POR una empresa (Renting, Mobilize…). Su dueño
/// (<c>creado_por</c>) es el SuperAdmin, que no es usuario de la empresa: el trabajo programado no puede pedirle a Identidad
/// que «siga en la empresa». Como no hay columna para marcarlo (sin migración nueva), la marca queda en la AUDITORÍA de la
/// propia programación: cada vez que se crea o edita queda una fila con el cambio <c>por_superadmin</c>, en el MISMO guardado que
/// la programación (nunca un envío de FLIT sin su marca).
///
/// <para>Un envío es «de FLIT» cuando la última fila de crear/editar hecha por su dueño actual dice <c>por_superadmin</c>. Editarlo
/// NO cambia su dueño (<c>creado_por</c>): si lo edita el SuperAdmin un envío de un usuario de la empresa, sigue siendo de ese
/// usuario y no pasa a ser «de FLIT».</para>
///
/// <para><b>Quién los gestiona:</b> los envíos de un usuario los ve y opera solo ese usuario; el SuperAdmin, con la empresa elegida,
/// los de toda la empresa. Un usuario de la empresa NO ve ni manda los que armó FLIT (404): los gestiona solo FLIT.</para>
/// </summary>
public static class ProgramacionesDeFlit
{
    public const string Entidad = "consulta_programada";
    public const string Crear = "CREAR";
    public const string Actualizar = "ACTUALIZAR";
    public const string Borrar = "BORRAR";
    public const string EnviarAhora = "ENVIAR_AHORA";

    /// <summary>El campo que marca, en <c>Cambios</c>, que quien hizo la acción actuaba como SuperAdmin.</summary>
    public const string CampoPorSuperAdmin = "por_superadmin";

    /// <summary>Lo que se anota al crear, editar, borrar o enviar; con la marca si quien actúa es SuperAdmin.</summary>
    public static CambioCampo[] Cambios(bool esSuperAdmin, string campo, object? nuevo)
    {
        var cambios = new List<CambioCampo> { new(campo, null, nuevo) };
        if (esSuperAdmin)
            cambios.Add(new CambioCampo(CampoPorSuperAdmin, null, true));
        return [.. cambios];
    }

    /// <summary>
    /// Para cada programación de la empresa, quién la dejó así (el nombre de su dueño actual, tal como quedó en la auditoría) y si
    /// fue el SuperAdmin. Siempre acotado a <paramref name="tenant"/>: la auditoría de otra empresa no cuenta.
    /// </summary>
    public static async Task<Dictionary<Guid, (bool PorFlit, string? Nombre)>> OrigenAsync(ComparendosDb db, Guid tenant, IReadOnlyCollection<ConsultaProgramada> programaciones, CancellationToken ct)
    {
        var resultado = new Dictionary<Guid, (bool, string?)>();
        if (programaciones.Count == 0)
            return resultado;
        var ids = programaciones.Select(p => p.Id.ToString()).ToList();
        var filas = await db.AuditoriasConfiguracion.AsNoTracking()
            .Where(a => a.TenantId == tenant && a.Entidad == Entidad && (a.Accion == Crear || a.Accion == Actualizar) && ids.Contains(a.EntidadId))
            .Select(a => new { a.EntidadId, a.UsuarioId, a.UsuarioNombre, a.RegistradoEn, a.Cambios })
            .ToListAsync(ct).ConfigureAwait(false);
        // «cambios» es jsonb: no admite un Contains del lado de la base. Son pocas filas (las de estas programaciones), se mira aquí.
        var marcadas = filas.Select(f => new { f.EntidadId, f.UsuarioId, f.UsuarioNombre, f.RegistradoEn, PorFlit = f.Cambios.Contains(CampoPorSuperAdmin, StringComparison.Ordinal) }).ToList();
        foreach (var p in programaciones)
        {
            var ultima = marcadas.Where(f => f.EntidadId == p.Id.ToString() && f.UsuarioId == p.CreadoPor).OrderByDescending(f => f.RegistradoEn).FirstOrDefault();
            resultado[p.Id] = ultima is null ? (false, null) : (ultima.PorFlit, ultima.UsuarioNombre);
        }

        return resultado;
    }

    /// <summary>
    /// «Programado por»: nada si lo programó quien mira; si no, el nombre (o el correo) de quien lo hizo. Solo se llega a un envío
    /// ajeno siendo SuperAdmin (un usuario de la empresa ve únicamente los suyos), así que es lo que ve FLIT de los envíos de la empresa.
    /// </summary>
    public static string? ProgramadoPor(ConsultaProgramada p, Guid quienMira, (bool PorFlit, string? Nombre) origen) =>
        p.CreadoPor == quienMira ? null : origen.Nombre;
}
