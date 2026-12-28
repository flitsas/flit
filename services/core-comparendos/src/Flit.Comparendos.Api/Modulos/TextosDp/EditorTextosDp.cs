using System.Globalization;
using Flit.Comparendos.Api.Infraestructura.Pdf.Cartas;
using Flit.Comparendos.Api.Modulos.Camaras;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Api.Semillas;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Modulos.TextosDp;

/// <summary>
/// DP 2.0 (S2.5): el texto legal se trabaja en un borrador y se aprueba; lo aprobado no se edita, porque con él ya salieron cartas. En todos
/// los métodos <c>tenant</c> vacío es el texto de FLIT. Quien guarda o aprueba dice qué revisión leyó: si otra persona cambió el borrador
/// mientras tanto, no se pisa su trabajo ni se aprueba algo que nadie leyó.
/// </summary>
internal sealed class EditorTextosDp(ComparendosDb db, Capacidades capacidades, CompositorCarta compositor, IVeredictoCamaras camaras, Auditoria auditoria, UsuarioActual usuario, Reloj reloj)
{
    private const string Entidad = "texto_dp_version";
    private const int LargoNota = 1000, ProblemasQueSeDicen = 5;

    public async Task<EstadoTextosDto> EstadoAsync(Guid? tenant, CancellationToken ct)
    {
        // Sin el contenido, que pesa y aquí no se usa.
        var todas = (await db.TextosDpVersion.AsNoTracking().Where(v => v.TenantId == tenant || v.TenantId == null)
            .Select(v => new TextoDpVersion
            {
                Id = v.Id, TenantId = v.TenantId, NumeroVersion = v.NumeroVersion, Estado = v.Estado, Nota = v.Nota, BasadaEnId = v.BasadaEnId, CreadoEn = v.CreadoEn, ActualizadoEn = v.ActualizadoEn,
                AprobadaEn = v.AprobadaEn, AprobadaPorNombre = v.AprobadaPorNombre, RetiradaEn = v.RetiradaEn,
            })
            .ToListAsync(ct).ConfigureAwait(false)).OrderByDescending(v => v.NumeroVersion).ToList();
        var suyas = todas.FindAll(v => v.TenantId == tenant);
        var flit = todas.Find(v => v.TenantId is null && v.Estado == EstadoTextoDp.Aprobada);
        var propia = suyas.Find(v => v.Estado == EstadoTextoDp.Aprobada);
        // El SuperAdmin que mira una empresa no ve lo que su abogado todavía no aprueba.
        var borrador = usuario.EsSuperAdmin && tenant is not null ? null : suyas.Find(v => v.Estado == EstadoTextoDp.Borrador);
        return new EstadoTextosDto(
            Resumen(propia ?? flit), Resumen(borrador), Resumen(flit),
            propia is { TenantId: not null } && flit is not null && propia.BasadaEnId != flit.Id,
            [.. suyas.Where(v => v.Estado != EstadoTextoDp.Borrador).Select(v => Resumen(v)!)],
            tenant is null || (!usuario.EsSuperAdmin && usuario.Tiene(Permisos.DpTextos)));
    }

