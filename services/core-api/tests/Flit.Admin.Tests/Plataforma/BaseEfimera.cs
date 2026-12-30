using Flit.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>Base efímera <c>flit_ddl_…</c>; se borra al terminar la prueba.</summary>
internal sealed class BaseEfimera : IAsyncDisposable
{
    public const string Migracion229 = "20261229120000_Epica15203_CotizacionCompania";
    public const string Migracion230 = "20261229130000_Epica15203_TarifarioOtEdicionYCobros";
    public const string Migracion231 = "20261229140000_Epica15203_SoatServicioYSnapshot";
    public const string Migracion232 = "20261229150000_Epica15203_Conciliacion";
    public const short Anio = 2097;
    private readonly string _admin;
    private readonly string _nombre;
    private readonly NpgsqlConnection _conexion;

    private BaseEfimera(string admin, string nombre, NpgsqlConnection conexion) =>
        (_admin, _nombre, _conexion) = (admin, nombre, conexion);

    public Guid Organismo { get; } = Guid.NewGuid();
    public Guid Tipo { get; } = Guid.NewGuid();
    public Guid Clase { get; private set; }
    public Guid OtraClase { get; private set; }

    public static async Task<BaseEfimera> CrearAsync(string hasta, CancellationToken ct)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__Core");
        cs.Should().NotBeNullOrWhiteSpace("estas pruebas corren contra PostgreSQL (ConnectionStrings__Core)");
        var admin = new NpgsqlConnectionStringBuilder(cs) { Database = "postgres", Pooling = false }.ConnectionString;
        var nombre = "flit_ddl_" + Guid.NewGuid().ToString("N")[..12];
        await EjecutarAsync(admin, $"CREATE DATABASE {nombre}", ct);

