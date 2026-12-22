using System.Net;
using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Consultas.Bus;
using Flit.Diagnostico.Api.Modulos.Vehiculos;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Tests.Aislamiento;
using Flit.Diagnostico.Tests.Api;
using Flit.Diagnostico.Tests.Saneamiento;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;
using TableroAyudas = Flit.Diagnostico.Tests.Tablero.Tablero;

namespace Flit.Diagnostico.Tests.Consultas;

/// <summary>
/// El impuesto de lote no publica más placas de un departamento que su tope (la excepción de
/// <see cref="OpcionesCupoImpuesto.PorDepartamento"/> o, sin ella, <see cref="OpcionesCupoImpuesto.MaxPorDepartamento"/>) mientras
/// siguen en el scraper. Al salir de vuelo una, la siguiente sí se publica.
/// </summary>
public sealed class CupoImpuestoDespachoTests
{
    // Ajuste 2026-12-09 — appsettings.json trae tope general 1 y una sola excepción: Bogotá (11) en 4. Antioquia (05) no tiene excepción.
    [Fact]
    public async Task La_configuracion_trae_tope_uno_y_solo_Bogota_en_cuatro()
    {
        await using var api = await MotorNa.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var opciones = api.App.Services.GetRequiredService<IOptions<OpcionesCupoImpuesto>>().Value;

        (opciones.TopePara("05"), opciones.TopePara("25"), opciones.TopePara("11")).Should().Be((1, 1, 4));
        opciones.PorDepartamento.Keys.Should().Equal("11");
    }

    [Fact]
    public async Task No_hay_segundo_trabajo_del_mismo_departamento_hasta_que_el_primero_sale_de_vuelo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var segunda = await OtraPlacaAsync(api, sembrado, "TST902", 1, ct);