    public async Task<VersionTextoDto> VerAsync(Guid id, CancellationToken ct) => await DtoAsync(await VersionAsync(id, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    /// <param name="desdeId">De qué versión copiar. Vacío = de la vigente, o el borrador que ya hay.</param>
    public async Task<VersionTextoDto> CrearBorradorAsync(Guid? tenant, Guid? desdeId, CancellationToken ct)
    {
        if (await BorradorAsync(tenant, ct).ConfigureAwait(false) is { } hay)
            return desdeId is null ? await DtoAsync(hay, ct).ConfigureAwait(false) : throw HayBorrador();

        var flit = await AprobadaAsync(null, ct).ConfigureAwait(false);
        var origen = desdeId is { } id ? await VersionAsync(id, ct).ConfigureAwait(false) : (await AprobadaAsync(tenant, ct).ConfigureAwait(false) ?? flit);
        if (tenant is null && origen?.TenantId is not null)
            throw ReglaException.NoEncontrado("La versión del texto"); // el texto de FLIT no se copia del de una empresa
        if (origen is null && tenant is not null)
            throw ReglaException.Conflicto("SIN_TEXTO_BASE", "FLIT todavía no tiene un texto aprobado del cual partir.");
        var deFlit = flit is null ? TextosDpSemilla.Contenido() : ContenidoTextoJson.Leer(flit.Contenido);
        var ultimo = await db.TextosDpVersion.Where(v => v.TenantId == tenant).MaxAsync(v => (int?)v.NumeroVersion, ct).ConfigureAwait(false) ?? 0;
        var nuevo = new TextoDpVersion
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, NumeroVersion = ultimo + 1, CreadoEn = reloj.Ahora, CreadoPor = usuario.Id,
            Contenido = Completar(origen is null ? deFlit : ContenidoTextoJson.Leer(origen.Contenido), deFlit).AJson(),
            // Contra cuál de FLIT se compara mientras se edita: si FLIT aprueba otra después, se avisa.
            BasadaEnId = tenant is null ? null : flit?.Id,
        };
        db.TextosDpVersion.Add(nuevo);
        auditoria.Registrar(tenant, Entidad, nuevo.Id, "CREAR", new CambioCampo("numero", null, nuevo.NumeroVersion), new CambioCampo("copia_de", null, origen?.Id));
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Dos personas lo crearon a la vez: se trabaja sobre el que quedó.
            db.ChangeTracker.Clear();
            return desdeId is null && await BorradorAsync(tenant, ct).ConfigureAwait(false) is { } otro ? await DtoAsync(otro, ct).ConfigureAwait(false) : throw HayBorrador();
        }

        return await DtoAsync(nuevo, ct).ConfigureAwait(false);
    }

    public async Task<VersionTextoDto> GuardarAsync(Guid? tenant, DatosTexto d, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(d);
        var (contenido, problema) = ValidadorTextoDp.Ordenar(d.Contenido);
        if (contenido is null)
            throw new ReglaException("TEXTO_INVALIDO", problema!);
        var nota = Nota(d.Nota);
        TextoDpVersion? guardada = null;
        await EnTransaccionAsync(async () =>
        {
            var v = guardada = await BloquearBorradorAsync(tenant, d.Revision, ct).ConfigureAwait(false);
            var partes = Cambiaron(ContenidoTextoJson.Leer(v.Contenido), contenido);
            if (partes.Count == 0 && v.Nota == nota)
                return;
            // Siempre avanza, aunque dos servidores no tengan la misma hora: con esto se sabe si alguien más lo cambió.
            var (ahora, antes) = (reloj.Ahora, v.ActualizadoEn ?? v.CreadoEn);
            (v.Contenido, v.Nota, v.ActualizadoEn, v.ActualizadoPor) = (contenido.AJson(), nota, ahora > antes ? ahora : antes.AddMilliseconds(1), usuario.Id);
            auditoria.Registrar(tenant, Entidad, v.Id, "ACTUALIZAR", new CambioCampo("partes", null, string.Join(", ", partes)));
        }, ct).ConfigureAwait(false);
        return await DtoAsync(guardada!, ct).ConfigureAwait(false);
    }

    /// <summary>Nunca salió nada con un borrador: se puede borrar. Solo el que se vio: si alguien lo cambió o lo aprobó, responde 409.</summary>
    public Task DescartarAsync(Guid? tenant, string? revision, CancellationToken ct) => EnTransaccionAsync(async () =>
    {
        var v = await BloquearBorradorAsync(tenant, revision, ct).ConfigureAwait(false);
        db.TextosDpVersion.Remove(v);
        auditoria.Registrar(tenant, Entidad, v.Id, "DESCARTAR", new CambioCampo("numero", v.NumeroVersion, null));
    }, ct);

