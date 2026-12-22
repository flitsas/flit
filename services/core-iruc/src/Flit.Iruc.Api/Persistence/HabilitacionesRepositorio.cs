using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Iruc.Api.Persistence;

internal sealed class HabilitacionesRepositorio(IrucDb db) : IHabilitacionesRepositorio
{
    public Task<Habilitacion?> ObtenerAsync(Guid id, CancellationToken ct) =>
        db.Habilitaciones.FirstOrDefaultAsync(h => h.Id == id, ct);

    public Task<Habilitacion?> ObtenerAsync(Guid tenantId, Guid servicioId, CancellationToken ct) =>
        db.Habilitaciones.FirstOrDefaultAsync(h => h.TenantId == tenantId && h.ServicioId == servicioId, ct);

    public async Task<IReadOnlyList<Habilitacion>> ListarAsync(Guid? tenantId, int pagina, int tamano, CancellationToken ct)
    {
        pagina = Math.Max(pagina, 1);
        tamano = Math.Clamp(tamano, 1, 100);
        return await db.Habilitaciones.AsNoTracking()
            .Where(h => tenantId == null || h.TenantId == tenantId)
            .OrderBy(h => h.NombreCliente).ThenBy(h => h.Id)
            .Skip((pagina - 1) * tamano).Take(tamano)
            .ToListAsync(ct).ConfigureAwait(false);
    }

    public void Agregar(Habilitacion habilitacion) => db.Habilitaciones.Add(habilitacion);

    public void Agregar(Recarga recarga) => db.Recargas.Add(recarga);

    public void Agregar(AvisoRecarga aviso) => db.AvisosRecarga.Add(aviso);

    public async Task<(int Total, IReadOnlyList<FilaRecarga> Filas)> RecargasAsync(
        Guid tenantId, DateTimeOffset? desde, DateTimeOffset? hasta, int saltar, int tomar, CancellationToken ct)
    {
        var q = db.Recargas.AsNoTracking().Where(r => r.TenantId == tenantId);
        if (desde is { } d)
            q = q.Where(r => r.RecargadoEn >= d);
        if (hasta is { } h)
            q = q.Where(r => r.RecargadoEn <= h);
        var total = await q.CountAsync(ct).ConfigureAwait(false);
        if (total <= saltar)
            return (total, []);
        var filas = await (
            from r in q
            join s in db.Servicios.AsNoTracking() on r.ServicioId equals s.Id
            orderby r.RecargadoEn descending, r.Id descending
            select new { r.Id, r.RecargadoEn, s.Codigo, s.Nombre, r.ValorPagado, r.Cupos, r.PrecioUnitario, r.SaldoAnterior, r.SaldoNuevo })
            .Skip(saltar).Take(tomar).ToListAsync(ct).ConfigureAwait(false);
        return (total, [.. filas.Select(x => new FilaRecarga(x.Id, x.RecargadoEn, x.Codigo, x.Nombre, x.ValorPagado, x.Cupos, x.PrecioUnitario, x.SaldoAnterior, x.SaldoNuevo))]);
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> GastoDeHabilitacionesAsync(IReadOnlyCollection<Guid> habilitaciones, DateTimeOffset desde, CancellationToken ct)
    {
        var ids = habilitaciones.ToArray();
        return await db.Consumos.AsNoTracking()
            .Where(c => ids.Contains(c.HabilitacionId) && c.OcurridoEn >= desde)
            .GroupBy(c => c.HabilitacionId)
            .Select(g => new { Id = g.Key, Gasto = g.Sum(x => x.PrecioCobrado) })
            .ToDictionaryAsync(x => x.Id, x => x.Gasto, ct).ConfigureAwait(false);
    }

    public async Task<DatosRecargasRecientes> RecargasRecientesAsync(
        Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, DateTimeOffset mesDesde, int tope, CancellationToken ct)
    {
        var propias = db.Recargas.AsNoTracking().Where(r => tenantId == null || r.TenantId == tenantId);
        var enRango = propias.Where(r => r.RecargadoEn >= desde && r.RecargadoEn <= hasta);
        var total = await enRango.CountAsync(ct).ConfigureAwait(false);
        var filas = total == 0 ? [] : await (
            from r in enRango
            join h in db.Habilitaciones.AsNoTracking() on r.HabilitacionId equals h.Id
            join s in db.Servicios.AsNoTracking() on r.ServicioId equals s.Id
            orderby r.RecargadoEn descending, r.Id descending
            select new { r.RecargadoEn, r.TenantId, h.NombreCliente, s.Nombre, r.ValorPagado, r.Cupos })
            .Take(Math.Clamp(tope, 1, 100)).ToListAsync(ct).ConfigureAwait(false);
        var mes = await propias.Where(r => r.RecargadoEn >= mesDesde)
            .GroupBy(_ => 1).Select(g => new { Valor = g.Sum(x => x.ValorPagado), Cantidad = g.Count() })
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return new DatosRecargasRecientes(
            total, [.. filas.Select(x => new RecargaReciente(x.RecargadoEn, x.TenantId, x.NombreCliente, x.Nombre, x.ValorPagado, x.Cupos))],
            mes?.Valor ?? 0m, mes?.Cantidad ?? 0);
    }

    public async Task GuardarAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new CambioConcurrenteException();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new CambioConcurrenteException();
        }
    }
}

