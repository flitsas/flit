using System.Net;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Camaras;
using Flit.Comparendos.Api.Modulos.TextosDp;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Dp.Cartas;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Camaras;

public sealed class ApiConRegistro : ApiDePrueba
{
    public WebDePrueba Web { get; } = new();

    protected override void Reemplazar(IServiceCollection services) =>
        services.AddHttpClient(CargaRegistroCamaras.ClienteHttp).ConfigurePrimaryHttpMessageHandler(() => Web);
}

/// <summary>DP 2.0 (S3.5): la copia diaria del registro público de cámaras y lo que responde de cada comparendo.</summary>
public sealed class RegistroCamarasTests(ApiConRegistro api) : IClassFixture<ApiConRegistro>
{
    private static readonly DateTimeOffset Hoy = new(2026, 12, 23, 14, 0, 0, TimeSpan.Zero);
    private const string Tunja = "15001000", Sogamoso = "15759000", Nobsa = "15491000", Ricaurte = "52612000";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---------------- el archivo ----------------

    private static object Ubicacion(int id, string[] infracciones, string vence = "10/12/2023", string? pidioRenovar = null, string? respuesta = null) => new
    {
        id, codigo_unico = $"CU{id}", direccion = "Calle 1", codigo = "None", tipo_tecnologia = "Radar", estado_operacion = "Operando", velocidad_maxima_permitida = 60, lista_infracciones = infracciones,
        ops_fecha_inicio_operacion = (string?)null, ops_fecha_vencimiento = vence, fecha_finalizacion_prorroga = "None", fecha_radicacion_renovacion = pidioRenovar, fecha_aprobacion_final = respuesta,
        senales = new[] { new { id = 1 } },
    };

    private static object Solicitud(string departamento, string municipio, params object[] ubicaciones) => new
    {
        codigo_solicitud = "SOL1", jurisdiccion = "Municipal", departamento, municipio, tercero_solicitante = $"SECRETARÍA DE {municipio}", fecha_aprobacion = "10/12/2018 - 18:41", ubicaciones,
    };

    private static object[] Relleno(int cuantas = 700) => [Solicitud("ANTIOQUIA", "MEDELLIN", [.. Enumerable.Range(1000, cuantas).Select(i => Ubicacion(i, []))])];

    private static readonly object DeTunja = Solicitud("BOYACA", "TUNJA",
        Ubicacion(1, ["C15 - C32", "c29"]), Ubicacion(2, ["C29"], "10/12/2023", "01/12/2023", "20/02/2024"));

    private void Publicar(DateTimeOffset corte, params object[] solicitudes) =>
        Responder(HttpStatusCode.OK, JsonSerializer.Serialize(new { timestamp = corte.ToUnixTimeMilliseconds() / 1000.0, results = solicitudes }));