    /// <summary>Desde este momento todas las cartas salen con él. Las que ya salieron conservan el suyo.</summary>
    public Task AprobarAsync(Guid? tenant, PedidoAprobarTexto p, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(p);
        var nota = Nota(p.Nota) ?? throw new ReglaException("NOTA_REQUERIDA", "Escribe qué cambió en esta versión.");
        return EnTransaccionAsync(async () =>
        {
            var v = await BloquearBorradorAsync(tenant, p.Revision, ct).ConfigureAwait(false);
            ExigirCompleto(ContenidoTextoJson.Leer(v.Contenido));
            // Primero sale la anterior: la base no admite dos aprobadas ni por un instante.
            var ahora = reloj.Ahora;
            await db.TextosDpVersion.Where(x => x.TenantId == tenant && x.Estado == EstadoTextoDp.Aprobada)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Estado, EstadoTextoDp.Retirada).SetProperty(x => x.RetiradaEn, ahora), ct).ConfigureAwait(false);
            (v.Estado, v.Nota, v.AprobadaEn, v.AprobadaPor, v.AprobadaPorNombre) = (EstadoTextoDp.Aprobada, nota, ahora, usuario.Id, usuario.Nombre is { Length: > 200 } largo ? largo[..200] : usuario.Nombre);
            auditoria.Registrar(tenant, Entidad, v.Id, "APROBAR", new CambioCampo("numero", null, v.NumeroVersion), new CambioCampo("nota", null, nota));
        }, ct);
    }

    /// <summary>La empresa deja su versión y vuelve a la de FLIT.</summary>
    public Task UsarFlitAsync(Guid tenant, CancellationToken ct) => EnTransaccionAsync(async () =>
    {
        // Bloqueada: si otra persona aprueba una nueva en este instante, no se retira esa ni se audita la que no era.
        var v = await Bloqueada(tenant, EstadoTextoDp.Aprobada).SingleOrDefaultAsync(ct).ConfigureAwait(false)
            ?? throw ReglaException.Conflicto("YA_USA_FLIT", "La empresa no tiene una versión propia: ya usa la de FLIT.");
        if (await AprobadaAsync(null, ct).ConfigureAwait(false) is null)
            throw ReglaException.Conflicto("SIN_TEXTO_FLIT", "FLIT no tiene un texto aprobado. Si dejas el tuyo, no saldría ninguna carta.");
        (v.Estado, v.RetiradaEn) = (EstadoTextoDp.Retirada, reloj.Ahora);
        auditoria.Registrar(tenant, Entidad, v.Id, "RETIRAR", new CambioCampo("numero", v.NumeroVersion, null));
    }, ct);

    // ── Vista previa ───────────────────────────────────────────────────────────────────────────────────────────────────
    public async Task<byte[]> PdfAsync(Guid id, bool insistencia, CancellationToken ct)
    {
        var (texto, tenant, ejemplo) = await EjemploAsync(id, ct).ConfigureAwait(false);
        var documento = insistencia
            ? RedactorDp.Insistencia(texto, ejemplo)
            : RedactorDp.Carta(texto, ejemplo.Original, await camaras.CorteAsync(ct).ConfigureAwait(false));
        return DocumentoLegalPdf.Generar(documento, (await compositor.MarcaAsync(tenant, null, ct).ConfigureAwait(false)).Documento);
    }

    public async Task<CorreoCarta> CorreoAsync(Guid id, bool insistencia, CancellationToken ct)
    {
        var (texto, tenant, ejemplo) = await EjemploAsync(id, ct).ConfigureAwait(false);
        return await compositor.EnMarcoAsync(tenant, null, insistencia ? RedactorDp.CorreoInsistencia(texto, ejemplo) : RedactorDp.CorreoCarta(texto, ejemplo.Original), ct).ConfigureAwait(false);
    }

    private async Task<(ContenidoTextoDp Texto, Guid? Tenant, SolicitudInsistencia Ejemplo)> EjemploAsync(Guid id, CancellationToken ct)
    {
        var v = await VersionAsync(id, ct).ConfigureAwait(false);
        var texto = ContenidoTextoJson.Leer(v.Contenido);
        if (!texto.Argumentos.Any(a => a.Activo))
            throw new ReglaException("SIN_ARGUMENTOS", "Enciende al menos un argumento para ver la carta.");
        // La versión de FLIT también se ve con el membrete de la empresa que la mira: así le va a salir.
        var tenant = v.TenantId ?? (usuario.EsSuperAdmin ? null : usuario.EmpresaId);
        var config = tenant is { } t ? await capacidades.DeAsync(t, ct).ConfigureAwait(false) : null;
        return (texto, tenant, EjemploCarta.De(texto, reloj.Hoy, config is { EmpresaNombre: { Length: > 0 } nombre, EmpresaNit: { Length: > 0 } nit } ? (nombre, $"{nit}-{Nit.DigitoVerificacion(nit)}") : null));
    }

    // ── Reglas ─────────────────────────────────────────────────────────────────────────────────────────────────────────
    private void ExigirCompleto(ContenidoTextoDp texto)
    {
        var faltan = ValidadorTextoDp.Faltantes(texto).ToList();
        if (faltan.Count == 0)
        {
            // Bien escrito no basta: un bloque que solo dice algo cuando hay representante quedaría vacío en una carta sin él.
            var completa = EjemploCarta.De(texto, reloj.Hoy, null);
            faltan.AddRange(RedactorDp.EnBlanco(texto, completa).Concat(RedactorDp.EnBlanco(texto, EjemploCarta.Minima(completa))).Distinct()
                .Select(b => $"{b.EnFrase} queda vacío en algunas cartas: escribe también qué dice cuando falta el dato"));
        }

        if (faltan.Count == 0)
            return;
        var resto = faltan.Count > ProblemasQueSeDicen ? $"; y {faltan.Count - ProblemasQueSeDicen} más" : string.Empty;
        throw new ReglaException("TEXTO_POR_CORREGIR", $"Antes de aprobar, corrige esto: {string.Join("; ", faltan.Take(ProblemasQueSeDicen))}{resto}.") { Problemas = faltan };
    }

    private static string? Nota(string? nota) => nota?.Trim() is not { Length: > 0 } limpia ? null
        : limpia.Length > LargoNota ? throw new ReglaException("NOTA_LARGA", $"La nota va hasta {LargoNota} caracteres.")
        : limpia.Replace("\0", string.Empty, StringComparison.Ordinal);

    /// <summary>Un bloque que la versión copiada no tenía (se agregó después) llega con el texto de FLIT, no vacío.</summary>
    private static ContenidoTextoDp Completar(ContenidoTextoDp c, ContenidoTextoDp flit) => new(
        c.Argumentos, CatalogoTextoDp.Bloques.ToDictionary(b => b.Clave, b => c.Bloques.GetValueOrDefault(b.Clave) ?? flit.Bloques.GetValueOrDefault(b.Clave) ?? string.Empty, StringComparer.Ordinal));

    /// <summary>Qué partes cambiaron, para la auditoría: la letra del argumento o la clave del bloque.</summary>
    private static List<string> Cambiaron(ContenidoTextoDp antes, ContenidoTextoDp ahora) =>
        [.. ahora.Argumentos.Where(a => antes.Argumentos.FirstOrDefault(x => x.Letra == a.Letra) is not { } x || !Iguales(a, x)).Select(a => a.Letra.ToString()), .. ahora.Bloques.Where(b => antes.Bloques.GetValueOrDefault(b.Key) != b.Value).Select(b => b.Key)];

    private static bool Iguales(TextoArgumento a, TextoArgumento b) =>
        (a.Activo, a.Corto, a.Titulo, a.Norma, a.Peticion) == (b.Activo, b.Corto, b.Titulo, b.Norma, b.Peticion) && a.Fundamento.SequenceEqual(b.Fundamento) && a.Pruebas.SequenceEqual(b.Pruebas);

    // ── Base ───────────────────────────────────────────────────────────────────────────────────────────────────────────
    /// <summary>Una versión que quien pregunta puede leer: las de su empresa y las que FLIT ya aprobó. Un borrador ajeno no existe, tampoco para el SuperAdmin.</summary>
    private async Task<TextoDpVersion> VersionAsync(Guid id, CancellationToken ct)
    {
        var v = await db.TextosDpVersion.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct).ConfigureAwait(false);
        var suya = v is not null && (v.TenantId is { } t ? !usuario.EsSuperAdmin && t == usuario.EmpresaId : usuario.EsSuperAdmin);
        if (v is null || (!suya && (v.Estado == EstadoTextoDp.Borrador || (v.TenantId is not null && !usuario.EsSuperAdmin))))
            throw ReglaException.NoEncontrado("La versión del texto");
        if (v.TenantId is { } empresa)
            usuario.AnotarLectura(empresa);
        return v;
    }

    private Task<TextoDpVersion?> AprobadaAsync(Guid? tenant, CancellationToken ct) =>
        db.TextosDpVersion.AsNoTracking().FirstOrDefaultAsync(v => v.TenantId == tenant && v.Estado == EstadoTextoDp.Aprobada, ct);

    private Task<TextoDpVersion?> BorradorAsync(Guid? tenant, CancellationToken ct) =>
        db.TextosDpVersion.AsNoTracking().FirstOrDefaultAsync(v => v.TenantId == tenant && v.Estado == EstadoTextoDp.Borrador, ct);

    private IQueryable<TextoDpVersion> Bloqueada(Guid? tenant, EstadoTextoDp estado)
    {
        var nombre = estado.ToString();
        return tenant is { } t
            ? db.TextosDpVersion.FromSql($"SELECT * FROM comparendos.texto_dp_version WHERE tenant_id = {t} AND estado = {nombre} FOR UPDATE")
            : db.TextosDpVersion.FromSql($"SELECT * FROM comparendos.texto_dp_version WHERE tenant_id IS NULL AND estado = {nombre} FOR UPDATE");
    }

    private async Task<TextoDpVersion> BloquearBorradorAsync(Guid? tenant, string? revision, CancellationToken ct)
    {
        var v = await Bloqueada(tenant, EstadoTextoDp.Borrador).SingleOrDefaultAsync(ct).ConfigureAwait(false)
            ?? throw ReglaException.Conflicto("SIN_BORRADOR", "No hay un borrador del texto. Puede que otra persona lo haya aprobado o descartado: actualiza la página.");
        return Revision(v) == revision ? v
            : throw ReglaException.Conflicto("TEXTO_CAMBIO", "Otra persona cambió este borrador mientras lo tenías abierto. Actualiza la página para ver lo último.");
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

    private static ReglaException HayBorrador() => ReglaException.Conflicto("HAY_BORRADOR", "Ya hay un borrador en curso. Apruébalo o descártalo antes de empezar otro.");

    // ── Lo que viaja ───────────────────────────────────────────────────────────────────────────────────────────────────
    private async Task<VersionTextoDto> DtoAsync(TextoDpVersion v, CancellationToken ct)
    {
        var c = ContenidoTextoJson.Leer(v.Contenido);
        var flit = await AprobadaAsync(null, ct).ConfigureAwait(false) is { } f ? ContenidoTextoJson.Leer(f.Contenido) : null;
        return new VersionTextoDto(
            Resumen(v)!,
            [.. c.Argumentos.OrderBy(a => a.Letra).Select(a => new ArgumentoTextoDto(a.Letra, a.Activo, a.Corto, a.Titulo, a.Norma, CatalogoTextoDp.Condicion(a.Letra), a.Fundamento, a.Peticion, a.Pruebas,
                flit?.Argumentos.FirstOrDefault(x => x.Letra == a.Letra) is { } x && Iguales(a, x)))],
            [.. CatalogoTextoDp.Bloques.Select(b => new BloqueTextoDto(b.Clave, b.Grupo, b.Nombre, b.Ayuda, c.Bloques.GetValueOrDefault(b.Clave) ?? string.Empty, flit?.Bloques.GetValueOrDefault(b.Clave), b.Variables, b.Opcional, b.PorRenglon))],
            CatalogoTextoDp.VariablesArgumento);
    }

    private static VersionTextoResumen? Resumen(TextoDpVersion? v) => v is null ? null
        : new(v.Id, v.NumeroVersion, v.Estado.ToString(), v.TenantId is null, v.Nota, v.CreadoEn, v.AprobadaEn, v.AprobadaPorNombre, v.RetiradaEn, Revision(v));

    /// <summary>Cambia cada vez que se guarda el borrador. En microsegundos, que es lo que conserva la base.</summary>
    private static string Revision(TextoDpVersion v) => ((v.ActualizadoEn ?? v.CreadoEn).UtcTicks / 10).ToString(CultureInfo.InvariantCulture);
}
