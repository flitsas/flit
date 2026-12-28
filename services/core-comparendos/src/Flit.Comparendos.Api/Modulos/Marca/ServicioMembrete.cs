using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.Marca;

/// <summary>
/// DP 2.0 (S3.1): el membrete se trabaja en un borrador y se publica; lo publicado no se edita, porque con él ya salieron cartas. Todo
/// cambio del borrador bloquea su fila: si otra persona lo publica al tiempo, el cambio falla en vez de modificar la versión publicada.
/// </summary>
internal sealed partial class ServicioMembrete(ComparendosDb db, Capacidades capacidades, RegistroArchivos archivos, Auditoria auditoria, UsuarioActual usuario, Reloj reloj)
{
    /// <summary>
    /// Entre los dos márgenes queda siempre espacio para el texto (una hoja carta mide 279 mm). Con más de 70 mm arriba y abajo no queda
    /// hoja: hay bloques que no se parten (una tarjeta del seguimiento, el cierre con la firma).
    /// </summary>
    internal const int MargenMinimoMm = 5, MargenMaximoMm = 70;

    private const string Entidad = "membrete_empresa";

    public async Task<EstadoMembreteDto> EstadoAsync(Guid tenant, CancellationToken ct)
    {
        var todas = await db.MembretesEmpresa.AsNoTracking().Where(m => m.TenantId == tenant).OrderByDescending(m => m.NumeroVersion).ToListAsync(ct).ConfigureAwait(false);
        var publicado = todas.Find(m => m.Estado == EstadoMembrete.Publicado);
        return new EstadoMembreteDto(
            publicado is null ? null : Dto(publicado), todas.Find(m => m.Estado == EstadoMembrete.Borrador) is { } b ? Dto(b) : null, [.. todas.Where(m => m.Estado != EstadoMembrete.Borrador).Select(Dto)],
            publicado is null && await EsRentingAsync(tenant, ct).ConfigureAwait(false), !usuario.EsSuperAdmin && usuario.Tiene(Permisos.MembreteEditar));
    }

