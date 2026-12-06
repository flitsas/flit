using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Consultas.Bus;
using Flit.Diagnostico.Api.Modulos.Vehiculos;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Diagnostico.Tests.Consultas;

/// <summary>
/// El impuesto de lote no publica una segunda placa del mismo departamento mientras la primera sigue en el scraper.
/// Al salir de vuelo, la siguiente sí se publica.
/// </summary>
public sealed class CupoImpuestoDespachoTests
{
    [Fact]
    public async Task No_hay_segundo_trabajo_del_mismo_departamento_hasta_que_el_primero_sale_de_vuelo()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await MotorNa.ArrancarAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var sembrado = await SolicitudImpuestoTests.SembrarAsync(api, ct);
        var segunda = await SegundaPlacaAsync(api, sembrado, ct);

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

    /// <summary>Otra placa del mismo lote y departamento, con la RUNT ya cerrada, lista para publicarse.</summary>
    private static async Task<Guid> SegundaPlacaAsync(ApiDePrueba api, SolicitudImpuestoTests.Sembrado sembrado, CancellationToken ct)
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
            IdentificadorOriginal = "TST902",
            IdentificadorNorm = "TST902",
            TipoIdentificador = origen.TipoIdentificador,
            Placa = "TST902",
            Orden = origen.Orden + 1,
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
