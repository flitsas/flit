using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Consultas.Bus;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Api.Persistence.Configuraciones;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Tests.Aislamiento;
using Flit.Diagnostico.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using TableroAyudas = Flit.Diagnostico.Tests.Tablero.Tablero;

namespace Flit.Diagnostico.Tests.Consultas;

/// <summary>
/// HU #14959, B8 (plan de corrección de flota 2c, D10 y D10.1) — regla del mismo día del impuesto en Diagnóstico. El envío automático
/// de la celda de impuesto se omite solo si la ÚLTIMA consulta de impuesto de hoy (día en America/Bogota) de esa placa y de la MISMA
/// compañía quedó en paz y salvo o sin obligación (N/A <c>YA_LIQUIDADA_HOY</c>, «Ya consultado hoy: paz y salvo») o sigue en curso
/// (N/A <c>EN_CURSO_HOY</c>, «Consulta de impuesto en curso hoy», D10.3). Si
/// quedó con deuda o en error, se consulta el portal de nuevo. Lo de otra compañía nunca cuenta. PostgreSQL real; placa ficticia
/// TST901 (la de <see cref="SolicitudImpuestoTests.SembrarAsync"/>); la consulta anterior va en otro lote de la misma placa.
/// </summary>
/// <example>
/// <code>
/// scripts/dev/t.sh dotnet services/core-diagnostico/tests/Flit.Diagnostico.Tests/Flit.Diagnostico.Tests.csproj --filter FullyQualifiedName~ReglaMismoDiaDiagnosticoTests
/// </code>
/// </example>
public sealed class ReglaMismoDiaDiagnosticoTests
{
    internal const string ConDeuda =
        """{"monto_total":250000,"tiene_deuda":true,"departamento_codigo":"05","vigencias":[{"anio":2026,"valor":250000,"pagada":false}]}""";

    internal const string PazYSalvo =
        """{"monto_total":0,"tiene_deuda":false,"departamento_codigo":"05","vigencias":[{"anio":2026,"valor":250000,"pagada":true}]}""";

    internal const string SinObligacion = """{"monto_total":null,"tiene_deuda":false,"departamento_codigo":"05","vigencias":[]}""";

    // Escenario «la última del día quedó con deuda»: se consulta el portal de nuevo (la celda sale EN_CURSO con su trabajo).
    [Fact]
    public async Task La_ultima_del_dia_con_deuda_vuelve_a_consultar_el_portal()
    {
        var ct = TestContext.Current.CancellationToken;
        var reloj = new RelojManual();
        await using var api = await MotorNa.ArrancarAsync(b => b.Services.AddSingleton<TimeProvider>(reloj));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var ahora = MediodiaDeManana(reloj);
        await PreviaAsync(sembrado.Empresa, EstadoCelda.Completado, ConDeuda, ahora.AddMinutes(-30), ct);

        var (publicadas, celda) = await PublicarAsync(api, sembrado.Empresa, sembrado.ImpuestoId, ct);

        publicadas.Should().BeGreaterThan(0, "con deuda se vuelve a consultar");
        (celda.Estado, celda.MotivoNa, celda.ReutilizadaDeId).Should().Be((EstadoCelda.EnCurso, (MotivoNa?)null, (Guid?)null), "no copia el resultado con deuda");
        celda.TrabajoId.Should().NotBeNull();
        (await OutboxDePrueba.TrabajosAsync(api, ct)).Should().ContainSingle(t => t.ConsultaId == sembrado.ImpuestoId);
    }