    private void Responder(HttpStatusCode codigo, string cuerpo) =>
        api.Web.PorUrl[CargaRegistroCamaras.Url] = () => new HttpResponseMessage(codigo) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };

    // ---------------- atajos ----------------

    /// <param name="primera">Sin ninguna copia. Si no, queda una ubicación de otra parte: ya hubo una carga.</param>
    private async Task LimpiarAsync(bool primera = false)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        api.Reloj.En(Hoy);
        await api.EnDbAsync(async db =>
        {
            await db.CamaraCargas.ExecuteDeleteAsync(Ct);
            await db.CamarasAutorizadas.ExecuteDeleteAsync(Ct);
            await db.OrganismosCamara.ExecuteDeleteAsync(Ct);
            if (!primera)
                db.CamarasAutorizadas.Add(new CamaraAutorizada { Id = 999_999, Departamento = "NINGUNO", Municipio = "NINGUNO" });
            return await db.SaveChangesAsync(Ct);
        });
    }

    /// <summary>Como lo corre el sistema: devuelve la carga anotada y el resultado que ve el administrador.</summary>
    private async Task<(CamaraCarga Carga, ResultadoCiclo? Resultado)> CargarAsync()
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetServices<IEjecutorTrabajo>().Single(e => e.Atiende(TipoTrabajo.RegistroCamaras))
            .EjecutarAsync(new SolicitudTrabajo(TipoTrabajo.RegistroCamaras, Disparo.Manual), Ct);
        return await api.EnDbAsync(async db => (await db.CamaraCargas.AsNoTracking().OrderByDescending(c => c.Id).FirstAsync(Ct),
            await db.TrabajosProgramados.Where(t => t.Tipo == TipoTrabajo.RegistroCamaras).Select(t => t.UltimoResultado).SingleAsync(Ct)));
    }

    private Task<Guid> OrganismoAsync(string codigo) => api.EnDbAsync(db => db.OrganismosTransito.Where(o => o.Codigo == codigo).Select(o => o.Id).SingleAsync(Ct));

    private async Task<VeredictoCamara?> VeredictoAsync(string organismo, DateOnly dia, string? codigo = "C29")
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        var clave = Guid.NewGuid();
        var r = await scope.ServiceProvider.GetRequiredService<IVeredictoCamaras>().DeAsync([new HechoCamara(clave, await OrganismoAsync(organismo), dia, codigo)], Ct);
        return r.TryGetValue(clave, out var v) ? v : null;
    }

    private async Task<DateOnly?> CorteAsync()
    {
        await using var scope = api.App.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IVeredictoCamaras>().CorteAsync(Ct);
    }

    private Task<int> GuardadasAsync() => api.EnDbAsync(db => db.CamarasAutorizadas.CountAsync(Ct));

    // ---------------- pruebas ----------------

    [Fact]
    public async Task UnaCargaBuena_ReemplazaLaCopia_YRespondePorCadaOrganismo()
    {
        await LimpiarAsync();
        (await CorteAsync()).Should().BeNull();
        (await VeredictoAsync(Sogamoso, new(2022, 1, 1))).Should().BeNull("sin una copia no se afirma nada");

        Publicar(Hoy.AddHours(-10), [DeTunja, .. Relleno()]);
        var (carga, resultado) = await CargarAsync();
        (carga.Aceptada, carga.Ubicaciones, carga.Detalle, resultado).Should().Be((true, 702, null, ResultadoCiclo.Exitoso));
        (await CorteAsync()).Should().Be(new DateOnly(2026, 12, 22), "las 4:00 UTC todavía son el día anterior en Colombia");

        (await VeredictoAsync(Tunja, new(2022, 1, 1))).Should().Be(VeredictoCamara.ConUbicaciones);
        (await VeredictoAsync(Tunja, new(2022, 1, 1), "C32")).Should().Be(VeredictoCamara.ConUbicaciones, "el registro trae «C15 - C32» en una sola casilla");
        (await VeredictoAsync(Tunja, new(2022, 1, 1), "D04")).Should().Be(VeredictoCamara.InfraccionNoAutorizada);
        (await VeredictoAsync(Tunja, new(2024, 2, 20))).Should().Be(VeredictoCamara.ConUbicaciones, "pidió renovar a tiempo y le contestaron ese día");
        (await VeredictoAsync(Tunja, new(2024, 2, 21))).Should().Be(VeredictoCamara.FueraDeVigencia);
        (await VeredictoAsync(Sogamoso, new(2022, 1, 1))).Should().Be(VeredictoCamara.SinRegistro);
        (await VeredictoAsync(Nobsa, new(2022, 1, 1))).Should().Be(VeredictoCamara.ConUbicaciones, "el departamental cuenta con todo su departamento");
        (await VeredictoAsync(Ricaurte, new(2022, 1, 1))).Should().BeNull("hay otro municipio con ese nombre");

        Publicar(Hoy.AddHours(-9), [DeTunja, .. Relleno(800)]);
        (await CargarAsync()).Carga.Aceptada.Should().BeTrue();
        (await GuardadasAsync()).Should().Be(802);
    }

    [Fact]
    public async Task ConLaCopia_ElComparendoRecibeLosArgumentosIyJ()
    {
        await LimpiarAsync();
        Publicar(Hoy.AddHours(-1), [DeTunja, .. Relleno()]);
        await CargarAsync();
        await using var scope = api.App.Services.CreateAsyncScope();
        async Task<string> LetrasAsync(string organismo, bool? fotomulta)
        {
            var c = new Comparendo { Id = Guid.NewGuid(), OrganismoTransitoId = await OrganismoAsync(organismo), FechaImposicion = new(2026, 11, 1), CodigoInfraccion = "C29", EsFotomulta = fotomulta };
            var r = await scope.ServiceProvider.GetRequiredService<IArgumentosDp>().DeAsync(Guid.NewGuid(), [c], new(2026, 12, 23), Ct);
            return string.Concat(r[c.Id].Select(a => a.Letra).Where(l => l is LetraArgumento.I or LetraArgumento.J));
        }

        (await LetrasAsync(Sogamoso, true)).Should().Be("IJ");
        (await LetrasAsync(Tunja, true)).Should().Be("I");
        (await LetrasAsync(Sogamoso, null)).Should().BeEmpty("no consta que lo haya detectado una cámara");
    }

    [Fact]
    public async Task LoQueNoConvence_NoTocaLaCopia_YQuedaDicho()
    {
        await LimpiarAsync();
        Publicar(Hoy.AddHours(-1), [DeTunja, .. Relleno(1500)]);
        await CargarAsync();

        async Task RechazadaAsync(string motivo)
        {
            var (carga, resultado) = await CargarAsync();
            (carga.Aceptada, resultado).Should().Be((false, ResultadoCiclo.Fallido));
            carga.Detalle.Should().Be(motivo);
            (await GuardadasAsync()).Should().Be(1502);
        }

        Responder(HttpStatusCode.ServiceUnavailable, "");
        await RechazadaAsync("No se pudo descargar el registro.");
        Responder(HttpStatusCode.OK, "<html>En mantenimiento</html>");
        await RechazadaAsync("El archivo no se pudo leer.");
        Responder(HttpStatusCode.OK, "{\"results\":{}}");
        await RechazadaAsync("El archivo no trae la lista de solicitudes.");
        Publicar(Hoy.AddMinutes(-30));
        await RechazadaAsync("El archivo no trae ubicaciones.");
        Publicar(Hoy.AddMinutes(-30), [DeTunja, DeTunja, .. Relleno(1500)]);
        await RechazadaAsync("El archivo repite ubicaciones.");
        Publicar(Hoy.AddMinutes(-30), [DeTunja, .. Relleno()]);
        await RechazadaAsync("El archivo trae 702 ubicaciones y se esperaban cerca de 1502.");
        Publicar(Hoy.AddDays(-2), [DeTunja, .. Relleno(1500)]);
        await RechazadaAsync("El archivo es más viejo que la copia guardada.");
        // El registro cambia cómo escribe el departamento: sin esto, la carta diría que Tunja no figura.
        Publicar(Hoy.AddMinutes(-30), [Solicitud("DEPARTAMENTO DE BOYACA", "TUNJA", Ubicacion(1, [])), .. Relleno(1500)]);
        var perdidos = (await CargarAsync()).Carga;
        perdidos.Aceptada.Should().BeFalse();
        perdidos.Detalle.Should().StartWith("Desaparecen todas las ubicaciones de: ").And.Contain("TUNJA");

        (await VeredictoAsync(Tunja, new(2022, 1, 1))).Should().Be(VeredictoCamara.ConUbicaciones);
    }

    [Fact]
    public async Task LaPrimeraCarga_ExigeCasiTodasLasUbicaciones_YTodosLosOrganismos()
    {
        await LimpiarAsync(primera: true);
        async Task RechazadaAsync(string motivo)
        {
            var carga = (await CargarAsync()).Carga;
            (carga.Aceptada, carga.Detalle).Should().Be((false, motivo));
            (await CorteAsync()).Should().BeNull();
            (await VeredictoAsync(Tunja, new(2022, 1, 1))).Should().BeNull("Tunja sí figura en el registro: solo falta en este archivo");
        }

        // Con la mitad de las ubicaciones, 45 organismos que sí figuran saldrían en una carta como «no figura en el registro».
        const int Minimo = 1275; // el 95 % de 1.342
        Publicar(Hoy.AddHours(-1), Relleno(Minimo - 1));
        await RechazadaAsync($"El archivo trae {Minimo - 1} ubicaciones y se esperaban al menos {Minimo}.");
        // Todas las ubicaciones, pero de un solo municipio: Medellín y los departamentales de Antioquia.
        Publicar(Hoy.AddHours(-1), Relleno(CargaRegistroCamaras.UbicacionesConocidas));
        var pocos = (await CargarAsync()).Carga;
        pocos.Aceptada.Should().BeFalse();
        pocos.Detalle.Should().MatchRegex($"^El archivo trae ubicaciones de \\d+ organismos y se esperaban al menos {CargaRegistroCamaras.OrganismosConocidos}\\.$");
        (await VeredictoAsync(Tunja, new(2022, 1, 1))).Should().BeNull();

        var municipios = OrganismosDelRegistro.Filas.SelectMany(f => f).Where(f => f.Municipio is not null).DistinctBy(f => (f.Departamento, f.Municipio))
            .Select((f, i) => Solicitud(f.Departamento, f.Municipio!, Ubicacion(i + 1, []))).ToList();
        Publicar(Hoy.AddHours(-1), [.. municipios, .. Relleno(Minimo - municipios.Count)]);
        (await CargarAsync()).Carga.Detalle.Should().BeNull();
        (await VeredictoAsync(Tunja, new(2022, 1, 1))).Should().Be(VeredictoCamara.ConUbicaciones);
    }

    [Fact]
    public async Task ConUnaCopiaVieja_YaNoSeAfirmaNada()
    {
        await LimpiarAsync();
        Publicar(Hoy.AddHours(-1), [DeTunja, .. Relleno()]);
        await CargarAsync();
        api.Reloj.En(Hoy.AddDays(ReglasCamaras.DiasDeUso));
        (await CorteAsync()).Should().Be(new DateOnly(2026, 12, 23));
        api.Reloj.En(Hoy.AddDays(ReglasCamaras.DiasDeUso + 1));
        (await CorteAsync()).Should().BeNull();
        (await VeredictoAsync(Sogamoso, new(2022, 1, 1))).Should().BeNull();
    }

    [Fact]
    public async Task LaCorrespondencia_SePoneAlDia_SinPisarLoQueAjustoUnaPersona()
    {
        await LimpiarAsync();
        var (tunja, sogamoso) = (await OrganismoAsync(Tunja), await OrganismoAsync(Sogamoso));
        await api.EnDbAsync(async db =>
        {
            db.OrganismosCamara.Add(new OrganismoCamara { Id = Guid.NewGuid(), OrganismoTransitoId = tunja, Departamento = "BOYACA", Municipio = "PAIPA", Origen = "MANUAL" });
            db.OrganismosCamara.Add(new OrganismoCamara { Id = Guid.NewGuid(), OrganismoTransitoId = sogamoso, Departamento = "BOYACA", Municipio = "NOMBRE VIEJO", Origen = OrganismosDelRegistro.Origen });
            return await db.SaveChangesAsync(Ct);
        });
        Publicar(Hoy.AddHours(-1), [DeTunja, .. Relleno()]);
        await CargarAsync();
        await CargarAsync();

        var filas = await api.EnDbAsync(db => db.OrganismosCamara.AsNoTracking().ToListAsync(Ct));
        filas.Where(f => f.OrganismoTransitoId == tunja).Select(f => f.Municipio).Should().Equal("PAIPA");
        filas.Where(f => f.OrganismoTransitoId == sogamoso).Select(f => f.Municipio).Should().Equal("SOGAMOSO");
        filas.Should().HaveCount(OrganismosDelRegistro.Filas.Sum(f => f.Count()), "repetir la carga no agrega filas");
    }

    [Fact]
    public async Task SiOtraCopiaDelServicioLaEstaHaciendo_NoSeRepite()
    {
        await LimpiarAsync();
        Publicar(Hoy.AddHours(-1), [DeTunja, .. Relleno()]);
        await using var scope = api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('comparendos.registro_camaras', 0))", Ct);
            await using var otro = api.App.Services.CreateAsyncScope();
            await otro.ServiceProvider.GetServices<IEjecutorTrabajo>().Single(e => e.Atiende(TipoTrabajo.RegistroCamaras)).EjecutarAsync(new SolicitudTrabajo(TipoTrabajo.RegistroCamaras, Disparo.Manual), Ct);
        });
        (await api.EnDbAsync(d => d.CamaraCargas.CountAsync(Ct))).Should().Be(0);
    }
}