internal sealed class CredencialesClienteRepositorio(IrucDb db) : ICredencialesClienteRepositorio
{
    public Task<CredencialCliente?> ObtenerAsync(Guid tenantId, Guid proveedorId, CancellationToken ct) =>
        db.CredencialesCliente.FirstOrDefaultAsync(c => c.TenantId == tenantId && c.ProveedorId == proveedorId, ct);

    public void Agregar(CredencialCliente credencial) => db.CredencialesCliente.Add(credencial);

    public async Task GuardarAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new CambioConcurrenteException();
        }
    }
}

internal sealed class AvisosRepositorio(IrucDb db) : IAvisosRepositorio
{
    public Task<PlantillaAviso?> ObtenerPlantillaAsync(int umbral, CancellationToken ct) =>
        db.PlantillasAviso.FirstOrDefaultAsync(p => p.Umbral == umbral, ct);

    public void Agregar(PlantillaAviso plantilla) => db.PlantillasAviso.Add(plantilla);

    public async Task<IReadOnlyList<AvisoCupo>> PendientesAsync(DateTimeOffset ahora, int maximo, CancellationToken ct) =>
        await db.AvisosCupo
            .Where(a => a.Estado == EstadoAviso.Pendiente && a.ProximoIntento <= ahora)
            .OrderBy(a => a.ProximoIntento).Take(Math.Clamp(maximo, 1, 200))
            .ToListAsync(ct).ConfigureAwait(false);

    public Task<Habilitacion?> ObtenerHabilitacionAsync(Guid id, CancellationToken ct) =>
        db.Habilitaciones.AsNoTracking().FirstOrDefaultAsync(h => h.Id == id, ct);

    public Task<Catalogo.ServicioCatalogo?> ObtenerServicioAsync(Guid id, CancellationToken ct) =>
        db.Servicios.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct);

    public Task GuardarAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}

internal sealed class AvisosRecargaRepositorio(IrucDb db) : IAvisosRecargaRepositorio
{
    public async Task<IReadOnlyList<AvisoRecarga>> PendientesAsync(DateTimeOffset ahora, int maximo, CancellationToken ct) =>
        await db.AvisosRecarga
            .Where(a => a.Estado == EstadoAviso.Pendiente && a.ProximoIntento <= ahora)
            .OrderBy(a => a.ProximoIntento).Take(Math.Clamp(maximo, 1, 200))
            .ToListAsync(ct).ConfigureAwait(false);

    public Task<DatosAvisoRecarga?> ObtenerDatosAsync(Guid recargaId, CancellationToken ct) =>
        (from r in db.Recargas.AsNoTracking()
         join h in db.Habilitaciones.AsNoTracking() on r.HabilitacionId equals h.Id
         join s in db.Servicios.AsNoTracking() on r.ServicioId equals s.Id
         where r.Id == recargaId
         select new DatosAvisoRecarga(h.NombreCliente, s.Nombre, r.Cupos))
        .FirstOrDefaultAsync(ct);

    public Task GuardarAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}

internal sealed class ConsumosRepositorio(IrucDb db) : IConsumosRepositorio
{
    public void Agregar(Consumo consumo) => db.Consumos.Add(consumo);

    public void Agregar(AvisoCupo aviso) => db.AvisosCupo.Add(aviso);

    public Task<bool> ExisteAvisoAsync(Guid habilitacionId, int ciclo, int umbralMinimo, CancellationToken ct) =>
        db.AvisosCupo.AnyAsync(a => a.HabilitacionId == habilitacionId && a.Ciclo == ciclo && a.Umbral >= umbralMinimo, ct);

    public Task GuardarAsync(CancellationToken ct) => db.SaveChangesAsync(ct);