        var conexion = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(admin) { Database = nombre }.ConnectionString);
        var b = new BaseEfimera(admin, nombre, conexion);
        try
        {
            await conexion.OpenAsync(ct);
            await b.SqlAsync(ObjetosExternos);
            await b.AplicarAsync(Migracion229);
            await b.SembrarAsync();
            foreach (var siguiente in new[] { Migracion230, Migracion231, Migracion232 }.TakeWhile(m => string.CompareOrdinal(m, hasta) <= 0))
                await b.AplicarAsync(siguiente);
            return b;
        }
        catch
        {
            await b.DisposeAsync();
            throw;
        }
    }

    /// <summary>Lo que el DDL 229 referencia y crean migraciones anteriores, reducido a lo que usa.</summary>
    private const string ObjetosExternos =
        """
        CREATE SCHEMA admin; CREATE SCHEMA catalogs; CREATE SCHEMA tramites; CREATE SCHEMA identity;
        CREATE FUNCTION public.uuidv7() RETURNS uuid LANGUAGE sql VOLATILE AS 'SELECT gen_random_uuid()';
        CREATE FUNCTION public.trg_row_version() RETURNS trigger LANGUAGE plpgsql AS
            'BEGIN NEW.row_version := OLD.row_version + 1; RETURN NEW; END';
        CREATE FUNCTION public.trg_audit_log() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN NULL; END';
        CREATE TABLE identity.tenants (id uuid PRIMARY KEY);
        CREATE TABLE catalogs.transit_offices (id uuid PRIMARY KEY);
        CREATE TABLE tramites.procedure_types (id uuid PRIMARY KEY);
        CREATE TABLE tramites.procedure_instances (id uuid PRIMARY KEY, status varchar(30) NOT NULL DEFAULT 'borrador');
        """;

    private async Task SembrarAsync()
    {
        await SqlAsync(
            $"""
            INSERT INTO admin.company_tariff_years (year) VALUES ({Anio});
            INSERT INTO catalogs.transit_offices (id) VALUES ('{Organismo}');
            INSERT INTO tramites.procedure_types (id) VALUES ('{Tipo}');
            INSERT INTO catalogs.ot_tariff_procedure_codes (code, name) VALUES ('A1', 'A1'), ('A2', 'A2'), ('A3', 'A3');
            """);
        Clase = await EscalarAsync<Guid>("SELECT id FROM catalogs.vehicle_tariff_classes WHERE code = 'CARRO'");
        OtraClase = await EscalarAsync<Guid>("SELECT id FROM catalogs.vehicle_tariff_classes WHERE code = 'MOTO'");
    }

    private static Migration CargarMigracion(string id)
    {
        var tipo = typeof(FlitDbContext).Assembly.GetTypes().SingleOrDefault(t =>
            t.GetCustomAttributes(typeof(MigrationAttribute), false).Cast<MigrationAttribute>().Any(a => a.Id == id));
        tipo.Should().NotBeNull($"la migración {id} debe existir y ser descubrible por EF");
        return (Migration)Activator.CreateInstance(tipo!)!;
    }

    private static string Literal(Guid? id) => id is null ? "NULL" : $"'{id}'";

    /// <summary>Otra sesión en la misma base. Hay que cerrarla antes que esta.</summary>
    public async Task<NpgsqlConnection> OtraSesionAsync(CancellationToken ct)
    {
        var otra = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_admin) { Database = _nombre }.ConnectionString);
        await otra.OpenAsync(ct);
        return otra;
    }

    public Task AplicarAsync(string migracion) => EnTransaccionAsync(CargarMigracion(migracion).UpOperations);

    public Task RevertirAsync(string migracion) => EnTransaccionAsync(CargarMigracion(migracion).DownOperations);

    /// <summary>Lo que devuelve <paramref name="sql"/> al terminar la migración, aún dentro de su transacción.</summary>
    public async Task<string> ValorTrasAplicarAsync(string migracion, string sql)
    {
        var valor = string.Empty;
        await EnTransaccionAsync(CargarMigracion(migracion).UpOperations, async () => valor = await EscalarAsync<string>(sql));
        return valor;
    }

    private async Task EnTransaccionAsync(IReadOnlyList<MigrationOperation> operaciones, Func<Task>? alTerminar = null)
    {
        operaciones.Should().AllBeOfType<SqlOperation>("todo el esquema va en SQL");
        await using var tx = await _conexion.BeginTransactionAsync();
        foreach (var operacion in operaciones.Cast<SqlOperation>())
            await SqlAsync(operacion.Sql);
        if (alTerminar is not null)
            await alTerminar();
        await tx.CommitAsync();
    }

    public async Task<Guid> LoteAsync() => await EscalarAsync<Guid>(
        $"""
        INSERT INTO admin.transit_office_tariff_imports
            (tariff_year, transit_office_id, source_filename, source_title, source_office_code, status)
        VALUES ({Anio}, '{Organismo}', 'a.xlsx', 'Tarifas', '1', 'confirmed') RETURNING id
        """);

    public string InsertFila(
        string codigo, Guid? tipo = null, string tipoTexto = "TIPO", string variante = "", Guid? clase = null,
        bool vigente = true, string control = "OK", Guid? lote = null) =>
        $"""
        INSERT INTO admin.transit_office_tariff_rows
            (tariff_year, transit_office_id, import_id, template_procedure_code, variant, vehicle_tariff_class_id,
             flit_type_raw, procedure_type_id, total_cop, control_status, is_current)
        VALUES ({Anio}, '{Organismo}', {Literal(lote)}, '{codigo}', '{variante}', '{clase ?? Clase}',
            '{tipoTexto}', {Literal(tipo)}, 1000, '{control}', {vigente}) RETURNING id
        """;

    public Task<Guid> FilaAsync(
        string codigo, Guid? tipo = null, string tipoTexto = "TIPO", string variante = "", Guid? clase = null,
        bool vigente = true, string control = "OK", Guid? lote = null) =>
        EscalarAsync<Guid>(InsertFila(codigo, tipo, tipoTexto, variante, clase, vigente, control, lote));

    public string InsertCobro(
        string concepto, string aplica = "SI", string tipoValor = "FIJO", string monto = "NULL", string tasa = "NULL",
        string tramites = "", Guid? clase = null) =>
        $"""
        INSERT INTO admin.transit_office_additional_charges
            (tariff_year, transit_office_id, concept, concept_normalized, applies, procedures_text,
             vehicle_tariff_class_id, value_type, amount_cop, rate)
        VALUES ({Anio}, '{Organismo}', '{concepto}', '{concepto}', '{aplica}', '{tramites}',
            {Literal(clase)}, '{tipoValor}', {monto}, {tasa})
        """;

    public async Task RechazaAsync(string sql, string restriccion)
    {
        var act = () => SqlAsync(sql);
        (await act.Should().ThrowAsync<PostgresException>(sql)).Which.ConstraintName.Should().Be(restriccion, sql);
    }

    /// <summary>Columnas, restricciones, índices, disparadores, políticas y funciones de los esquemas de la épica.</summary>
    public Task<List<string>> EsquemaAsync() => ListaAsync(
        """
        WITH t AS (SELECT c.oid, n.nspname || '.' || c.relname AS relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                   WHERE n.nspname IN ('admin', 'catalogs', 'tramites') AND c.relkind = 'r')
        SELECT x FROM (
            SELECT t.relname || ' col ' || a.attname || ' ' || format_type(a.atttypid, a.atttypmod) || ' ' || a.attnotnull
                || ' ' || COALESCE(pg_get_expr(d.adbin, d.adrelid), '') AS x
            FROM t JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum > 0 AND NOT a.attisdropped
            LEFT JOIN pg_attrdef d ON d.adrelid = t.oid AND d.adnum = a.attnum
            UNION ALL
            SELECT t.relname || ' con ' || c.conname || ' ' || pg_get_constraintdef(c.oid) FROM t JOIN pg_constraint c ON c.conrelid = t.oid
            UNION ALL
            SELECT t.relname || ' idx ' || pg_get_indexdef(i.indexrelid) FROM t JOIN pg_index i ON i.indrelid = t.oid
            UNION ALL
            SELECT t.relname || ' trg ' || pg_get_triggerdef(g.oid) FROM t JOIN pg_trigger g ON g.tgrelid = t.oid AND NOT g.tgisinternal
            UNION ALL
            SELECT t.relname || ' rls ' || p.polname || ' ' || pg_get_expr(p.polqual, p.polrelid) FROM t JOIN pg_policy p ON p.polrelid = t.oid
            UNION ALL
            SELECT 'fn ' || pg_get_functiondef(f.oid) FROM pg_proc f JOIN pg_namespace n ON n.oid = f.pronamespace WHERE n.nspname = 'tramites'
        ) s ORDER BY x
        """);

    public async Task SqlAsync(string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, _conexion);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<T> EscalarAsync<T>(string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, _conexion);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task<List<string>> ListaAsync(string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, _conexion);
        await using var lector = await cmd.ExecuteReaderAsync();
        var filas = new List<string>();
        while (await lector.ReadAsync())
            filas.Add(lector.GetString(0));
        return filas;
    }

    /// <summary>Las columnas del modelo EF son las de la base, con su tipo y nulabilidad.</summary>
    public async Task ModeloIgualALaBaseAsync(string esquema, string tabla)
    {
        await using var db = ContextoDeModelo();
        var entidad = db.GetService<IDesignTimeModel>().Model.GetEntityTypes()
            .SingleOrDefault(e => e.GetSchema() == esquema && e.GetTableName() == tabla);
        entidad.Should().NotBeNull($"{esquema}.{tabla} debe estar mapeada");
        var id = StoreObjectIdentifier.Table(tabla, esquema);

        entidad!.GetProperties()
            .Select(p => $"{p.GetColumnName(id)} {p.GetColumnType().Replace("varchar", "character varying", StringComparison.Ordinal)} {(p.IsNullable ? "null" : "not null")}")
            .Should().BeEquivalentTo(await ListaAsync(
                $"""
                SELECT attname || ' ' || format_type(atttypid, atttypmod) || CASE WHEN attnotnull THEN ' not null' ELSE ' null' END
                FROM pg_attribute WHERE attrelid = '{esquema}.{tabla}'::regclass AND attnum > 0 AND NOT attisdropped
                """));
        entidad.FindProperty("RowVersion")!.IsConcurrencyToken.Should().BeTrue();
    }

    /// <summary>
    /// El snapshot de EF trae la tabla con las mismas columnas (tipo y nulabilidad) e índices (unicidad y filtro) que
    /// el modelo.
    /// </summary>
    public static void SnapshotAlDia(string esquema, string tabla)
    {
        using var db = ContextoDeModelo();
        var entidad = db.GetService<IDesignTimeModel>().Model.GetEntityTypes()
            .SingleOrDefault(e => e.GetSchema() == esquema && e.GetTableName() == tabla);
        entidad.Should().NotBeNull($"{esquema}.{tabla} debe estar mapeada");
        var enSnapshot = db.GetService<IMigrationsAssembly>().ModelSnapshot!.Model.FindEntityType(entidad!.Name);

        enSnapshot.Should().NotBeNull($"{esquema}.{tabla} debe estar en el snapshot");
        Columnas(enSnapshot!).Should().BeEquivalentTo(Columnas(entidad));
        Indices(enSnapshot!).Should().BeEquivalentTo(Indices(entidad));

        static IEnumerable<string> Columnas(IReadOnlyEntityType e) =>
            e.GetProperties().Select(p => $"{p.GetColumnName()} {p.GetColumnType()} {(p.IsColumnNullable() ? "null" : "not null")}");
        static IEnumerable<string> Indices(IReadOnlyEntityType e) =>
            e.GetIndexes().Select(i => $"{i.GetDatabaseName()} {i.IsUnique} {i.GetFilter()}");
    }

    private static FlitDbContext ContextoDeModelo() =>
        new((DbContextOptions<FlitDbContext>)NpgsqlConventions.Apply(
            new DbContextOptionsBuilder<FlitDbContext>(),
            "Host=localhost;Database=flit_model_only;Username=none;Password=none").Options);

    public async ValueTask DisposeAsync()
    {
        await _conexion.DisposeAsync();
        await EjecutarAsync(_admin, $"DROP DATABASE IF EXISTS {_nombre} WITH (FORCE)", CancellationToken.None);
    }

    private static async Task EjecutarAsync(string cs, string sql, CancellationToken ct)
    {
        await using var conexion = new NpgsqlConnection(cs);
        await conexion.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, conexion);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
