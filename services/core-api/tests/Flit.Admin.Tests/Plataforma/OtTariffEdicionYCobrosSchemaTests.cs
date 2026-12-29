using Flit.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;
using Xunit;

namespace Flit.Admin.Tests.Plataforma;

/// <summary>
/// HU #15316 — DDL 230 (origen y retiro de filas, avisos del lote y cobros adicionales) contra PostgreSQL real.
/// Cada prueba crea una base efímera con las tablas externas mínimas y el DDL 229, porque aquí se aplica, se
/// repite y se revierte DDL: hacerlo sobre la base compartida bloquearía a las demás clases.
/// </summary>
public sealed class OtTariffEdicionYCobrosSchemaTests
{
    private const string Migracion229 = "20261229120000_Epica15203_CotizacionCompania";
    private const string Migracion230 = "20261229130000_Epica15203_TarifarioOtEdicionYCobros";
    private const long Maximo = 999_999_999_999;

    private static readonly string[] Importes =
    [
        "total_cop", "organism_rights_cop", "ministry_rights_cop", "runt_rights_cop", "cupl_cop",
        "license_or_plate_cop", "plate_species_cop", "plate_issue_cop", "provisional_permit_cop",
        "taxi_stickers_cop", "operation_card_cop",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── Filas ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Filas_OrigenPorDefectoImport_YSoloLosTresValores()
    {
        await using var b = await Base.CrearAsync(con230: true, Ct);
        var fila = await b.FilaAsync("A1");

        (await b.EscalarAsync<string>($"SELECT origin FROM admin.transit_office_tariff_rows WHERE id = '{fila}'")).Should().Be("import");
        foreach (var origen in new[] { "manual", "import_edited", "import" })
            await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET origin = '{origen}' WHERE id = '{fila}'");
        await b.RechazaAsync(
            $"UPDATE admin.transit_office_tariff_rows SET origin = 'otro' WHERE id = '{fila}'",
            "ck_transit_office_tariff_rows_origin");
    }

    [Fact]
    public async Task Filas_UnaFilaVigenteNoPuedeTenerFechaDeRetiro()
    {
        await using var b = await Base.CrearAsync(con230: true, Ct);
        var fila = await b.FilaAsync("A1");

        await b.RechazaAsync(
            $"UPDATE admin.transit_office_tariff_rows SET retired_at = now() WHERE id = '{fila}'",
            "ck_transit_office_tariff_rows_retired");
        await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET is_current = false, retired_at = now() WHERE id = '{fila}'");
    }

    [Fact]
    public async Task Filas_ElLoteQueLasRetiraTieneLlaveForanea_YBorrarloDejaNull()
    {
        await using var b = await Base.CrearAsync(con230: true, Ct);
        var lote = await b.LoteAsync();
        var fila = await b.FilaAsync("A1", vigente: false);

        await b.RechazaAsync(
            $"UPDATE admin.transit_office_tariff_rows SET retired_by_import_id = '{Guid.NewGuid()}' WHERE id = '{fila}'",
            "fk_transit_office_tariff_rows_retired_by_import");
        await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET retired_by_import_id = '{lote}' WHERE id = '{fila}'");
        await b.SqlAsync($"DELETE FROM admin.transit_office_tariff_imports WHERE id = '{lote}'");
        (await b.EscalarAsync<long>(
            $"SELECT count(*) FROM admin.transit_office_tariff_rows WHERE id = '{fila}' AND retired_by_import_id IS NULL")).Should().Be(1);
    }

    [Fact]
    public async Task Filas_ElControlAdmiteRevisar_YSigueRechazandoOtros()
    {
        await using var b = await Base.CrearAsync(con230: true, Ct);
        var fila = await b.FilaAsync("A1");

        foreach (var control in new[] { "REVISAR", "SIN DESGLOSE", "TOTAL EN CERO", "FALTA TOTAL", "OK" })
            await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET control_status = '{control}' WHERE id = '{fila}'");
        await b.RechazaAsync(
            $"UPDATE admin.transit_office_tariff_rows SET control_status = 'DUPLICADO' WHERE id = '{fila}'",
            "ck_transit_office_tariff_rows_control_status");
    }

    [Fact]
    public async Task C5_ImportesDeLaFila_EntreCeroYElMaximo()
    {
        await using var b = await Base.CrearAsync(con230: true, Ct);
        var fila = await b.FilaAsync("A1");

        foreach (var columna in Importes)
        {
            var check = "ck_transit_office_tariff_rows_" + columna[..^"_cop".Length];
            foreach (var valido in new[] { "0", $"{Maximo}", "NULL" })
                await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET {columna} = {valido} WHERE id = '{fila}'");
            foreach (var invalido in new[] { -1, Maximo + 1, long.MaxValue })
            {
                await b.RechazaAsync(
                    $"UPDATE admin.transit_office_tariff_rows SET {columna} = {invalido} WHERE id = '{fila}'", check);
            }
        }
    }

    [Fact]
    public async Task H6_UnSoloPrecioBasePorTipoFlitYClase()
    {
        await using var b = await Base.CrearAsync(con230: true, Ct);
        await b.FilaAsync("A1", tipo: b.Tipo);

        await b.RechazaAsync(b.InsertFila("A2", tipo: b.Tipo), "uq_transit_office_tariff_rows_type_class_current");
        await b.FilaAsync("A2", tipo: b.Tipo, variante: "Electrico");
        await b.FilaAsync("A2", tipo: b.Tipo, vigente: false);
        await b.FilaAsync("A2", tipo: b.Tipo, clase: b.OtraClase);
        await b.FilaAsync("A2");
        await b.FilaAsync("A3");
    }

    // ── Lotes ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Lotes_ValoresPorDefecto_YRestricciones()
    {
        await using var b = await Base.CrearAsync(con230: true, Ct);
        var lote = await b.LoteAsync();
        string Set(string cambio) => $"UPDATE admin.transit_office_tariff_imports SET {cambio} WHERE id = '{lote}'";

        (await b.EscalarAsync<string>(
            $"""
            SELECT concat_ws('|', source_format, sin_tipo_activo_count, variante_count, control_no_ok_count,
                tipo_no_reconocido_count, manual_updated_count, manual_retired_count,
                additional_charge_count IS NULL, file_tax_flag IS NULL, base_fingerprint IS NULL, preview_notices::text)
            FROM admin.transit_office_tariff_imports WHERE id = '{lote}'
            """)).Should().Be("single_sheet|0|0|0|0|0|0|t|t|t|{}");

        await b.SqlAsync(Set("source_format = 'workbook'"));
        await b.RechazaAsync(Set("source_format = 'csv'"), "ck_transit_office_tariff_imports_source_format");
        foreach (var marca in new[] { "SI", "NO", "POR_CONFIRMAR" })
            await b.SqlAsync(Set($"file_tax_flag = '{marca}'"));
        await b.RechazaAsync(Set("file_tax_flag = 'QUIZA'"), "ck_transit_office_tariff_imports_file_tax_flag");
        foreach (var conteo in new[]
                 {
                     "row_count", "inserted_count", "updated_count", "retired_count", "sin_tipo_activo_count",
                     "variante_count", "control_no_ok_count", "tipo_no_reconocido_count", "manual_updated_count",
                     "manual_retired_count", "additional_charge_count",
                 })
        {
            await b.RechazaAsync(Set($"{conteo} = -1"), "ck_transit_office_tariff_imports_counts");
        }
    }

    [Fact]
    public async Task H8_RellenaLosConteosDeLosLotesExistentes_YRepetirElScriptNoLosRecalcula()
    {
        await using var b = await Base.CrearAsync(con230: false, Ct);
        var lote = await b.LoteAsync();
        var vacio = await b.LoteAsync();
        await b.FilaAsync("A1", tipoTexto: "SIN TIPO ACTIVO", lote: lote);
        await b.FilaAsync("A2", tipoTexto: "SIN TIPO ACTIVO", lote: lote, vigente: false, control: "SIN DESGLOSE");
        await b.FilaAsync("A1", tipoTexto: "VARIANTE", lote: lote, variante: "Electrico");
        await b.FilaAsync("A3", tipoTexto: "MATRICULA_NUEVA", lote: lote);
        const string conteos =
            "SELECT concat_ws('|', sin_tipo_activo_count, variante_count, control_no_ok_count) FROM admin.transit_office_tariff_imports WHERE id = ";

        await b.AplicarAsync(Migracion230);
        (await b.EscalarAsync<string>($"{conteos}'{lote}'")).Should().Be("2|1|1");
        (await b.EscalarAsync<string>($"{conteos}'{vacio}'")).Should().Be("0|0|0");

        await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET flit_type_raw = 'MATRICULA_NUEVA', control_status = 'OK' WHERE import_id = '{lote}'");
        await b.AplicarAsync(Migracion230);
        (await b.EscalarAsync<string>($"{conteos}'{lote}'")).Should().Be("2|1|1", "el historial del lote no cambia al editar sus filas");
    }

    // ── Cobros adicionales ──────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Cobros_ValoresYCombinacionesPermitidas()
    {
        await using var b = await Base.CrearAsync(con230: true, Ct);

        await b.SqlAsync(b.InsertCobro("FIJO CERO", monto: "0"));
        await b.SqlAsync(b.InsertCobro("FIJO MAXIMO", monto: $"{Maximo}"));
        await b.SqlAsync(b.InsertCobro("POR ANIO", tipoValor: "POR_ANIO", monto: "5000"));
        await b.SqlAsync(b.InsertCobro("PORCENTAJE", tipoValor: "PORCENTAJE_AVALUO", tasa: "0.010000"));
        await b.SqlAsync(b.InsertCobro("LIQUIDACION", aplica: "POR_CONFIRMAR", tipoValor: "SEGUN_LIQUIDACION"));
        await b.SqlAsync(b.InsertCobro("SI SIN VALOR"));
        await b.SqlAsync(b.InsertCobro("NO APLICA", aplica: "NO_APLICA"));

        await b.RechazaAsync(b.InsertCobro("X", monto: "-1"), "ck_transit_office_additional_charges_amount");
        await b.RechazaAsync(b.InsertCobro("X", monto: $"{Maximo + 1}"), "ck_transit_office_additional_charges_amount");
        await b.RechazaAsync(b.InsertCobro("X", tipoValor: "PORCENTAJE_AVALUO", tasa: "1.000001"), "ck_transit_office_additional_charges_rate");
        await b.RechazaAsync(b.InsertCobro("X", tipoValor: "PORCENTAJE_AVALUO", tasa: "-0.01"), "ck_transit_office_additional_charges_rate");
        await b.RechazaAsync(b.InsertCobro("X", tipoValor: "SEGUN_LIQUIDACION", monto: "1"), "ck_transit_office_additional_charges_value");
        await b.RechazaAsync(b.InsertCobro("X", tasa: "0.5"), "ck_transit_office_additional_charges_value");
        await b.RechazaAsync(b.InsertCobro("X", aplica: "NO_APLICA", monto: "0"), "ck_transit_office_additional_charges_value");
        await b.RechazaAsync(b.InsertCobro("X", aplica: "TAL VEZ"), "ck_transit_office_additional_charges_applies");
        await b.RechazaAsync(b.InsertCobro("X", tipoValor: "OTRO"), "ck_transit_office_additional_charges_value_type");
        await b.RechazaAsync(b.InsertCobro("RETENCION EN LA FUENTE 1%"), "ck_transit_office_additional_charges_no_retention");
        await b.RechazaAsync("UPDATE admin.transit_office_additional_charges SET origin = 'otro'", "ck_transit_office_additional_charges_origin");
        await b.RechazaAsync("UPDATE admin.transit_office_additional_charges SET retired_at = now()", "ck_transit_office_additional_charges_retired");
    }

    [Fact]
    public async Task Cobros_UnicosMientrasEstanVigentes_YTodasLasClasesCuentaComoUnaClase()
    {
        await using var b = await Base.CrearAsync(con230: true, Ct);
        const string unico = "uq_transit_office_additional_charges_current";

        await b.SqlAsync(b.InsertCobro("GRUA", tramites: "Todos"));
        await b.RechazaAsync(b.InsertCobro("GRUA", tramites: "TODOS"), unico);
        await b.SqlAsync(b.InsertCobro("GRUA", tramites: "Traspaso"));
        await b.SqlAsync(b.InsertCobro("GRUA", tramites: "Todos", clase: b.Clase));
        await b.RechazaAsync(b.InsertCobro("GRUA", tramites: "Todos", clase: b.Clase), unico);

        await b.SqlAsync("UPDATE admin.transit_office_additional_charges SET is_current = false, retired_at = now()");
        await b.SqlAsync(b.InsertCobro("GRUA", tramites: "Todos"));
    }

    [Fact]
    public async Task Cobros_LlavesForaneasConIndice_Disparadores_YSinTenant()
    {
        await using var b = await Base.CrearAsync(con230: true, Ct);

        (await b.ListaAsync(
            """
            SELECT c.conname || ':' || c.confdeltype::text || c.confupdtype::text FROM pg_constraint c
            WHERE c.contype = 'f' AND c.conrelid = 'admin.transit_office_additional_charges'::regclass
            """)).Should().BeEquivalentTo(
            "fk_transit_office_additional_charges_years:rr",
            "fk_transit_office_additional_charges_transit_offices:rr",
            "fk_transit_office_additional_charges_imports:nr",
            "fk_transit_office_additional_charges_classes:rr",
            "fk_transit_office_additional_charges_retired_by_import:nr");
        (await b.ListaAsync(
            """
            SELECT c.conname::text FROM pg_constraint c
            WHERE c.contype = 'f'
              AND c.conrelid IN ('admin.transit_office_additional_charges'::regclass, 'admin.transit_office_tariff_rows'::regclass)
              AND NOT EXISTS (SELECT 1 FROM pg_index i WHERE i.indrelid = c.conrelid AND i.indpred IS NULL AND i.indkey[0] = c.conkey[1])
            """)).Should().BeEmpty("cada llave foránea lleva índice (A9)");
        (await b.ListaAsync(
            "SELECT tgname::text FROM pg_trigger WHERE NOT tgisinternal AND tgrelid = 'admin.transit_office_additional_charges'::regclass"))
            .Should().BeEquivalentTo(
                "tr_transit_office_additional_charges_row_version", "tr_transit_office_additional_charges_audit");
        (await b.ListaAsync(
            "SELECT attname::text FROM pg_attribute WHERE attrelid = 'admin.transit_office_additional_charges'::regclass AND attname = 'tenant_id'"))
            .Should().BeEmpty("tabla global de plataforma (ADR-0107)");

        await b.SqlAsync(b.InsertCobro("GRUA"));
        await b.SqlAsync("UPDATE admin.transit_office_additional_charges SET observation = 'x'");
        (await b.EscalarAsync<long>("SELECT row_version FROM admin.transit_office_additional_charges")).Should().Be(1);
    }

    // ── Ciclo de la migración ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AplicarDosVeces_NoFalla_NiCambiaElEsquemaNiLosDatos()
    {
        await using var b = await Base.CrearAsync(con230: true, Ct);
        await b.FilaAsync("A1", tipo: b.Tipo, control: "REVISAR");
        await b.SqlAsync(b.InsertCobro("GRUA"));
        var antes = await b.EsquemaAsync();

        await b.AplicarAsync(Migracion230);

        (await b.EsquemaAsync()).Should().Equal(antes);
        (await b.EscalarAsync<long>("SELECT count(*) FROM admin.transit_office_tariff_rows WHERE control_status = 'REVISAR'")).Should().Be(1);
        (await b.EscalarAsync<long>("SELECT count(*) FROM admin.transit_office_additional_charges")).Should().Be(1);
    }

    [Fact]
    public async Task Down_DejaElEsquemaDel229_ConvierteRevisarEnOk_YPermiteVolverASubir()
    {
        await using var b = await Base.CrearAsync(con230: false, Ct);
        var esquema229 = await b.EsquemaAsync();
        await b.AplicarAsync(Migracion230);
        var esquema230 = await b.EsquemaAsync();
        var fila = await b.FilaAsync("A1", control: "REVISAR");
        await b.SqlAsync(b.InsertCobro("GRUA"));

        await b.RevertirAsync(Migracion230);

        (await b.EsquemaAsync()).Should().Equal(esquema229);
        (await b.EscalarAsync<string>($"SELECT control_status FROM admin.transit_office_tariff_rows WHERE id = '{fila}'")).Should().Be("OK");

        await b.AplicarAsync(Migracion230);
        (await b.EsquemaAsync()).Should().BeEquivalentTo(esquema230);
    }

    [Theory]
    [InlineData("importe", "fuera del rango")]
    [InlineData("duplicado", "mismo tipo FLIT y clase")]
    public async Task DatosPreviosQueNoCumplen_DetienenLaMigracionConMensajeClaro(string caso, string mensaje)
    {
        await using var b = await Base.CrearAsync(con230: false, Ct);
        var fila = await b.FilaAsync("A1", tipo: b.Tipo);
        if (caso == "importe")
            await b.SqlAsync($"UPDATE admin.transit_office_tariff_rows SET cupl_cop = {Maximo + 1} WHERE id = '{fila}'");
        else
            await b.FilaAsync("A2", tipo: b.Tipo);
        var antes = await b.EsquemaAsync();

        var act = () => b.AplicarAsync(Migracion230);

        (await act.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain(mensaje);
        (await b.EsquemaAsync()).Should().Equal(antes, "la migración es transaccional: no deja nada a medias");
    }

    // ── Modelo EF ───────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ElModeloEf_TieneLasMismasColumnasQueLaBase()
    {
        await using var b = await Base.CrearAsync(con230: true, Ct);
        await using var db = ContextoDeModelo();
        var modelo = db.GetService<IDesignTimeModel>().Model;

        foreach (var tabla in new[]
                 {
                     "transit_office_tariff_rows", "transit_office_tariff_imports", "transit_office_additional_charges",
                 })
        {
            var entidad = modelo.GetEntityTypes().SingleOrDefault(e => e.GetSchema() == "admin" && e.GetTableName() == tabla);
            entidad.Should().NotBeNull($"admin.{tabla} debe estar mapeada");
            var id = StoreObjectIdentifier.Table(tabla, "admin");

            entidad!.GetProperties()
                .Select(p => $"{p.GetColumnName(id)} {Tipo(p.GetColumnType())} {(p.IsNullable ? "null" : "not null")}")
                .Should().BeEquivalentTo(await b.ListaAsync(
                    $"""
                    SELECT attname || ' ' || format_type(atttypid, atttypmod) || CASE WHEN attnotnull THEN ' not null' ELSE ' null' END
                    FROM pg_attribute WHERE attrelid = 'admin.{tabla}'::regclass AND attnum > 0 AND NOT attisdropped
                    """));
            entidad.FindProperty("RowVersion")!.IsConcurrencyToken.Should().BeTrue();
        }
    }

    [Fact]
    public void ElSnapshot_NoTieneDiferenciasSobreLasTablasDelTarifario()
    {
        using var db = ContextoDeModelo();
        var snapshot = db.GetService<IMigrationsAssembly>().ModelSnapshot!.Model;

        foreach (var entidad in db.GetService<IDesignTimeModel>().Model.GetEntityTypes()
                     .Where(e => e.GetTableName() is "transit_office_tariff_rows" or "transit_office_tariff_imports"
                         or "transit_office_additional_charges"))
        {
            var enSnapshot = snapshot.FindEntityType(entidad.Name);
            enSnapshot.Should().NotBeNull($"{entidad.GetTableName()} debe estar en el snapshot");
            enSnapshot!.GetProperties().Select(p => p.GetColumnName())
                .Should().BeEquivalentTo(entidad.GetProperties().Select(p => p.GetColumnName()));
            enSnapshot.GetIndexes().Select(i => i.GetDatabaseName())
                .Should().BeEquivalentTo(entidad.GetIndexes().Select(i => i.GetDatabaseName()));
        }

        snapshot.GetEntityTypes().Should().Contain(e => e.GetTableName() == "transit_office_additional_charges");
    }

    private static string Tipo(string tipo) => tipo.Replace("varchar", "character varying", StringComparison.Ordinal);

    private static FlitDbContext ContextoDeModelo() =>
        new((DbContextOptions<FlitDbContext>)NpgsqlConventions.Apply(
            new DbContextOptionsBuilder<FlitDbContext>(),
            "Host=localhost;Database=flit_model_only;Username=none;Password=none").Options);

    private static Migration CargarMigracion(string id)
    {
        var tipo = typeof(FlitDbContext).Assembly.GetTypes().SingleOrDefault(t =>
            t.GetCustomAttributes(typeof(MigrationAttribute), false).Cast<MigrationAttribute>().Any(a => a.Id == id));
        tipo.Should().NotBeNull($"la migración {id} debe existir y ser descubrible por EF");
        return (Migration)Activator.CreateInstance(tipo!)!;
    }

    private static string Literal(Guid? id) => id is null ? "NULL" : $"'{id}'";

    /// <summary>Base efímera <c>flit_ddl230_…</c>; se borra al terminar la prueba.</summary>
    private sealed class Base : IAsyncDisposable
    {
        private const short Anio = 2097;
        private readonly string _admin;
        private readonly string _nombre;
        private readonly NpgsqlConnection _conexion;

        private Base(string admin, string nombre, NpgsqlConnection conexion) =>
            (_admin, _nombre, _conexion) = (admin, nombre, conexion);

        public Guid Organismo { get; } = Guid.NewGuid();
        public Guid Tipo { get; } = Guid.NewGuid();
        public Guid Clase { get; private set; }
        public Guid OtraClase { get; private set; }

        public static async Task<Base> CrearAsync(bool con230, CancellationToken ct)
        {
            var cs = Environment.GetEnvironmentVariable("ConnectionStrings__Core");
            cs.Should().NotBeNullOrWhiteSpace("estas pruebas corren contra PostgreSQL (ConnectionStrings__Core)");
            var admin = new NpgsqlConnectionStringBuilder(cs) { Database = "postgres", Pooling = false }.ConnectionString;
            var nombre = "flit_ddl230_" + Guid.NewGuid().ToString("N")[..12];
            await EjecutarAsync(admin, $"CREATE DATABASE {nombre}", ct);

            var conexion = new NpgsqlConnection(
                new NpgsqlConnectionStringBuilder(admin) { Database = nombre }.ConnectionString);
            var b = new Base(admin, nombre, conexion);
            try
            {
                await conexion.OpenAsync(ct);
                await b.SqlAsync(ObjetosExternos);
                await b.AplicarAsync(Migracion229);
                await b.SembrarAsync();
                if (con230)
                    await b.AplicarAsync(Migracion230);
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
            CREATE TABLE tramites.procedure_instances (id uuid PRIMARY KEY);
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

        public Task AplicarAsync(string migracion) => EnTransaccionAsync(CargarMigracion(migracion).UpOperations);

        public Task RevertirAsync(string migracion) => EnTransaccionAsync(CargarMigracion(migracion).DownOperations);

        private async Task EnTransaccionAsync(IReadOnlyList<MigrationOperation> operaciones)
        {
            operaciones.Should().AllBeOfType<SqlOperation>("todo el esquema va en SQL");
            await using var tx = await _conexion.BeginTransactionAsync();
            foreach (var operacion in operaciones.Cast<SqlOperation>())
                await SqlAsync(operacion.Sql);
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

        /// <summary>Columnas, restricciones, índices y disparadores de las tablas del tarifario.</summary>
        public Task<List<string>> EsquemaAsync() => ListaAsync(
            """
            WITH t AS (SELECT c.oid, c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                       WHERE n.nspname = 'admin' AND c.relkind = 'r')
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
}