        await PublicarAsync(api, sembrado.Empresa.Id, async (db, publicador) =>
        {
            var primera = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == sembrado.ImpuestoId, ct);
            (await publicador.PublicarAsync(primera, ct)).Should().BeGreaterThan(0);
            await db.SaveChangesAsync(ct);
            var otra = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == segunda, ct);
            (await publicador.PublicarAsync(otra, ct)).Should().Be(0);
            otra.Estado.Should().Be(EstadoCelda.Pendiente);
            otra.TrabajoId.Should().BeNull();
        }, ct);

        await PublicarAsync(api, sembrado.Empresa.Id, async (db, publicador) =>
        {
            var primera = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == sembrado.ImpuestoId, ct);
            primera.Estado = EstadoCelda.Error;
            primera.TrabajoId = null;
            await db.SaveChangesAsync(ct);
            var otra = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == segunda, ct);
            (await publicador.PublicarAsync(otra, ct)).Should().BeGreaterThan(0);
            otra.Estado.Should().Be(EstadoCelda.EnCurso);
            otra.TrabajoId.Should().NotBeNull();
        }, ct);
    }

    [Fact]
    public async Task La_excepcion_del_departamento_deja_publicar_hasta_su_tope_aunque_el_general_sea_menor()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync(b => Topes(b, general: 1, antioquia: 2));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var segunda = await OtraPlacaAsync(api, sembrado, "TST902", 1, ct);
        var tercera = await OtraPlacaAsync(api, sembrado, "TST903", 2, ct);

        await PublicarAsync(api, sembrado.Empresa.Id, async (db, publicador) =>
        {
            foreach (var id in new[] { sembrado.ImpuestoId, segunda })
            {
                var celda = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == id, ct);
                (await publicador.PublicarAsync(celda, ct)).Should().BeGreaterThan(0, "Antioquia admite 2 en vuelo");
                await db.SaveChangesAsync(ct);
            }

            var otra = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == tercera, ct);
            (await publicador.PublicarAsync(otra, ct)).Should().Be(0, "la tercera de Antioquia pasa su tope");
            otra.TrabajoId.Should().BeNull();
        }, ct);
    }

    [Fact]
    public async Task Admitir_pendientes_elige_hasta_el_tope_del_departamento_y_no_el_general()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync(b => Topes(b, general: 1, antioquia: 2));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        await OtraPlacaAsync(api, sembrado, "TST902", 1, ct);
        await OtraPlacaAsync(api, sembrado, "TST903", 2, ct);
        await using (var db = sembrado.Empresa.Db())
        {
            await db.Set<CeldaConsulta>().Where(c => c.Id == sembrado.ImpuestoId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.DisponibleDesde, DateTimeOffset.UtcNow.AddMinutes(-1)), ct);
        }

        await using (var scope = api.App.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<CupoImpuesto>().AdmitirPendientesAsync(ct)).Should().Be(2);

        await using var lectura = sembrado.Empresa.Db();
        (await lectura.Set<CeldaConsulta>().CountAsync(
            c => c.Fuente == Fuente.ImpuestoDepartamental && c.Estado == EstadoCelda.EnCurso && c.TrabajoId != null, ct)).Should().Be(2);
    }

    // Revisión 2026-12-09 (B2) — la reconsulta no pasa por el cupo: con Antioquia en su tope, el impuesto sale igual
    // (EN_CURSO y un trabajo de impuesto en la outbox) y no termina NO_CONFIRMADO / ERROR_DEFINITIVO por un límite interno.
    // HU #14810: esa misma reconsulta también vuelve a consultar SOAT y RTM, que salen por RUNT.
    [Fact]
    public async Task Reconsulta_del_impuesto_con_el_departamento_en_su_tope_sale_igual_y_no_queda_NO_CONFIRMADO()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var segunda = await OtraPlacaAsync(api, sembrado, "TST902", 1, ct);
        await PublicarAsync(api, sembrado.Empresa.Id, async (db, publicador) =>
        {
            var otra = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == segunda, ct);
            (await publicador.PublicarAsync(otra, ct)).Should().BeGreaterThan(0, "la otra placa ocupa el único lugar de Antioquia");
        }, ct);
        CeldaConsulta impuesto;
        await using (var db = sembrado.Empresa.Db())
            impuesto = await db.Set<CeldaConsulta>().AsNoTracking().SingleAsync(c => c.Id == sembrado.ImpuestoId, ct);
        await TableroAyudas.PayloadAsync(sembrado.Empresa, impuesto,
            """{"monto_total":250000,"tiene_deuda":true,"vigencias":[{"anio":2026,"valor":250000,"pagada":false}]}""", ct);
        var antes = (await ReconsultaDePrueba.TrabajosAsync(api, ct)).Select(t => t.OutboxId).ToHashSet();
        using var cliente = api.Cliente(SaneamientoDePrueba.Token(api, sembrado.Empresa.Id));

        var marca = await cliente.PutAsync(SaneamientoDePrueba.Ruta(sembrado.LoteId, sembrado.VehiculoId), null, ct);

        marca.StatusCode.Should().Be(HttpStatusCode.Created, await marca.Content.ReadAsStringAsync(ct));
        ReconsultaDePrueba.Fuentes((await SaneamientoDePrueba.JsonAsync(marca, ct)).GetProperty("reconsulta"))
            .Should().Equal([
                ("IMPUESTO", "IMPUESTO_DEPARTAMENTAL", "EN_CURSO", (string?)null),
                ("SOAT", "RUNT", "EN_CURSO", (string?)null),
                ("RTM", "RUNT", "EN_CURSO", (string?)null),
            ], "un límite interno no es un error definitivo");
        var nuevos = (await ReconsultaDePrueba.TrabajosAsync(api, ct)).Where(t => !antes.Contains(t.OutboxId)).ToList();
        nuevos.Should().ContainSingle(t => t.RoutingKey.StartsWith(TrabajoConsultaDiagnostico.PrefijoImpuesto + ".", StringComparison.Ordinal),
            "el impuesto sale aunque el departamento esté en su tope");
        nuevos.Should().ContainSingle(t => t.RoutingKey.StartsWith(TrabajoConsultaDiagnostico.PrefijoRunt + ".", StringComparison.Ordinal));
    }

    // Revisión 2026-12-09 (B3) — Antioquia en su tope y un transitorio del impuesto cuya espera venció: ReanudarAsync → PublicarAsync →
    // CabeAsync deja la celda PENDIENTE sin trabajo (nada en la outbox) hasta que se libera el cupo; entonces el cupo la admite.
    [Fact]
    public async Task Reintento_vencido_con_el_departamento_en_su_tope_queda_PENDIENTE_sin_trabajo_hasta_que_se_libera_el_cupo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var segunda = await OtraPlacaAsync(api, sembrado, "TST902", 1, ct);
        await PublicarAsync(api, sembrado.Empresa.Id, async (db, publicador) =>
        {
            var primera = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == sembrado.ImpuestoId, ct);
            (await publicador.PublicarAsync(primera, ct)).Should().BeGreaterThan(0);
        }, ct);
        // La segunda, como la deja ProgramadorReintentos.ProgramarAsync: PENDIENTE con su trabajo anterior y la espera ya vencida.
        var trabajoAnterior = Guid.CreateVersion7();
        await using (var db = sembrado.Empresa.Db())
        {
            await db.Set<CeldaConsulta>().Where(c => c.Id == segunda).ExecuteUpdateAsync(s => s
                .SetProperty(c => c.TrabajoId, trabajoAnterior)
                .SetProperty(c => c.IntentosAuto, 1)
                .SetProperty(c => c.DisponibleDesde, DateTimeOffset.UtcNow.AddMinutes(-1)), ct);
        }

        await PublicarAsync(api, sembrado.Empresa.Id, async (db, publicador) =>
        {
            var otra = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == segunda, ct);
            await ProgramadorReintentos.ReanudarAsync(otra, DateTimeOffset.UtcNow, publicador, ct);
        }, ct);

        var enEspera = await LeerAsync(sembrado.Empresa, segunda, ct);
        (enEspera.Estado, enEspera.TrabajoId).Should().Be((EstadoCelda.Pendiente, (Guid?)null), "sin cupo no sale ni conserva el trabajo vencido");
        (await OutboxDePrueba.TrabajosAsync(api, ct)).Should().NotContain(t => t.ConsultaId == segunda, "nada sale al scraper por encima del tope");

        await EnScopeAsync(api, sembrado.Empresa.Id, async (sp, db) =>
        {
            var primera = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == sembrado.ImpuestoId, ct);
            primera.Estado = EstadoCelda.Error;
            primera.TrabajoId = null;
            (await sp.GetRequiredService<CupoImpuesto>().AdmitirEnEmpresaAsync(sp.GetRequiredService<PublicadorCeldas>(), ct)).Should().Be(1);
        }, ct);

        var admitida = await LeerAsync(sembrado.Empresa, segunda, ct);
        admitida.Estado.Should().Be(EstadoCelda.EnCurso);
        admitida.TrabajoId.Should().NotBeNull().And.NotBe(trabajoAnterior);
        (await OutboxDePrueba.TrabajosAsync(api, ct)).Should().ContainSingle(t => t.ConsultaId == segunda);
    }

    // Revisión 2026-12-09 (menor c) — un reintento programado del impuesto saca su placa del scraper: en esa misma transacción el cupo
    // admite la siguiente del departamento, sin esperar al reconciliador.
    [Fact]
    public async Task Un_reintento_programado_del_impuesto_admite_ya_la_siguiente_placa_del_departamento()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var segunda = await OtraPlacaAsync(api, sembrado, "TST902", 1, ct);
        await PublicarAsync(api, sembrado.Empresa.Id, async (db, publicador) =>
        {
            var primera = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == sembrado.ImpuestoId, ct);
            (await publicador.PublicarAsync(primera, ct)).Should().BeGreaterThan(0);
            await db.SaveChangesAsync(ct);
            var otra = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == segunda, ct);
            (await publicador.PublicarAsync(otra, ct)).Should().Be(0, "espera cupo");
        }, ct);
        var enVuelo = await LeerAsync(sembrado.Empresa, sembrado.ImpuestoId, ct);
        var programador = api.App.Services.GetRequiredService<ProgramadorReintentos>();
        var decision = new DecisionReintento(true, DateTimeOffset.UtcNow.AddMinutes(1), 1);

        await programador.Invoking(p => p.ProgramarAsync(CeldaEnCurso.De(enVuelo), ResultadoCelda.Error("NO_CONFIRMADO_TIEMPO"), decision, [], ct))
            .Should().ThrowAsync<ReintentoProgramadoException>();

        (await LeerAsync(sembrado.Empresa, sembrado.ImpuestoId, ct)).Estado.Should().Be(EstadoCelda.Pendiente);
        var admitida = await LeerAsync(sembrado.Empresa, segunda, ct);
        admitida.Estado.Should().Be(EstadoCelda.EnCurso, "el reintento liberó el lugar de Antioquia");
        admitida.TrabajoId.Should().NotBeNull();
        (await OutboxDePrueba.TrabajosAsync(api, ct)).Should().ContainSingle(t => t.ConsultaId == segunda);
    }

    // Revisión 2026-12-09 (menor a) — CabeAsync exige la transacción de quien publica, igual que AdmitirEnEmpresaAsync: sin ella el
    // candado no se tomaría y dos réplicas podrían pasar el tope a la vez.
    [Fact]
    public async Task Cabe_sin_transaccion_lanza_como_admitir_en_empresa()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        await using var scope = OutboxDePrueba.Scope(api, DosEmpresas.En(api).A.Id);
        var cupo = scope.ServiceProvider.GetRequiredService<CupoImpuesto>();

        await cupo.Invoking(c => c.CabeAsync("05", Guid.NewGuid(), ct)).Should().ThrowAsync<InvalidOperationException>();
    }

    // Revisión 2026-12-09 (menor b) — las claves de PorDepartamento se recortan; el SQL del cupo también recorta departamento_codigo,
    // así que un código guardado con espacios toma su excepción y no el tope general.
    [Fact]
    public async Task Admitir_pendientes_aplica_la_excepcion_aunque_el_departamento_venga_con_espacios()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync(b => Topes(b, general: 1, antioquia: 2));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        await OtraPlacaAsync(api, sembrado, "TST902", 1, ct);
        await using (var db = sembrado.Empresa.Db())
        {
            await db.Set<CeldaConsulta>().Where(c => c.Id == sembrado.ImpuestoId)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.DisponibleDesde, DateTimeOffset.UtcNow.AddMinutes(-1)), ct);
            await db.Set<VehiculoDiagnostico>().Where(v => v.DiagnosticoId == sembrado.LoteId)
                .ExecuteUpdateAsync(s => s.SetProperty(v => v.DepartamentoCodigo, "05 "), ct);
        }

        await using (var scope = api.App.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<CupoImpuesto>().AdmitirPendientesAsync(ct)).Should().Be(2, "Antioquia admite 2 aunque el código traiga espacios");
    }

    /// <summary>Tope general y excepción de Antioquia (05, el departamento de <see cref="SolicitudImpuestoTests.SembrarAsync"/>).</summary>
    private static void Topes(Microsoft.AspNetCore.Builder.WebApplicationBuilder b, int general, int antioquia) =>
        b.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [OpcionesCupoImpuesto.Seccion + ":MaxPorDepartamento"] = general.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [OpcionesCupoImpuesto.Seccion + ":PorDepartamento:05"] = antioquia.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });

    private static async Task PublicarAsync(
        ApiDePrueba api, Guid empresa, Func<DiagnosticoDb, PublicadorCeldas, Task> acto, CancellationToken ct)
    {
        await using var scope = OutboxDePrueba.Scope(api, empresa);
        var db = scope.ServiceProvider.GetRequiredService<DiagnosticoDb>();
        var publicador = scope.ServiceProvider.GetRequiredService<PublicadorCeldas>();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await acto(db, publicador);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
    }

    private static async Task EnScopeAsync(ApiDePrueba api, Guid empresa, Func<IServiceProvider, DiagnosticoDb, Task> acto, CancellationToken ct)
    {
        await using var scope = OutboxDePrueba.Scope(api, empresa);
        var db = scope.ServiceProvider.GetRequiredService<DiagnosticoDb>();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await acto(scope.ServiceProvider, db);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
    }

    private static async Task<CeldaConsulta> LeerAsync(EmpresaDePrueba empresa, Guid celda, CancellationToken ct)
    {
        await using var db = empresa.Db();
        return await db.Set<CeldaConsulta>().AsNoTracking().SingleAsync(c => c.Id == celda, ct);
    }

    /// <summary>Otra placa del mismo lote y departamento, con la RUNT ya cerrada, lista para publicarse.</summary>
    private static async Task<Guid> OtraPlacaAsync(
        ApiDePrueba api, SolicitudImpuestoTests.Sembrado sembrado, string placa, int desplazamiento, CancellationToken ct)
    {
        await using var db = sembrado.Empresa.Db();
        var origen = await db.Set<VehiculoDiagnostico>().AsNoTracking().SingleAsync(v => v.Id == sembrado.VehiculoId, ct);
        var runt = await db.Set<CeldaConsulta>().AsNoTracking()
            .SingleAsync(c => c.VehiculoId == origen.Id && c.Fuente == Fuente.Runt, ct);
        var persona = await db.Set<PersonaVehiculo>().AsNoTracking().SingleAsync(p => p.VehiculoId == origen.Id, ct);
        var ahora = DateTimeOffset.UtcNow;
        var vehiculo = new VehiculoDiagnostico
        {
            TenantId = origen.TenantId,
            DiagnosticoId = origen.DiagnosticoId,
            IdentificadorOriginal = placa,
            IdentificadorNorm = placa,
            TipoIdentificador = origen.TipoIdentificador,
            Placa = placa,
            Orden = origen.Orden + desplazamiento,
            DepartamentoCodigo = origen.DepartamentoCodigo,
            OrganismoNombre = origen.OrganismoNombre,
            Servicio = origen.Servicio,
            DatosConsolidados = origen.DatosConsolidados,
        };
        db.Add(vehiculo);
        db.Add(new CeldaConsulta
        {
            TenantId = origen.TenantId,
            DiagnosticoId = origen.DiagnosticoId,
            VehiculoId = vehiculo.Id,
            Fuente = Fuente.Runt,
            Estado = EstadoCelda.Completado,
            Origen = runt.Origen,
            Payload = runt.Payload,
            RespuestaFuenteCifrada = runt.RespuestaFuenteCifrada,
            DatoObtenidoEn = ahora,
            ActualizadoEn = ahora,
        });
        var impuesto = new CeldaConsulta
        {
            TenantId = origen.TenantId,
            DiagnosticoId = origen.DiagnosticoId,
            VehiculoId = vehiculo.Id,
            Fuente = Fuente.ImpuestoDepartamental,
            Estado = EstadoCelda.Pendiente,
            DisponibleDesde = ahora,
            ActualizadoEn = ahora,
        };
        db.Add(impuesto);
        db.Add(new PersonaVehiculo
        {
            TenantId = persona.TenantId,
            VehiculoId = vehiculo.Id,
            Rol = persona.Rol,
            Orden = persona.Orden,
            DocTipo = persona.DocTipo,
            DocCifrado = persona.DocCifrado.ToArray(),
            Origen = persona.Origen,
            CreadoEn = ahora,
        });
        await db.SaveChangesAsync(ct);
        return impuesto.Id;
    }
}