    // Escenario «la última del día quedó en paz y salvo»: no se reenvía y la celda dice «Ya consultado hoy: paz y salvo».
    [Fact]
    public async Task La_ultima_del_dia_en_paz_y_salvo_no_reenvia_y_queda_ya_consultado_hoy()
    {
        var ct = TestContext.Current.CancellationToken;
        var reloj = new RelojManual();
        await using var api = await MotorNa.ArrancarAsync(b => b.Services.AddSingleton<TimeProvider>(reloj));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var ahora = MediodiaDeManana(reloj);
        await PreviaAsync(sembrado.Empresa, EstadoCelda.Completado, ConDeuda, ahora.AddMinutes(-60), ct, "Lote de las 08:00");
        await PreviaAsync(sembrado.Empresa, EstadoCelda.Completado, PazYSalvo, ahora.AddMinutes(-10), ct, "Lote de las 09:00");

        var (publicadas, celda) = await PublicarAsync(api, sembrado.Empresa, sembrado.ImpuestoId, ct);

        publicadas.Should().Be(0);
        (celda.Estado, celda.MotivoNa, celda.TrabajoId).Should().Be((EstadoCelda.Na, (MotivoNa?)MotivoNa.YaLiquidadaHoy, (Guid?)null));
        (await OutboxDePrueba.TrabajosAsync(api, ct)).Should().NotContain(t => t.ConsultaId == sembrado.ImpuestoId);
        RotulosDiagnostico.MotivosNa["YA_LIQUIDADA_HOY"].Should().Be("Ya consultado hoy: paz y salvo");
    }

    // Escenario técnico «en curso» (D10.3): la última de hoy de la placa sigue en vuelo; el envío automático se omite y la celda queda
    // N/A EN_CURSO_HOY («Consulta de impuesto en curso hoy»), no YA_LIQUIDADA_HOY: todavía no se sabe si está en paz y salvo.
    [Fact]
    public async Task La_ultima_del_dia_en_curso_omite_el_envio_y_queda_en_curso_hoy()
    {
        var ct = TestContext.Current.CancellationToken;
        var reloj = new RelojManual();
        await using var api = await MotorNa.ArrancarAsync(b => b.Services.AddSingleton<TimeProvider>(reloj));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var ahora = MediodiaDeManana(reloj);
        await PreviaAsync(sembrado.Empresa, EstadoCelda.EnCurso, null, ahora.AddMinutes(-2), ct);

        var (publicadas, celda) = await PublicarAsync(api, sembrado.Empresa, sembrado.ImpuestoId, ct);

        publicadas.Should().Be(0);
        (celda.Estado, celda.TrabajoId).Should().Be((EstadoCelda.Na, (Guid?)null));
        celda.MotivoNa.Should().NotBeNull();
        CodigosDeEnum.Codigo(celda.MotivoNa!.Value).Should().Be("EN_CURSO_HOY");
        RotulosDiagnostico.MotivosNa.GetValueOrDefault("EN_CURSO_HOY").Should().Be("Consulta de impuesto en curso hoy");
        (await OutboxDePrueba.TrabajosAsync(api, ct)).Should().NotContain(t => t.ConsultaId == sembrado.ImpuestoId);
    }

    // D10.3 — en paz y salvo de la mañana seguida de una en curso: manda la última, que está en curso (EN_CURSO_HOY).
    [Fact]
    public async Task Paz_y_salvo_seguida_de_una_en_curso_queda_en_curso_hoy()
    {
        var ct = TestContext.Current.CancellationToken;
        var reloj = new RelojManual();
        await using var api = await MotorNa.ArrancarAsync(b => b.Services.AddSingleton<TimeProvider>(reloj));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var ahora = MediodiaDeManana(reloj);
        await PreviaAsync(sembrado.Empresa, EstadoCelda.Completado, PazYSalvo, ahora.AddMinutes(-60), ct, "Lote en paz y salvo");
        await PreviaAsync(sembrado.Empresa, EstadoCelda.EnCurso, null, ahora.AddMinutes(-3), ct, "Lote en curso");

        var (publicadas, celda) = await PublicarAsync(api, sembrado.Empresa, sembrado.ImpuestoId, ct);

        publicadas.Should().Be(0);
        celda.Estado.Should().Be(EstadoCelda.Na);
        CodigosDeEnum.Codigo(celda.MotivoNa!.Value).Should().Be("EN_CURSO_HOY");
    }

