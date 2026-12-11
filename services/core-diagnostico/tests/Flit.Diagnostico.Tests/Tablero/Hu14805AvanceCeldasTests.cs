using System.Collections;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Text.Json;
using Flit.Diagnostico.Api;
using Flit.Diagnostico.Api.Modulos.Configuracion;
using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Persistence;
using Flit.Diagnostico.Domain.Configuracion;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Domain.Diagnosticos;
using Flit.Diagnostico.Tests.Aislamiento;
using Flit.Diagnostico.Tests.Api;
using Flit.Diagnostico.Tests.Diagnosticos;
using Flit.Diagnostico.Tests.Plataforma;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Diagnostico.Tests.Configuracion.ConfiguracionOperativaTests;

namespace Flit.Diagnostico.Tests.Tablero;

/// <summary>
/// HU #14805 (Feature #14800) — <c>GET /diagnosticos/{id}/avance</c>: avance de celdas del lote con una consulta agregada por
/// estado. EN_PROCESO trae el conteo en vivo; CREADO no informa avance (<c>celdas=null</c>); COMPLETADO/INCOMPLETO, el conteo
/// final sin <c>en_vivo</c>. Misma visibilidad que la grilla (404) y sin caché. PostgreSQL real; placas TST###.
/// </summary>
/// <example>
/// <code>
/// scripts/dev/t.sh dotnet services/core-diagnostico/tests/Flit.Diagnostico.Tests/Flit.Diagnostico.Tests.csproj --filter "FullyQualifiedName~Hu14805"
/// </code>
/// </example>
public sealed class Hu14805AvanceCeldasTests
{
    private static string Ruta(Guid id) => $"{Program.Prefijo}{DiagnosticosEndpoints.Ruta}/{id}/avance";

    // AC1 — EN_PROCESO con celdas pendientes, en curso, correctas, en error y N/A: realizadas, total, faltantes y error.
    [Fact]
    public async Task HU14805_AC1_En_proceso_informa_realizadas_total_faltantes_y_error()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await Tablero.SembrarAsync(empresa, ct, estado: EstadoDiagnostico.EnProceso, vehiculos:
        [
            new("TST801", [new(Fuente.Runt, EstadoCelda.Completado, 1), new(Fuente.SimitVehiculo, EstadoCelda.Error, 1), new(Fuente.Avaluo, EstadoCelda.Pendiente, 1)]),
            new("TST802", [new(Fuente.Runt, EstadoCelda.Completado, 1), new(Fuente.SimitVehiculo, EstadoCelda.EnCurso, 1), new(Fuente.Avaluo, EstadoCelda.Na, 1)]),
            new("TST803", [new(Fuente.Runt, EstadoCelda.Error, 1), new(Fuente.SimitVehiculo, EstadoCelda.Pendiente, 1), new(Fuente.Avaluo, EstadoCelda.Pendiente, 1)]),
        ]);