    public async Task<MembreteDto> CrearBorradorAsync(Guid tenant, CancellationToken ct)
    {
        var publicado = await db.MembretesEmpresa.AsNoTracking().FirstOrDefaultAsync(m => m.TenantId == tenant && m.Estado == EstadoMembrete.Publicado, ct).ConfigureAwait(false);
        if (publicado is null && await EsRentingAsync(tenant, ct).ConfigureAwait(false))
            throw DeRenting();
        if (await BorradorAsync(tenant, ct).ConfigureAwait(false) is { } hay)
            return Dto(hay);

        var ultimo = await db.MembretesEmpresa.Where(m => m.TenantId == tenant).MaxAsync(m => (int?)m.NumeroVersion, ct).ConfigureAwait(false) ?? 0;
        var nuevo = new MembreteEmpresa
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, NumeroVersion = ultimo + 1, ClavePublica = new Guid(RandomNumberGenerator.GetBytes(16)), CreadoEn = reloj.Ahora, CreadoPor = usuario.Id,
            EncabezadoArchivoId = publicado?.EncabezadoArchivoId, PieArchivoId = publicado?.PieArchivoId, FondoArchivoId = publicado?.FondoArchivoId,
            MargenSuperiorMm = publicado?.MargenSuperiorMm, MargenInferiorMm = publicado?.MargenInferiorMm, TextoPieDocumento = publicado?.TextoPieDocumento,
            EncabezadoCorreoArchivoId = publicado?.EncabezadoCorreoArchivoId, PieCorreoArchivoId = publicado?.PieCorreoArchivoId, ColorCorreo = publicado?.ColorCorreo, TextoPieCorreo = publicado?.TextoPieCorreo,
        };
        db.MembretesEmpresa.Add(nuevo);
        auditoria.Registrar(tenant, Entidad, nuevo.Id, "CREAR", new CambioCampo("numero", null, nuevo.NumeroVersion));
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Dos personas lo crearon a la vez: se trabaja sobre el que quedó.
            db.ChangeTracker.Clear();
            return Dto(await BorradorAsync(tenant, ct).ConfigureAwait(false) ?? throw SinBorrador());
        }

        return Dto(nuevo);
    }

    public Task<MembreteDto> GuardarAsync(Guid tenant, DatosMembrete d, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(d);
        foreach (var margen in new[] { d.MargenSuperiorMm, d.MargenInferiorMm })
        {
            if (margen is < MargenMinimoMm or > MargenMaximoMm)
                throw new ReglaException("MARGEN_INVALIDO", $"Los márgenes van de {MargenMinimoMm} a {MargenMaximoMm} milímetros.");
        }

        var color = Limpio(d.ColorCorreo)?.ToUpperInvariant();
        if (color is not null && !Color().IsMatch(color))
            throw new ReglaException("COLOR_INVALIDO", "El color va en formato #RRGGBB, por ejemplo #1A5FB4.");
        var (pieDocumento, pieCorreo) = (Limpio(d.TextoPieDocumento), Limpio(d.TextoPieCorreo));
        if (pieDocumento?.Length > 300 || pieCorreo?.Length > 500)
            throw new ReglaException("TEXTO_LARGO", "El texto del pie va hasta 300 caracteres en los documentos y hasta 500 en los correos.");

        return EnBorradorAsync(tenant, m =>
        {
            var cambios = Auditoria.Diferencias(("margen_superior_mm", m.MargenSuperiorMm, d.MargenSuperiorMm), ("margen_inferior_mm", m.MargenInferiorMm, d.MargenInferiorMm),
                ("texto_pie_documento", m.TextoPieDocumento, pieDocumento), ("color_correo", m.ColorCorreo, color), ("texto_pie_correo", m.TextoPieCorreo, pieCorreo));
            (m.MargenSuperiorMm, m.MargenInferiorMm, m.TextoPieDocumento, m.ColorCorreo, m.TextoPieCorreo) = (d.MargenSuperiorMm, d.MargenInferiorMm, pieDocumento, color, pieCorreo);
            return cambios;
        }, ct);
    }

    public async Task<MembreteDto> SubirImagenAsync(Guid tenant, string pieza, IFormFile archivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(archivo);
        ExigirPieza(pieza);
        if (archivo.Length > ImagenMembrete.MaximoBytes)
            throw new ReglaException("IMAGEN_PESO_INVALIDO", "La imagen debe pesar máximo 400 KB. Redúcela y vuelve a cargarla.");
        if (await BorradorAsync(tenant, ct).ConfigureAwait(false) is null)
            throw SinBorrador();
        using var memoria = new MemoryStream();
        await archivo.CopyToAsync(memoria, ct).ConfigureAwait(false);
        var imagen = ImagenMembrete.Validar(memoria.ToArray(), pieza == Fondo);

        // Se guarda antes de bloquear el borrador: el almacén está en otra máquina y puede tardar.
        var id = await archivos.GuardarAsync(tenant, "membrete_empresa", Path.GetFileName(archivo.FileName), imagen.ContentType, imagen.Contenido, ct, usuario.Id).ConfigureAwait(false);
        var fila = db.Archivos.Local.Single(a => a.Id == id);
        return await EnBorradorAsync(tenant, m =>
        {
            db.Archivos.Add(fila);
            var antes = ArchivoDe(m, pieza);
            Poner(m, pieza, id);
            return [new CambioCampo(pieza, antes, id)];
        }, ct).ConfigureAwait(false);
    }

    public Task<MembreteDto> QuitarImagenAsync(Guid tenant, string pieza, CancellationToken ct)
    {
        ExigirPieza(pieza);
        return EnBorradorAsync(tenant, m =>
        {
            if (ArchivoDe(m, pieza) is not { } antes)
                return [];
            Poner(m, pieza, null);
            return [new CambioCampo(pieza, antes, null)];
        }, ct);
    }

    /// <summary>Nunca salió nada con un borrador: se puede borrar. Solo el que se vio.</summary>
    public Task DescartarAsync(Guid tenant, string? revision, CancellationToken ct) => EnTransaccionAsync(async () =>
    {
        var m = await BloquearVistoAsync(tenant, revision, ct).ConfigureAwait(false);
        db.MembretesEmpresa.Remove(m);
        auditoria.Registrar(tenant, Entidad, m.Id, "DESCARTAR", new CambioCampo("numero", m.NumeroVersion, null));
    }, ct);

    public Task PublicarAsync(Guid tenant, string? revision, CancellationToken ct) => EnTransaccionAsync(async () =>
    {
        var m = await BloquearVistoAsync(tenant, revision, ct).ConfigureAwait(false);
        if (Piezas.All(p => ArchivoDe(m, p) is null) && m.TextoPieDocumento is null && m.ColorCorreo is null && m.TextoPieCorreo is null)
            throw new ReglaException("MEMBRETE_VACIO", "Carga al menos una imagen, un color o un texto de pie antes de publicar.");
        // El borrador puede ser de antes de pasar al canal de Renting.
        if (!await db.MembretesEmpresa.AnyAsync(p => p.TenantId == tenant && p.Estado == EstadoMembrete.Publicado, ct).ConfigureAwait(false) && await EsRentingAsync(tenant, ct).ConfigureAwait(false))
            throw DeRenting();
        // Primero sale la anterior: la base no admite dos publicadas ni por un instante.
        await RetirarPublicadoAsync(tenant, ct).ConfigureAwait(false);
        (m.Estado, m.PublicadoEn, m.PublicadoPor, m.PublicadoPorNombre) = (EstadoMembrete.Publicado, reloj.Ahora, usuario.Id, usuario.Nombre is { Length: > 200 } largo ? largo[..200] : usuario.Nombre);
        auditoria.Registrar(tenant, Entidad, m.Id, "PUBLICAR", new CambioCampo("numero", null, m.NumeroVersion));
    }, ct);

    /// <summary>La empresa vuelve al membrete de FLIT. Las cartas que ya salieron conservan el suyo.</summary>
    public Task RetirarAsync(Guid tenant, CancellationToken ct) => EnTransaccionAsync(async () =>
    {
        // Bloqueada: si otra persona publica una nueva en este instante, no se retira esa ni se audita la que no era.
        var m = await db.MembretesEmpresa.FromSql($"SELECT * FROM comparendos.membrete_empresa WHERE tenant_id = {tenant} AND estado = 'Publicado' FOR UPDATE").SingleOrDefaultAsync(ct).ConfigureAwait(false)
            ?? throw ReglaException.Conflicto("SIN_MEMBRETE_PUBLICADO", "La empresa no tiene un membrete publicado: ya sale con el de FLIT.");
        (m.Estado, m.RetiradoEn) = (EstadoMembrete.Retirado, reloj.Ahora);
        auditoria.Registrar(tenant, Entidad, m.Id, "RETIRAR");
    }, ct);

    /// <summary>La imagen de una versión de la empresa; el SuperAdmin, la de cualquiera (queda en la auditoría). Lo ajeno no existe.</summary>
    public async Task<(byte[] Contenido, string ContentType)> ImagenAsync(Guid id, string pieza, CancellationToken ct)
    {
        ExigirPieza(pieza);
        var m = await VersionAsync(id, ct).ConfigureAwait(false);
        return ArchivoDe(m, pieza) is { } archivo && await archivos.LeerAsync(archivo, ct).ConfigureAwait(false) is { } leido
            ? (leido.Contenido, leido.Archivo.ContentType)
            : throw ReglaException.NoEncontrado("La imagen");
    }

    public async Task<MembreteEmpresa> VersionAsync(Guid id, CancellationToken ct)
    {
        var m = await db.MembretesEmpresa.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        if (m is null || (!usuario.EsSuperAdmin && m.TenantId != usuario.EmpresaId))
            throw ReglaException.NoEncontrado("El membrete");
        usuario.AnotarLectura(m.TenantId);
        return m;
    }

    // ── Piezas ─────────────────────────────────────────────────────────────────────────────────────────────────────────
    private const string Encabezado = "encabezado", Pie = "pie", Fondo = "fondo", EncabezadoCorreo = "encabezado-correo", PieCorreo = "pie-correo";
    private static readonly string[] Piezas = [Encabezado, Pie, Fondo, EncabezadoCorreo, PieCorreo];

    private static void ExigirPieza(string pieza)
    {
        if (!Piezas.Contains(pieza))
            throw ReglaException.NoEncontrado("La imagen");
    }

    private static Guid? ArchivoDe(MembreteEmpresa m, string pieza) => pieza switch
    {
        Encabezado => m.EncabezadoArchivoId,
        Pie => m.PieArchivoId,
        Fondo => m.FondoArchivoId,
        EncabezadoCorreo => m.EncabezadoCorreoArchivoId,
        PieCorreo => m.PieCorreoArchivoId,
        _ => null,
    };

    /// <summary>La hoja completa reemplaza a las dos bandas, y al revés: nunca quedan las dos cosas, porque solo se dibujaría una.</summary>
    private static void Poner(MembreteEmpresa m, string pieza, Guid? archivo)
    {
        switch (pieza)
        {
            case Encabezado: m.EncabezadoArchivoId = archivo; break;
            case Pie: m.PieArchivoId = archivo; break;
            case Fondo: m.FondoArchivoId = archivo; break;
            case EncabezadoCorreo: m.EncabezadoCorreoArchivoId = archivo; break;
            default: m.PieCorreoArchivoId = archivo; break;
        }

        if (archivo is null)
            return;
        if (pieza == Fondo)
            (m.EncabezadoArchivoId, m.PieArchivoId) = (null, null);
        else if (pieza is Encabezado or Pie)
            m.FondoArchivoId = null;
    }

    private static MembreteDto Dto(MembreteEmpresa m) => new(
        m.Id, m.NumeroVersion, m.Estado.ToString(),
        [.. Piezas.Select(p => (Pieza: p, Archivo: ArchivoDe(m, p))).Where(x => x.Archivo is not null).Select(x => new ImagenMembreteDto(x.Pieza, x.Archivo!.Value, $"/membrete/{m.Id}/imagenes/{x.Pieza}?v={x.Archivo}"))],
        m.MargenSuperiorMm, m.MargenInferiorMm, m.TextoPieDocumento, m.ColorCorreo, m.TextoPieCorreo, m.CreadoEn, m.PublicadoEn, m.PublicadoPorNombre, m.RetiradoEn, Revision(m));

    /// <summary>En microsegundos, que es lo que conserva la base.</summary>
    private static string Revision(MembreteEmpresa m) => ((m.ActualizadoEn ?? m.CreadoEn).UtcTicks / 10).ToString(CultureInfo.InvariantCulture);

    // ── Base ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    private async Task<bool> EsRentingAsync(Guid tenant, CancellationToken ct) =>
        (await capacidades.DeAsync(tenant, ct).ConfigureAwait(false)).ConjuntoPlantillas == ConjuntoPlantillas.Renting;

    private Task<MembreteEmpresa?> BorradorAsync(Guid tenant, CancellationToken ct) =>
        db.MembretesEmpresa.AsNoTracking().FirstOrDefaultAsync(m => m.TenantId == tenant && m.Estado == EstadoMembrete.Borrador, ct);

    private Task<MembreteEmpresa?> BloquearBorradorAsync(Guid tenant, CancellationToken ct) =>
        db.MembretesEmpresa.FromSql($"SELECT * FROM comparendos.membrete_empresa WHERE tenant_id = {tenant} AND estado = 'Borrador' FOR UPDATE").SingleOrDefaultAsync(ct);

    /// <summary>El borrador que se leyó. Si alguien lo cambió, lo publicó o lo descartó, responde 409.</summary>
    private async Task<MembreteEmpresa> BloquearVistoAsync(Guid tenant, string? revision, CancellationToken ct)
    {
        var m = await BloquearBorradorAsync(tenant, ct).ConfigureAwait(false) ?? throw SinBorrador();
        return Revision(m) == revision ? m
            : throw ReglaException.Conflicto("MEMBRETE_CAMBIO", "Otra persona cambió este borrador mientras lo tenías abierto. Actualiza la página para ver lo último.");
    }

    private Task<int> RetirarPublicadoAsync(Guid tenant, CancellationToken ct)
    {
        var ahora = reloj.Ahora;
        return db.MembretesEmpresa.Where(m => m.TenantId == tenant && m.Estado == EstadoMembrete.Publicado)
            .ExecuteUpdateAsync(u => u.SetProperty(m => m.Estado, EstadoMembrete.Retirado).SetProperty(m => m.RetiradoEn, ahora), ct);
    }

    private async Task<MembreteDto> EnBorradorAsync(Guid tenant, Func<MembreteEmpresa, CambioCampo[]> cambiar, CancellationToken ct)
    {
        MembreteDto? dto = null;
        await EnTransaccionAsync(async () =>
        {
            var m = await BloquearBorradorAsync(tenant, ct).ConfigureAwait(false) ?? throw SinBorrador();
            if (cambiar(m) is { Length: > 0 } cambios)
            {
                (m.ActualizadoEn, m.ActualizadoPor) = (reloj.Ahora, usuario.Id);
                auditoria.Registrar(tenant, Entidad, m.Id, "ACTUALIZAR", cambios);
            }

            dto = Dto(m);
        }, ct).ConfigureAwait(false);
        return dto!;
    }

    private Task EnTransaccionAsync(Func<Task> accion, CancellationToken ct) => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
    {
        // Si la base falla y se reintenta, el intento anterior no deja nada pendiente en el contexto.
        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await accion().ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    });

    private static ReglaException DeRenting() => ReglaException.Conflicto("MEMBRETE_RENTING", "Los documentos y correos de Renting conservan su propio diseño. No usan esta configuración.");

    private static ReglaException SinBorrador() => ReglaException.Conflicto("SIN_BORRADOR", "No hay un borrador del membrete. Puede que otra persona lo haya publicado o descartado: actualiza la página.");

    /// <summary>Una sola línea y sin espacios de más; vacío es «sin texto».</summary>
    private static string? Limpio(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : Espacios().Replace(texto, " ").Trim();

    [GeneratedRegex(@"[\s\p{Cc}]+")]
    private static partial Regex Espacios();

    [GeneratedRegex("^#[0-9A-F]{6}$")]
    private static partial Regex Color();
}