    // Escenario técnico «sin obligación»: la última de hoy no tiene deuda ni vigencias; el envío automático se omite.
    [Fact]
    public async Task La_ultima_del_dia_sin_obligacion_omite_el_envio()
    {
        var ct = TestContext.Current.CancellationToken;
        var reloj = new RelojManual();
        await using var api = await MotorNa.ArrancarAsync(b => b.Services.AddSingleton<TimeProvider>(reloj));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var ahora = MediodiaDeManana(reloj);
        await PreviaAsync(sembrado.Empresa, EstadoCelda.Completado, SinObligacion, ahora.AddMinutes(-5), ct);

        var (publicadas, celda) = await PublicarAsync(api, sembrado.Empresa, sembrado.ImpuestoId, ct);

        publicadas.Should().Be(0);
        (celda.Estado, celda.MotivoNa).Should().Be((EstadoCelda.Na, (MotivoNa?)MotivoNa.YaLiquidadaHoy));
    }

    // D10.1 — manda la ÚLTIMA: una en paz y salvo de la mañana seguida de una en error vuelve a consultar.
    [Fact]
    public async Task Paz_y_salvo_seguida_de_un_error_el_mismo_dia_vuelve_a_consultar()
    {
        var ct = TestContext.Current.CancellationToken;
        var reloj = new RelojManual();
        await using var api = await MotorNa.ArrancarAsync(b => b.Services.AddSingleton<TimeProvider>(reloj));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var ahora = MediodiaDeManana(reloj);
        await PreviaAsync(sembrado.Empresa, EstadoCelda.Completado, PazYSalvo, ahora.AddMinutes(-60), ct, "Lote en paz y salvo");
        await PreviaAsync(sembrado.Empresa, EstadoCelda.Error, null, ahora.AddMinutes(-5), ct, "Lote en error");

        var (publicadas, celda) = await PublicarAsync(api, sembrado.Empresa, sembrado.ImpuestoId, ct);

        publicadas.Should().BeGreaterThan(0, "la última de hoy quedó en error");
        (celda.Estado, celda.ReutilizadaDeId).Should().Be((EstadoCelda.EnCurso, (Guid?)null));
    }

    // Escenario técnico «aislamiento entre compañías» (R10): B consultó TST901 hoy en paz y salvo; la consulta de A se envía. El
    // publicador corre como el worker, con la empresa del trabajo fijada (OutboxDePrueba.Scope).
    [Fact]
    public async Task Lo_que_consulto_otra_compania_no_omite_el_envio()
    {
        var ct = TestContext.Current.CancellationToken;
        var reloj = new RelojManual();
        await using var api = await MotorNa.ArrancarAsync(b => b.Services.AddSingleton<TimeProvider>(reloj));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var ahora = MediodiaDeManana(reloj);
        await PreviaAsync(DosEmpresas.En(api).B, EstadoCelda.Completado, PazYSalvo, ahora.AddMinutes(-5), ct, "Lote de B");
        await PreviaAsync(DosEmpresas.En(api).B, EstadoCelda.EnCurso, null, ahora.AddMinutes(-1), ct, "Lote de B en curso");

        var (publicadas, celda) = await PublicarAsync(api, sembrado.Empresa, sembrado.ImpuestoId, ct);

        publicadas.Should().BeGreaterThan(0, "lo de la compañía B no cuenta para A");
        celda.Estado.Should().Be(EstadoCelda.EnCurso);
    }

    // Escenario técnico «corte de día»: una en paz y salvo a las 23:59 (hora Bogotá) no omite la de las 00:01 del día siguiente.
    [Fact]
    public async Task Corte_de_dia_en_Bogota_la_de_las_23_59_no_omite_la_de_las_00_01()
    {
        var ct = TestContext.Current.CancellationToken;
        var reloj = new RelojManual();
        await using var api = await MotorNa.ArrancarAsync(b => b.Services.AddSingleton<TimeProvider>(reloj));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var bogota = TimeSpan.FromHours(-5);
        var medianoche = new DateTimeOffset(reloj.GetUtcNow().ToOffset(bogota).Date.AddDays(1), bogota);
        reloj.Avanzar(medianoche.AddMinutes(1) - reloj.GetUtcNow());
        await PreviaAsync(sembrado.Empresa, EstadoCelda.Completado, PazYSalvo, medianoche.AddMinutes(-1), ct);

        var (publicadas, celda) = await PublicarAsync(api, sembrado.Empresa, sembrado.ImpuestoId, ct);

        publicadas.Should().BeGreaterThan(0, "la de las 23:59 es del día anterior en Bogotá");
        celda.Estado.Should().Be(EstadoCelda.EnCurso);
    }