        var respuesta = await empresa.Cliente().GetAsync(Ruta(lote.Id), ct);
        var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        var json = JsonElement.Parse(cuerpo);
        json.GetProperty("estado").GetString().Should().Be("EN_PROCESO");
        json.GetProperty("en_vivo").GetBoolean().Should().BeTrue();
        json.GetProperty("terminado").GetBoolean().Should().BeFalse();
        Conteo(json.GetProperty("celdas")).Should().BeEquivalentTo(new ConteoEsperado(9, 5, 4, 3, 1, 2, 2, 1));
        respuesta.Headers.CacheControl.Should().NotBeNull("es sondeo en vivo");
        respuesta.Headers.CacheControl!.NoStore.Should().BeTrue();
    }

    // AC2 — CREADO (sin lanzar): no informa avance en vivo, celdas = null.
    [Fact]
    public async Task HU14805_AC2_Creado_no_informa_avance()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await Tablero.SembrarAsync(empresa, ct, estado: EstadoDiagnostico.Creado, vehiculos:
            [new("TST811", [new(Fuente.Runt, EstadoCelda.Pendiente, 1)])]);

        var respuesta = await empresa.Cliente().GetAsync(Ruta(lote.Id), ct);
        var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        var json = JsonElement.Parse(cuerpo);
        json.GetProperty("estado").GetString().Should().Be("CREADO");
        json.GetProperty("en_vivo").GetBoolean().Should().BeFalse();
        json.GetProperty("terminado").GetBoolean().Should().BeFalse();
        json.GetProperty("celdas").ValueKind.Should().Be(JsonValueKind.Null);
    }

    // AC2 — COMPLETADO e INCOMPLETO: no es avance en vivo, pero sí terminado con el conteo final (incluidas las celdas en error).
    [Theory]
    [InlineData(EstadoDiagnostico.Completado, "COMPLETADO")]
    [InlineData(EstadoDiagnostico.Incompleto, "INCOMPLETO")]
    public async Task HU14805_AC2_Cerrado_no_es_en_vivo_y_trae_el_conteo_final(EstadoDiagnostico estado, string codigo)
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await Tablero.SembrarAsync(empresa, ct, estado: estado, vehiculos:
        [
            new("TST821", [new(Fuente.Runt, EstadoCelda.Completado, 1), new(Fuente.SimitVehiculo, EstadoCelda.Error, 1)]),
            new("TST822", [new(Fuente.Runt, EstadoCelda.Completado, 1), new(Fuente.SimitVehiculo, EstadoCelda.Na, 1)]),
        ]);

        var respuesta = await empresa.Cliente().GetAsync(Ruta(lote.Id), ct);
        var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        var json = JsonElement.Parse(cuerpo);
        json.GetProperty("estado").GetString().Should().Be(codigo);
        json.GetProperty("en_vivo").GetBoolean().Should().BeFalse();
        json.GetProperty("terminado").GetBoolean().Should().BeTrue();
        Conteo(json.GetProperty("celdas")).Should().BeEquivalentTo(new ConteoEsperado(4, 4, 0, 0, 0, 2, 1, 1));
    }

    // AC3 — lote grande: el conteo es una sola consulta agregada (mismo número de comandos con 1 y con 120 vehículos) y refleja
    // las celdas en error.
    [Fact]
    public async Task HU14805_AC3_Lote_grande_una_consulta_agregada_y_refleja_errores()
    {
        var contador = new ContadorComandos();
        await using var api = await ApiDePrueba.ConBaseAsync(configurar: b =>
            b.Services.ConfigureDbContext<DiagnosticoDb>(o => o.AddInterceptors(contador)));
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var uno = await Tablero.SembrarAsync(empresa, ct, nombre: "Lote de uno", vehiculos:
            [new("TST001", [new(Fuente.Runt, EstadoCelda.Error, 1), new(Fuente.SimitVehiculo, EstadoCelda.Pendiente, 1)])]);
        var grande = await Tablero.SembrarAsync(empresa, ct, nombre: "Lote grande", vehiculos:
        [
            .. Enumerable.Range(1, 120).Select(i => new VehiculoSembrado($"TST{i:000}",
            [
                new(Fuente.Runt, i % 4 == 0 ? EstadoCelda.Error : EstadoCelda.Completado, 1),
                new(Fuente.SimitVehiculo, i % 3 == 0 ? EstadoCelda.EnCurso : EstadoCelda.Pendiente, 1),
            ])),
        ]);

        var (conUno, _) = await PedirContandoAsync(empresa, contador, uno.Id, ct);
        var (conGrande, json) = await PedirContandoAsync(empresa, contador, grande.Id, ct);

        Conteo(json.GetProperty("celdas")).Should().BeEquivalentTo(new ConteoEsperado(240, 120, 120, 80, 40, 90, 30, 0));
        conUno.Should().NotBeEmpty("el interceptor ve la petición");
        conGrande.Count.Should().Be(conUno.Count, "el número de comandos no depende del número de celdas");
        conGrande.Count(c => c.Contains("GROUP BY", StringComparison.OrdinalIgnoreCase)).Should().Be(1, "el conteo es UNA consulta agregada por estado");
    }

    // Visibilidad — otra compañía o lote ajeno con PROPIOS: 404, como la grilla.
    [Fact]
    public async Task HU14805_Lote_ajeno_responde_404()
    {
        await using var api = await ListadoDePrueba.ArrancarAsync(new UsuariosIdentidadDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresas = DosEmpresas.En(api);
        var deB = await Tablero.SembrarAsync(empresas.B, ct, vehiculos: [new("TST831", [new(Fuente.Runt, EstadoCelda.Error, 1)])]);
        var usuario1 = ListadoDePrueba.TokenUsuario(api, empresas.A.Id);
        var usuario2 = ListadoDePrueba.TokenUsuario(api, empresas.A.Id);
        var deUsuario2 = await Tablero.SembrarAsync(empresas.A, ct, creador: Tablero.Usuario(usuario2), vehiculos:
            [new("TST832", [new(Fuente.Runt, EstadoCelda.Pendiente, 1)])]);
        await SembrarAsync(empresas.A, new ConfiguracionEmpresa { VisibilidadUsuario = VisibilidadUsuario.Propios }, ct);

        var otraCompania = await empresas.A.Cliente().GetAsync(Ruta(deB.Id), ct);
        var ajeno = await api.Cliente(usuario1).GetAsync(Ruta(deUsuario2.Id), ct);
        var propio = await api.Cliente(usuario2).GetAsync(Ruta(deUsuario2.Id), ct);
        var inexistente = await empresas.A.Cliente().GetAsync(Ruta(Guid.NewGuid()), ct);

        otraCompania.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await otraCompania.Content.ReadAsStringAsync(ct)).Should().NotContain("celdas");
        ajeno.StatusCode.Should().Be(HttpStatusCode.NotFound, "con PROPIOS el usuario no ve el lote de otro");
        propio.StatusCode.Should().Be(HttpStatusCode.OK, await propio.Content.ReadAsStringAsync(ct));
        inexistente.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static async Task<(List<string> Comandos, JsonElement Json)> PedirContandoAsync(
        EmpresaDePrueba empresa, ContadorComandos contador, Guid lote, CancellationToken ct)
    {
        contador.Empezar(lote);
        var respuesta = await empresa.Cliente().GetAsync(Ruta(lote), ct);
        var comandos = contador.Terminar();
        var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        return (comandos, JsonElement.Parse(cuerpo));
    }

    private static ConteoEsperado Conteo(JsonElement c) => new(
        c.GetProperty("total").GetInt32(), c.GetProperty("realizadas").GetInt32(), c.GetProperty("faltantes").GetInt32(),
        c.GetProperty("pendientes").GetInt32(), c.GetProperty("en_curso").GetInt32(), c.GetProperty("completadas").GetInt32(),
        c.GetProperty("error").GetInt32(), c.GetProperty("na").GetInt32());

    private sealed record ConteoEsperado(int Total, int Realizadas, int Faltantes, int Pendientes, int EnCurso, int Completadas, int Error, int Na);

    /// <summary>Cuenta los comandos SQL cuyos parámetros nombran el lote (los trabajos de fondo no lo tocan).</summary>
    private sealed class ContadorComandos : DbCommandInterceptor
    {
        private ConcurrentQueue<string>? _comandos;
        private Guid _lote;

        public void Empezar(Guid lote)
        {
            _lote = lote;
            _comandos = new ConcurrentQueue<string>();
        }

        public List<string> Terminar()
        {
            var comandos = _comandos?.ToList() ?? [];
            _comandos = null;
            return comandos;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Registrar(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Registrar(command);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }

        private void Registrar(DbCommand command)
        {
            if (_comandos is { } comandos && command.Parameters.Cast<DbParameter>().Any(p => Nombra(p.Value)))
                comandos.Enqueue(command.CommandText);
        }

        private bool Nombra(object? valor) => valor switch
        {
            Guid id => id == _lote,
            IEnumerable lista and not string => lista.OfType<Guid>().Contains(_lote),
            _ => false,
        };
    }
}