    public async Task GuardarAvisoAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Otra consulta simultánea ya generó este aviso: es justo lo que se quería (uno por ciclo).
            foreach (var entrada in db.ChangeTracker.Entries<AvisoCupo>().Where(e => e.State == EntityState.Added).ToList())
                entrada.State = EntityState.Detached;
        }
    }

    public async Task<ConsumoDetallado?> ObtenerDetalleAsync(Guid id, CancellationToken ct)
    {
        var fila = await (
            from c in db.Consumos.AsNoTracking()
            join s in db.Servicios.AsNoTracking() on c.ServicioId equals s.Id
            where c.Id == id
            select new { c.Id, c.OcurridoEn, s.Codigo, s.Nombre, c.TenantId, c.Usuario, c.NombreUsuario, c.Origen, c.Resultado, c.PrecioCobrado, c.ContenidoCifrado, c.Placa })
            .SingleOrDefaultAsync(ct).ConfigureAwait(false);
        return fila is null ? null : new ConsumoDetallado(fila.Id, fila.OcurridoEn, fila.Codigo, fila.Nombre, fila.TenantId, fila.Usuario, fila.NombreUsuario, fila.Origen, fila.Resultado.ToString(), fila.PrecioCobrado, fila.ContenidoCifrado, fila.Placa);
    }

    public async Task<IReadOnlyList<ItemHistorial>> HistorialAsync(Guid? tenantId, FiltroHistorial f, CancellationToken ct)
    {
        var pagina = Math.Max(f.Pagina, 1);
        var tamano = Math.Clamp(f.Tamano, 1, 100);
        var filas = await (
            from c in db.Consumos.AsNoTracking()
            join s in db.Servicios.AsNoTracking() on c.ServicioId equals s.Id
            join h in db.Habilitaciones.AsNoTracking() on c.HabilitacionId equals h.Id
            where (tenantId == null || c.TenantId == tenantId)
                && (f.Desde == null || c.OcurridoEn >= f.Desde)
                && (f.Hasta == null || c.OcurridoEn <= f.Hasta)
                && (f.Servicio == null || s.Codigo == f.Servicio)
                && (f.Resultado == null || c.Resultado == f.Resultado)
            orderby c.OcurridoEn descending, c.Id descending
            select new { c.Id, c.OcurridoEn, s.Codigo, s.Nombre, c.Usuario, c.NombreUsuario, c.Origen, c.Resultado, c.PrecioCobrado, c.TenantId, h.NombreCliente, c.Placa, c.MotivoFallo })
            .Skip((pagina - 1) * tamano).Take(tamano)
            .ToListAsync(ct).ConfigureAwait(false);
        return [.. filas.Select(x => new ItemHistorial(x.Id, x.OcurridoEn, x.Codigo, x.Nombre, x.Usuario, x.Origen, x.Resultado.ToString(), x.PrecioCobrado, x.NombreUsuario, x.TenantId, x.NombreCliente, x.Placa, x.MotivoFallo))];
    }

    private IQueryable<Consumo> Filtrar(Guid? tenantId, CriterioConsulta criterio)
    {
        var q = db.Consumos.AsNoTracking();
        if (tenantId is { } tenant)
            q = q.Where(c => c.TenantId == tenant);
        if (criterio.Desde is { } desde)
            q = q.Where(c => c.OcurridoEn >= desde);
        if (criterio.HastaExclusivo is { } hasta)
            q = q.Where(c => c.OcurridoEn < hasta);
        if (criterio.Servicios.Count > 0)
        {
            var codigos = criterio.Servicios.ToArray();
            q = q.Where(c => db.Servicios.Any(s => s.Id == c.ServicioId && codigos.Contains(s.Codigo)));
        }

        if (criterio.Resultados.Count > 0)
        {
            var resultados = criterio.Resultados.ToArray();
            q = q.Where(c => resultados.Contains(c.Resultado));
        }

        if (criterio.Placas.Count > 0)
        {
            var placas = criterio.Placas.ToArray();
            q = q.Where(c => c.Placa != null && placas.Contains(c.Placa));
        }

        if (criterio.Usuarios is { Count: > 0 } usuarios)
        {
            var ids = usuarios.ToArray();
            q = q.Where(c => ids.Contains(c.Usuario));
        }

        if (criterio.Origenes is { Count: > 0 } origenes)
        {
            var codigos = origenes.ToArray();
            q = q.Where(c => codigos.Contains(c.Origen));
        }

        if (criterio.Motivos is { Count: > 0 } motivos)
        {
            var sinMotivo = motivos.Contains(MotivosFallo.SinMotivo);
            var codigos = motivos.Where(m => m != MotivosFallo.SinMotivo).ToArray();
            q = q.Where(c => c.Resultado == ResultadoConsumo.Fallida && ((c.MotivoFallo != null && codigos.Contains(c.MotivoFallo)) || (sinMotivo && c.MotivoFallo == null)));
        }

        if (criterio.Proveedores is { Count: > 0 } proveedores)
        {
            var ids = proveedores.ToArray();
            q = q.Where(c => db.Servicios.Any(s => s.Id == c.ServicioId && ids.Contains(s.ProveedorId)));
        }

        return q;
    }

    public async Task<decimal> TotalCostoAsync(Guid? tenantId, CriterioConsulta criterio, CancellationToken ct) =>
        await Filtrar(tenantId, criterio).SumAsync(c => (decimal?)c.CostoUnitario, ct).ConfigureAwait(false) ?? 0m;

    public async Task<(IReadOnlyList<OpcionUsuario> Usuarios, IReadOnlyList<OpcionTexto> Proveedores)> OpcionesAsync(
        Guid? tenantId, bool conUsuarios, bool conProveedores, CancellationToken ct)
    {
        var delTenant = db.Consumos.AsNoTracking().Where(c => tenantId == null || c.TenantId == tenantId);
        IReadOnlyList<OpcionUsuario> usuarios = [];
        if (conUsuarios)
        {
            var filas = await delTenant.GroupBy(c => c.Usuario)
                .Select(g => new { Id = g.Key, Nombre = g.Max(x => x.NombreUsuario) })
                .OrderBy(x => x.Nombre).ThenBy(x => x.Id).Take(500)
                .ToListAsync(ct).ConfigureAwait(false);
            usuarios = [.. filas.Select(x => new OpcionUsuario(x.Id, string.IsNullOrWhiteSpace(x.Nombre) ? x.Id : x.Nombre))];
        }

        IReadOnlyList<OpcionTexto> proveedores = [];
        if (conProveedores)
        {
            var filas = await (
                from c in delTenant
                join s in db.Servicios.AsNoTracking() on c.ServicioId equals s.Id
                join p in db.Proveedores.AsNoTracking() on s.ProveedorId equals p.Id
                group p by new { p.Id, p.Nombre } into g
                orderby g.Key.Nombre
                select new { g.Key.Id, g.Key.Nombre }).Take(500).ToListAsync(ct).ConfigureAwait(false);
            proveedores = [.. filas.Select(x => new OpcionTexto(x.Id.ToString("D"), x.Nombre))];
        }

        return (usuarios, proveedores);
    }

    public async Task<decimal> TotalCobradoAsync(Guid? tenantId, CriterioConsulta criterio, CancellationToken ct) =>
        await Filtrar(tenantId, criterio).SumAsync(c => (decimal?)c.PrecioCobrado, ct).ConfigureAwait(false) ?? 0m;

    public async Task<(int Total, IReadOnlyList<FilaConsultaPersonalizada> Filas)> BuscarAsync(
        Guid? tenantId, CriterioConsulta criterio, int saltar, int tomar, CancellationToken ct)
    {
        var q = Filtrar(tenantId, criterio);
        var total = await q.CountAsync(ct).ConfigureAwait(false);
        if (total <= saltar)
            return (total, []);

        var unidas =
            from c in q
            join s in db.Servicios.AsNoTracking() on c.ServicioId equals s.Id
            join h in db.Habilitaciones.AsNoTracking() on c.HabilitacionId equals h.Id
            join p in db.Proveedores.AsNoTracking() on s.ProveedorId equals p.Id
            select new
            {
                c.Id, c.OcurridoEn, Servicio = s.Nombre, c.Resultado, c.NombreUsuario, c.Usuario, c.Placa, h.NombreCliente, c.PrecioCobrado, c.Origen,
                c.MotivoFallo, c.Ciclo, c.DuracionMs, Proveedor = p.Nombre, Costo = c.CostoUnitario,
            };
        var ordenadas = criterio.Orden switch
        {
            "servicio" => unidas.OrderBy(x => x.Servicio).ThenByDescending(x => x.OcurridoEn).ThenByDescending(x => x.Id),
            "usuario" => unidas.OrderBy(x => x.NombreUsuario).ThenBy(x => x.Usuario).ThenByDescending(x => x.OcurridoEn).ThenByDescending(x => x.Id),
            // Ordena por el código del catálogo de motivos (MotivoFallo), no por el texto que ve el usuario.
            "motivo" => unidas.OrderBy(x => x.MotivoFallo).ThenByDescending(x => x.OcurridoEn).ThenByDescending(x => x.Id),
            "ciclo" => unidas.OrderByDescending(x => x.Ciclo).ThenByDescending(x => x.OcurridoEn).ThenByDescending(x => x.Id),
            "proveedor" => unidas.OrderBy(x => x.Proveedor).ThenByDescending(x => x.OcurridoEn).ThenByDescending(x => x.Id),
            _ => criterio.PorServicio
                ? unidas.OrderBy(x => x.Servicio).ThenByDescending(x => x.OcurridoEn).ThenByDescending(x => x.Id)
                : unidas.OrderByDescending(x => x.OcurridoEn).ThenByDescending(x => x.Id),
        };
        var filas = await ordenadas.Skip(saltar).Take(tomar).ToListAsync(ct).ConfigureAwait(false);
        return (total, [.. filas.Select(x => new FilaConsultaPersonalizada(x.Id, x.OcurridoEn, x.Servicio, x.Resultado, x.NombreUsuario, x.Placa, x.NombreCliente, x.PrecioCobrado, x.Origen, x.MotivoFallo, x.Ciclo, x.DuracionMs, x.Proveedor, x.Costo))]);
    }

    public async Task<IReadOnlyList<FilaReporte>> ReporteAsync(Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, bool conMargen, CancellationToken ct)
    {
        var filas = await (
            from c in db.Consumos.AsNoTracking()
            join h in db.Habilitaciones.AsNoTracking() on c.HabilitacionId equals h.Id
            join s in db.Servicios.AsNoTracking() on c.ServicioId equals s.Id
            where (tenantId == null || c.TenantId == tenantId) && c.OcurridoEn >= desde && c.OcurridoEn <= hasta
            group c by new { c.TenantId, h.NombreCliente, s.Codigo, s.Nombre } into g
            orderby g.Key.NombreCliente, g.Key.Codigo
            select new
            {
                g.Key.TenantId, g.Key.NombreCliente, g.Key.Codigo, g.Key.Nombre,
                Consultas = g.Count(),
                Exitosas = g.Count(x => x.Resultado == ResultadoConsumo.Exitosa),
                Ingreso = g.Sum(x => x.PrecioCobrado),
                Costo = g.Sum(x => x.CostoUnitario),
            }).Take(1000).ToListAsync(ct).ConfigureAwait(false);
        return [.. filas.Select(x => new FilaReporte(
            x.TenantId, x.NombreCliente, x.Nombre, x.Consultas, x.Exitosas, x.Consultas - x.Exitosas, x.Ingreso,
            conMargen ? x.Costo : null, conMargen ? x.Ingreso - x.Costo : null))];
    }

    public async Task<DatosFallos> FallosAsync(Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, bool conProveedor, CancellationToken ct)
    {
        var periodo = db.Consumos.AsNoTracking()
            .Where(c => (tenantId == null || c.TenantId == tenantId) && c.OcurridoEn >= desde && c.OcurridoEn <= hasta);

        var motivos = await periodo.Where(c => c.Resultado == ResultadoConsumo.Fallida)
            .GroupBy(c => c.MotivoFallo)
            .Select(g => new { Motivo = g.Key, Cantidad = g.Count() })
            .OrderByDescending(x => x.Cantidad).Take(50)
            .ToListAsync(ct).ConfigureAwait(false);

        var servicios = await (
            from c in periodo
            join s in db.Servicios.AsNoTracking() on c.ServicioId equals s.Id
            group c by new { s.Id, s.Nombre } into g
            select new { g.Key.Nombre, Consultas = g.Count(), Exitosas = g.Count(x => x.Resultado == ResultadoConsumo.Exitosa) })
            .OrderByDescending(x => x.Consultas).ThenBy(x => x.Nombre).Take(200)
            .ToListAsync(ct).ConfigureAwait(false);

        IReadOnlyList<FilaProveedorFallos>? proveedores = null;
        ConsultaMasLenta? masLenta = null;
        IReadOnlyList<FilaServicioDuracion>? serviciosDuracion = null;
        IReadOnlyList<FilaProveedorMotivo>? proveedorMotivo = null;
        if (conProveedor)
        {
            // Una sola consulta por proveedor: el percentil 95 lo calcula Postgres (percentile_cont), sin traer filas.
            var filas = await db.Database.SqlQuery<FilaProveedorSql>($@"
                SELECT p.name AS ""Proveedor"", count(*)::int AS ""Consultas"",
                       (count(*) FILTER (WHERE u.status = 1))::int AS ""Exitosas"",
                       round(avg(u.duration_ms))::int AS ""Promedio"",
                       round((percentile_cont(0.95) WITHIN GROUP (ORDER BY u.duration_ms))::numeric)::int AS ""P95""
                FROM iruc.usage_records u
                JOIN iruc.catalog_services s ON s.id = u.service_id
                JOIN iruc.providers p ON p.id = s.provider_id
                WHERE ({tenantId}::uuid IS NULL OR u.tenant_id = {tenantId}::uuid) AND u.occurred_at >= {desde} AND u.occurred_at <= {hasta}
                GROUP BY p.id, p.name
                ORDER BY count(*) DESC, p.name
                LIMIT 100").ToListAsync(ct).ConfigureAwait(false);
            proveedores = [.. filas.Select(f => new FilaProveedorFallos(
                f.Proveedor, f.Consultas, f.Exitosas, f.Consultas - f.Exitosas, Tasa(f.Exitosas, f.Consultas), f.Promedio, f.P95))];

            serviciosDuracion = [.. (await db.Database.SqlQuery<FilaServicioDuracionSql>($@"
                SELECT s.name AS ""Servicio"", count(*)::int AS ""Consultas"",
                       round(avg(u.duration_ms))::int AS ""Promedio"",
                       round((percentile_cont(0.95) WITHIN GROUP (ORDER BY u.duration_ms))::numeric)::int AS ""P95""
                FROM iruc.usage_records u
                JOIN iruc.catalog_services s ON s.id = u.service_id
                WHERE ({tenantId}::uuid IS NULL OR u.tenant_id = {tenantId}::uuid) AND u.occurred_at >= {desde} AND u.occurred_at <= {hasta}
                  AND u.duration_ms IS NOT NULL
                GROUP BY s.id, s.name
                ORDER BY s.name
                LIMIT 200").ToListAsync(ct).ConfigureAwait(false))
                .Select(f => new FilaServicioDuracion(f.Servicio, f.Consultas, f.Promedio, f.P95))];

            proveedorMotivo = [.. (await db.Database.SqlQuery<FilaProveedorMotivoSql>($@"
                SELECT p.name AS ""Proveedor"", coalesce(u.failure_reason, 'sin_motivo') AS ""Motivo"", count(*)::int AS ""Cantidad""
                FROM iruc.usage_records u
                JOIN iruc.catalog_services s ON s.id = u.service_id
                JOIN iruc.providers p ON p.id = s.provider_id
                WHERE ({tenantId}::uuid IS NULL OR u.tenant_id = {tenantId}::uuid) AND u.occurred_at >= {desde} AND u.occurred_at <= {hasta}
                  AND u.status = 2
                GROUP BY p.id, p.name, coalesce(u.failure_reason, 'sin_motivo')
                ORDER BY count(*) DESC, p.name, 2
                LIMIT 30").ToListAsync(ct).ConfigureAwait(false))
                .Select(f => new FilaProveedorMotivo(f.Proveedor, f.Motivo, MotivosFallo.Texto(f.Motivo), f.Cantidad))];

            masLenta = await (
                from c in periodo
                join s in db.Servicios.AsNoTracking() on c.ServicioId equals s.Id
                where c.DuracionMs != null
                orderby c.DuracionMs descending, c.OcurridoEn descending
                select new ConsultaMasLenta(s.Nombre, c.DuracionMs!.Value, c.OcurridoEn))
                .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        }

        return new DatosFallos(
            [.. motivos.Select(m => new FilaMotivoFallo(m.Motivo ?? MotivosFallo.SinMotivo, MotivosFallo.Texto(m.Motivo), m.Cantidad))],
            [.. servicios.Select(s => new FilaServicioFallos(s.Nombre, s.Consultas, s.Exitosas, s.Consultas - s.Exitosas, Tasa(s.Exitosas, s.Consultas)))],
            proveedores, masLenta, serviciosDuracion, proveedorMotivo);
    }

    internal static decimal Tasa(int exitosas, int consultas) => consultas == 0 ? 0m : Math.Round(exitosas * 100m / consultas, 1);

    private sealed record FilaProveedorMotivoSql(string Proveedor, string Motivo, int Cantidad);

    private sealed record ProgramacionFallidaSql(Guid ConsultaId, string Nombre, Guid TenantId, string? Cliente, DateTimeOffset Fecha, int Total);

    public async Task<DatosProgramacionesFallidas> ProgramacionesFallidasAsync(DateTimeOffset desde, DateTimeOffset hasta, int tope, CancellationToken ct)
    {
        // Por programación, su último envío terminado (enviado o fallido) del rango; solo cuenta si quedó fallido (3). Una consulta.
        var filas = await db.Database.SqlQuery<ProgramacionFallidaSql>($@"
            SELECT c.id AS ""ConsultaId"", c.nombre AS ""Nombre"", p.tenant_id AS ""TenantId"",
                   (SELECT max(h.customer_name) FROM iruc.enablements h WHERE h.tenant_id = p.tenant_id) AS ""Cliente"",
                   x.programada_para AS ""Fecha"", (count(*) OVER ())::int AS ""Total""
            FROM (SELECT DISTINCT ON (e.programacion_id) e.programacion_id, e.estado, e.programada_para
                  FROM iruc.envios_consulta e
                  WHERE e.estado IN (2, 3) AND e.programada_para >= {desde} AND e.programada_para <= {hasta}
                  ORDER BY e.programacion_id, e.programada_para DESC) x
            JOIN iruc.programaciones_consulta p ON p.id = x.programacion_id
            JOIN iruc.consultas_guardadas c ON c.id = p.consulta_id
            WHERE x.estado = 3
            ORDER BY x.programada_para DESC, c.id
            LIMIT {Math.Clamp(tope, 1, 200)}").ToListAsync(ct).ConfigureAwait(false);
        return new DatosProgramacionesFallidas(
            filas.Count == 0 ? 0 : filas[0].Total,
            [.. filas.Select(f => new ProgramacionFallida(f.ConsultaId, f.Nombre, f.TenantId, f.Cliente ?? string.Empty, f.Fecha, "Fallido"))]);
    }

    private sealed record FilaServicioDuracionSql(string Servicio, int Consultas, int Promedio, int P95);

    public async Task<IReadOnlyList<FilaSemanaDatos>> SerieSemanalAsync(Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, CancellationToken ct) =>
        // Colombia es UTC-5 todo el año: se resta ese desfase antes de cortar en lunes (date_trunc('week') es ISO).
        [.. await db.Database.SqlQuery<FilaSemanaDatos>($@"
            SELECT date_trunc('week', (u.occurred_at AT TIME ZONE 'UTC') - interval '5 hours')::date AS ""Semana"",
                   count(*)::int AS ""Consultas"",
                   (count(*) FILTER (WHERE u.status = 1))::int AS ""Exitosas"",
                   coalesce(sum(u.charged_amount), 0)::numeric AS ""Ingreso"",
                   coalesce(sum(u.unit_cost) FILTER (WHERE u.status = 1), 0)::numeric AS ""Costo""
            FROM iruc.usage_records u
            WHERE ({tenantId}::uuid IS NULL OR u.tenant_id = {tenantId}::uuid) AND u.occurred_at >= {desde} AND u.occurred_at <= {hasta}
            GROUP BY 1
            ORDER BY 1
            LIMIT 60").ToListAsync(ct).ConfigureAwait(false)];

    private sealed record FilaProveedorSql(string Proveedor, int Consultas, int Exitosas, int? Promedio, int? P95);

    public async Task<DatosPorUsuario> PorUsuarioAsync(Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, CancellationToken ct)
    {
        var periodo = db.Consumos.AsNoTracking()
            .Where(c => (tenantId == null || c.TenantId == tenantId) && c.OcurridoEn >= desde && c.OcurridoEn <= hasta);
        var filas = await periodo
            .GroupBy(c => c.Usuario)
            .Select(g => new
            {
                Usuario = g.Key,
                Nombre = g.Max(x => x.NombreUsuario),
                Consultas = g.Count(),
                Exitosas = g.Count(x => x.Resultado == ResultadoConsumo.Exitosa),
                Gasto = g.Sum(x => x.PrecioCobrado),
            })
            .OrderByDescending(x => x.Gasto).ThenByDescending(x => x.Consultas).ThenBy(x => x.Usuario)
            .Take(DatosPorUsuario.TopeUsuarios).ToListAsync(ct).ConfigureAwait(false);
        var vistas = filas.Select(x => new FilaPorUsuario(
            x.Usuario, string.IsNullOrWhiteSpace(x.Nombre) ? x.Usuario : x.Nombre, x.Consultas, x.Exitosas, x.Consultas - x.Exitosas, x.Gasto)).ToList();
        if (filas.Count < DatosPorUsuario.TopeUsuarios)
            return new DatosPorUsuario(vistas, new TotalesPorUsuario(vistas.Sum(f => f.Consultas), vistas.Sum(f => f.Exitosas), vistas.Sum(f => f.Fallidas), vistas.Sum(f => f.Gasto)), false);

        // Hay tantos usuarios como el tope o más: los totales se calculan sobre todo el periodo, no sobre las filas devueltas.
        var total = await periodo.GroupBy(_ => 1)
            .Select(g => new { Consultas = g.Count(), Exitosas = g.Count(x => x.Resultado == ResultadoConsumo.Exitosa), Gasto = g.Sum(x => x.PrecioCobrado) })
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        var usuarios = await periodo.Select(c => c.Usuario).Distinct().CountAsync(ct).ConfigureAwait(false);
        return new DatosPorUsuario(
            vistas, new TotalesPorUsuario(total?.Consultas ?? 0, total?.Exitosas ?? 0, (total?.Consultas ?? 0) - (total?.Exitosas ?? 0), total?.Gasto ?? 0m),
            usuarios > DatosPorUsuario.TopeUsuarios);
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> GastoPorHabilitacionAsync(Guid tenantId, DateTimeOffset desde, CancellationToken ct) =>
        await db.Consumos.AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.OcurridoEn >= desde)
            .GroupBy(c => c.HabilitacionId)
            .Select(g => new { Id = g.Key, Gasto = g.Sum(x => x.PrecioCobrado) })
            .ToDictionaryAsync(x => x.Id, x => x.Gasto, ct).ConfigureAwait(false);
}

internal sealed class AvisosEnviadosRepositorio(IrucDb db) : IAvisosEnviadosRepositorio
{
    public async Task<IReadOnlyList<FilaAvisoEnviado>> ListarAsync(Guid? tenantId, DateTimeOffset desde, DateTimeOffset hasta, int tope, CancellationToken ct)
    {
        tope = Math.Clamp(tope, 1, 500);

        // Una fila por aviso de cupo (80 % o 100 %): el número de correos lo guardó el envío; antes no existía y viene nulo.
        var cupo = await (
            from a in db.AvisosCupo.AsNoTracking()
            join h in db.Habilitaciones.AsNoTracking() on a.HabilitacionId equals h.Id
            join s in db.Servicios.AsNoTracking() on h.ServicioId equals s.Id
            where (tenantId == null || a.TenantId == tenantId) && a.CreadoEn >= desde && a.CreadoEn <= hasta
            orderby a.CreadoEn descending
            select new { a.Umbral, a.Estado, a.CreadoEn, a.EnviadoEn, a.Correos, Servicio = s.Nombre, Cliente = h.NombreCliente, a.TenantId })
            .Take(tope).ToListAsync(ct).ConfigureAwait(false);

        // Un aviso de recarga por destinatario: se agrupa por recarga y solo se cuenta (nunca se lee el correo).
        var recarga = await (
            from a in db.AvisosRecarga.AsNoTracking()
            join r in db.Recargas.AsNoTracking() on a.RecargaId equals r.Id
            join h in db.Habilitaciones.AsNoTracking() on r.HabilitacionId equals h.Id
            join s in db.Servicios.AsNoTracking() on r.ServicioId equals s.Id
            where (tenantId == null || a.TenantId == tenantId) && a.CreadoEn >= desde && a.CreadoEn <= hasta
            group a by new { a.RecargaId, a.TenantId, Servicio = s.Nombre, Cliente = h.NombreCliente } into g
            orderby g.Max(x => x.CreadoEn) descending
            select new
            {
                g.Key.TenantId, g.Key.Servicio, g.Key.Cliente, Correos = g.Count(),
                Pendientes = g.Count(x => x.Estado == EstadoAviso.Pendiente),
                Creado = g.Max(x => x.CreadoEn), Enviado = g.Max(x => x.EnviadoEn),
            })
            .Take(tope).ToListAsync(ct).ConfigureAwait(false);

        return
        [
            .. cupo.Select(a => new FilaAvisoEnviado(
                a.Umbral == EstadoDeCupo.UmbralAgotada ? AvisosEnviadosHandler.TipoCupo100 : AvisosEnviadosHandler.TipoCupo80,
                a.EnviadoEn ?? a.CreadoEn, a.Estado == EstadoAviso.Enviado, a.Correos, a.Servicio, a.Cliente, a.TenantId)),
            .. recarga.Select(a => new FilaAvisoEnviado(
                AvisosEnviadosHandler.TipoRecarga, a.Enviado ?? a.Creado, a.Pendientes == 0, a.Correos, a.Servicio, a.Cliente, a.TenantId)),
        ];
    }
}