    /// <summary>
    /// Lleva el reloj del servicio a las 12:00 (hora Bogotá) del día siguiente y devuelve ese instante: las consultas sembradas unos
    /// minutos antes caen en el mismo día a cualquier hora en que corra la prueba.
    /// </summary>
    internal static DateTimeOffset MediodiaDeManana(RelojManual reloj)
    {
        var bogota = TimeSpan.FromHours(-5);
        var mediodia = new DateTimeOffset(reloj.GetUtcNow().ToOffset(bogota).Date.AddDays(1).AddHours(12), bogota);
        reloj.Avanzar(mediodia - reloj.GetUtcNow());
        return mediodia;
    }

    /// <summary>
    /// Siembra en otro lote de <paramref name="empresa"/> la celda de impuesto de TST901 con el estado, el payload y la hora dados
    /// (<c>actualizado_en</c>, y la fecha del dato si trae payload). EN_CURSO lleva su trabajo; ERROR, TIMEOUT.
    /// </summary>
    internal static async Task<Guid> PreviaAsync(
        EmpresaDePrueba empresa, EstadoCelda estado, string? payload, DateTimeOffset en, CancellationToken ct, string nombre = "Lote anterior")
    {
        var lote = await TableroAyudas.SembrarAsync(empresa, ct, nombre: nombre, vehiculos:
            [new("TST901", [new(Fuente.Runt, EstadoCelda.Completado, 1), new(Fuente.ImpuestoDepartamental, EstadoCelda.Pendiente, 1)])]);
        var id = lote.Celda("TST901", Fuente.ImpuestoDepartamental).Id;
        var utc = en.ToUniversalTime();
        OrigenCelda? origen = payload is null ? null : OrigenCelda.Api;
        DateTimeOffset? obtenido = payload is null ? null : utc;
        var tipoError = estado == EstadoCelda.Error ? "TIMEOUT" : null;
        Guid? trabajo = estado == EstadoCelda.EnCurso ? Guid.CreateVersion7() : null;
        await using var db = empresa.Db();
        await db.Set<CeldaConsulta>().Where(c => c.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.Estado, estado)
            .SetProperty(c => c.Payload, payload)
            .SetProperty(c => c.Origen, origen)
            .SetProperty(c => c.DatoObtenidoEn, obtenido)
            .SetProperty(c => c.TipoError, tipoError)
            .SetProperty(c => c.TrabajoId, trabajo)
            .SetProperty(c => c.DisponibleDesde, utc)
            .SetProperty(c => c.ActualizadoEn, utc), ct);
        return id;
    }

    /// <summary>Publica la celda como el worker (empresa del trabajo fijada) en su transacción y la devuelve leída de nuevo.</summary>
    internal static async Task<(int Publicadas, CeldaConsulta Celda)> PublicarAsync(ApiDePrueba api, EmpresaDePrueba empresa, Guid celdaId, CancellationToken ct)
    {
        var publicadas = 0;
        await using (var scope = OutboxDePrueba.Scope(api, empresa.Id))
        {
            var db = scope.ServiceProvider.GetRequiredService<DiagnosticoDb>();
            var publicador = scope.ServiceProvider.GetRequiredService<PublicadorCeldas>();
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var celda = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == celdaId, ct);
                publicadas = await publicador.PublicarAsync(celda, ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            });
        }

        await using var lectura = empresa.Db();
        return (publicadas, await lectura.Set<CeldaConsulta>().AsNoTracking().SingleAsync(c => c.Id == celdaId, ct));
    }
}
