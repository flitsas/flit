using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Modulos.SeguimientoDiario;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Comparendos.Tests.SeguimientoDiario;

/// <summary>
/// Épica #15278: el seguimiento contra la base. El caso de diciembre reproduce, con placas y empresa inventadas, lo que se contó a mano
/// en PDN del 23 al 29 de diciembre de 2026: 22, 22, 20 y 20 activos, con una falla de un municipio el 29.
/// </summary>
public sealed class SeguimientoApiTests(ApiConFuente api) : IClassFixture<ApiConFuente>
{
    private const string Base = "/api/v1/comparendos/admin/reportes/seguimiento";
    private const string ErrorSsl = "El municipio respondió «One or more errors occurred. (The SSL connection could not be established, see inner exception.)».";

    private static readonly (string Codigo, string Nombre)[] Municipios =
        [("SEG-BEL", "Bello"), ("SEG-MED", "Medellín"), ("SEG-ITA", "Itagüí"), ("SEG-CAL", "Cali"), ("SEG-CHI", "Chía"), ("SEG-DOR", "La Dorada"), ("SEG-POP", "Popayán"), ("SEG-BAR", "Barrancabermeja")];

    private static int _numero;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient Super => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    private static DateTimeOffset En(int dia, string hora) => PeriodoSeguimiento.En(new DateOnly(2026, 12, dia), TimeOnly.Parse(hora, System.Globalization.CultureInfo.InvariantCulture));

    private static void Omitir(ApiConFuente api) => Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);

    private async Task<JsonElement> SeguimientoAsync(Guid empresa, DateTimeOffset ahora, string mas = "")
    {
        api.Reloj.En(ahora);
        var r = await Super.GetAsync($"{Base}?empresa={empresa}{mas}", Ct);
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        return await r.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static string Linea(JsonElement s, string empieza) => s.GetProperty("mensaje").GetString()!.Split('\n').Single(l => l.StartsWith($"- {empieza}", StringComparison.Ordinal))[2..];

    private static List<string?> Placas(JsonElement s, string lista) => s.GetProperty(lista).EnumerateArray().Select(m => m.GetProperty("placa").GetString()).ToList();

    private static List<(string Estado, string Fuente, DateTimeOffset Cuando, string Detalle)> Rondas(JsonElement s) =>
        s.GetProperty("rondas").EnumerateArray().Select(r => (r.GetProperty("estado").GetString()!, r.GetProperty("fuente").GetString()!, r.GetProperty("cuando").GetDateTimeOffset(), r.GetProperty("detalle").GetString()!)).ToList();

    /// <summary>Una empresa con SIMIT por NIT 07:00, SIMIT por placa 07:05 y municipios por NIT 07:10 y 14:30, configurada el 22 a las 3:00 p. m.</summary>
    private async Task<Guid> EmpresaAsync(string nombre = "MOVILIDAD EJEMPLO&CO S.A.S.")
    {
        var empresa = Guid.NewGuid();
        api.Reloj.En(En(22, "15:00"));
        (await api.RegistrarEmpresaAsync(Super, empresa, nombre, "900123456", Ct)).EnsureSuccessStatusCode();
        await ComparendosDePrueba.ConsultasActivasAsync(api, empresa);
        await api.EnDbAsync(async db =>
        {
            foreach (var c in await db.ConfiguracionConsultaCanales.Where(c => c.TenantId == empresa).ToListAsync(Ct))
            {
                c.Encendido = c.Canal != CanalIngesta.MunicipalPlaca;
                c.Horas = c.Canal switch { CanalIngesta.SimitNit => ["07:00"], CanalIngesta.SimitPlaca => ["07:05"], _ => ["07:10", "14:30"] };
            }

            var hay = await db.MunicipiosFuente.Select(m => m.CodigoFuente).ToListAsync(Ct);
            db.MunicipiosFuente.AddRange(Municipios.Where(m => !hay.Contains(m.Codigo)).Select(m => new MunicipioFuente { Id = Guid.NewGuid(), CodigoFuente = m.Codigo, Nombre = m.Nombre, Activo = true }));
            await db.SaveChangesAsync(Ct);
        });
        return empresa;
    }

    private async Task<Guid> ComparendoAsync(Guid empresa, string placa, string organismo, decimal valor, DateTimeOffset creado, DateOnly? fin50 = null, DateOnly? fin25 = null, bool pagado = false,
        params (TipoEventoTimeline Tipo, DateTimeOffset En)[] eventos)
    {
        var id = Guid.NewGuid();
        var numero = $"{Interlocked.Increment(ref _numero):D20}";
        var inactivo = eventos.Length > 0 && eventos.MaxBy(e => e.En).Tipo != TipoEventoTimeline.Reactivado;
        await api.EnDbAsync(async db =>
        {
            db.Comparendos.Add(new Comparendo
            {
                Id = id, TenantId = empresa, Numero = numero, NumeroNormalizado = numero, TipoIngreso = TipoIngreso.SimitNit, Placa = placa, SecretariaTexto = organismo,
                ValorTotal = valor, FechaFinDescuento50 = fin50, FechaFinDescuento25 = fin25, Pagado = pagado, CreadoEn = creado, UltimoEventoEn = creado,
                Activo = !inactivo, MotivoInactivacion = inactivo ? MotivoInactivacion.DesaparecidoFuente : null, InactivadoEn = inactivo ? eventos.MaxBy(e => e.En).En : null,
            });
            db.Timeline.AddRange(eventos.Select(e => new TimelineEvento { Id = Guid.NewGuid(), TenantId = empresa, ComparendoId = id, Tipo = e.Tipo, OcurridoEn = e.En, ActorTipo = ActorTipo.Sistema, ActorNombre = "Sistema", Descripcion = "x" }));
            await db.SaveChangesAsync(Ct);
        });
        return id;
    }

    /// <param name="fallan">Municipios que fallan. Con <paramref name="todaLaFuente"/> falla la llamada completa, sin decir el municipio.</param>
    /// <param name="incompleta">Con <paramref name="todaLaFuente"/>: falló solo una parte de la llamada, y todos los municipios quedan a medias.</param>
    private Task CicloAsync(Guid? empresa, CanalIngesta canal, DateTimeOffset inicio, string[]? fallan = null, bool todaLaFuente = false, string error = ErrorSsl, bool manual = false, ResultadoCiclo? resultado = null, int obtenidas = 1, Guid? dueno = null, DateTimeOffset? fin = null, int claves = 2, bool incompleta = false) =>
        api.EnDbAsync(async db =>
        {
            fallan ??= [];
            var ciclo = new CicloIngesta
            {
                Id = Guid.NewGuid(), Canal = canal, Disparo = manual ? Disparo.Manual : Disparo.Programado, TenantIdManual = empresa, InicioEn = inicio.AddSeconds(3), FinEn = fin ?? inicio.AddMinutes(1), ClavesTotal = claves,
                ClavesError = todaLaFuente || fallan.Length > 0 ? 1 : 0, Resultado = resultado ?? (todaLaFuente ? ResultadoCiclo.Fallido : fallan.Length > 0 ? ResultadoCiclo.Parcial : ResultadoCiclo.Exitoso),
            };
            db.CiclosIngesta.Add(ciclo);
            LogMigracion Log(string? municipio, bool mal) => new()
            {
                Id = Guid.NewGuid(), CicloId = ciclo.Id, TenantId = dueno ?? empresa!.Value, Canal = canal, Clave = "NIT 900123456", MunicipioCodigo = municipio, InicioEn = ciclo.InicioEn, FinEn = ciclo.FinEn,
                CantidadObtenidas = mal ? 0 : obtenidas, Resultado = mal ? todaLaFuente ? ResultadoCiclo.Fallido : ResultadoCiclo.Parcial : ResultadoCiclo.Exitoso, MensajeError = mal ? "No se pudo consultar" : null,
            };
            ConsultaFuente Llamada(string? municipio, string clave) => new()
            {
                Id = Guid.NewGuid(), CicloId = ciclo.Id, Canal = canal, TipoDocumento = TipoDocumento.NIT, ClaveConsultada = clave, MunicipioCodigo = municipio, Resultado = ResultadoConsulta.Error,
                TipoError = TipoErrorFuente.EstadoNoOk, MensajeError = error, ConsultadoEn = ciclo.InicioEn,
            };
            if (resultado == ResultadoCiclo.EnCurso)
                ciclo.FinEn = null;
            else if (canal is (CanalIngesta.MunicipalNit or CanalIngesta.MunicipalPlaca) && !todaLaFuente)
                db.LogMigracion.AddRange(Municipios.Select(m => Log(m.Codigo, fallan.Contains(m.Codigo))));
            else
                db.LogMigracion.AddRange([Log(null, todaLaFuente), .. incompleta ? Municipios.Select(m => Log(m.Codigo, true)) : []]);
            db.ConsultasFuente.AddRange(todaLaFuente ? [Llamada(null, "900123456")] : fallan.SelectMany(m => new[] { Llamada(m, "900123456"), Llamada(m, "900123456") }));
            await db.SaveChangesAsync(Ct);
        });

    /// <summary>Las consultas de un día: las tres de la mañana y, si toca, la de la tarde.</summary>
    private async Task DiaAsync(Guid empresa, int dia, bool tarde = true, string[]? fallan = null)
    {
        await CicloAsync(empresa, CanalIngesta.SimitNit, En(dia, "07:00"));
        await CicloAsync(empresa, CanalIngesta.SimitPlaca, En(dia, "07:05"));
        await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(dia, "07:10"), fallan);
        if (tarde)
            await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(dia, "14:30"));
    }

    private async Task<Guid> DiciembreAsync()
    {
        const TipoEventoTimeline sale = TipoEventoTimeline.InactivadoDesaparicion;
        var empresa = await EmpresaAsync();
        var antes = En(10, "07:00");
        for (var i = 0; i < 11; i++)
            await ComparendoAsync(empresa, $"FIJ{i:000}", "CALI", 1000, antes);
        await ComparendoAsync(empresa, "BBB803", "LA DORADA", 633111, antes, new(2026, 12, 24), new(2027, 1, 8));
        await ComparendoAsync(empresa, "CCC146", "MEDELLIN", 633232, antes, new(2026, 12, 28));
        await ComparendoAsync(empresa, "CCC146", "MEDELLIN", 633232, antes, new(2026, 12, 28));
        await ComparendoAsync(empresa, "CCC146", "ITAGUI", 633105, antes, new(2026, 12, 28));
        await ComparendoAsync(empresa, "DDD560", "BELLO", 633111, antes, new(2026, 12, 28));
        await ComparendoAsync(empresa, "EEE211", "MONTENEGRO", 633111, antes, new(2026, 12, 31));
        await ComparendoAsync(empresa, "EEE211", "MONTENEGRO", 1266222, antes, new(2026, 12, 31));
        await ComparendoAsync(empresa, "SAL181", "CALI", 633111, antes, eventos: (sale, En(23, "14:30")));
        await ComparendoAsync(empresa, "SAL465", "BARRANCABERMEJA", 1288030, antes, eventos: (sale, En(25, "07:00")));
        await ComparendoAsync(empresa, "SAL857", "MEDELLIN", 1266101, antes, eventos: (sale, En(25, "14:30")));
        await ComparendoAsync(empresa, "SAL594", "MEDELLIN", 633232, antes, eventos: (sale, En(27, "14:30")));
        await ComparendoAsync(empresa, "ENT070", "MEDELLIN", 633232, En(23, "14:30"));
        await ComparendoAsync(empresa, "ENT880", "CHIA", 633111, En(25, "07:00"));
        // Uno que salió antes del periodo y uno pagado con descuento: no cuentan en nada.
        await ComparendoAsync(empresa, "VIE001", "CALI", 1, antes, new(2026, 12, 29), eventos: (sale, En(12, "07:00")));

        for (var dia = 23; dia <= 28; dia++)
            await DiaAsync(empresa, dia);
        await DiaAsync(empresa, 29, tarde: false, fallan: ["SEG-BEL"]);
        return empresa;
    }

    [Fact]
    public async Task Diciembre_DaLoMismoQueElControlDeCadaManana()
    {
        Omitir(api);
        var empresa = await DiciembreAsync();

        var dia24 = await SeguimientoAsync(empresa, En(24, "08:00"));
        dia24.GetProperty("mensaje").GetString().Should().Be("""
            Buenos días. Seguimiento de Comparendos, Movilidad Ejemplo&Co, jueves 24 de diciembre:

            - Consultas: el SIMIT y los 8 municipios respondieron bien.
            - Comparendos activos: 22, igual que en el corte anterior.
            - Entró 1: ENT070 (Medellín, $633.232).
            - Salió 1, ya no aparece en las fuentes: SAL181 (Cali, $633.111).
            - Descuentos por vencer: el 50 % de BBB803 (La Dorada) vence hoy. El lunes 28 de diciembre vencen el de CCC146 (3 comparendos, Medellín e Itagüí) y el de DDD560 (Bello).
            """.ReplaceLineEndings("\n"));
        dia24.GetProperty("consultas").GetProperty("corrieron").GetInt32().Should().Be(4);

        var dia28 = await SeguimientoAsync(empresa, En(28, "08:00"));
        dia28.GetProperty("mensaje").GetString().Should().StartWith("Buenos días. Seguimiento de Comparendos, Movilidad Ejemplo&Co, lunes 28 de diciembre (desde el jueves 24 a las 8:00 a. m.):");
        Linea(dia28, "Consultas").Should().Be("Consultas: el SIMIT y los 8 municipios respondieron bien en las 16 consultas.");
        Linea(dia28, "Comparendos").Should().Be("Comparendos activos: 20, dos menos que en el corte anterior (22).");
        Linea(dia28, "Entró").Should().Be("Entró 1: ENT880 (Chía, $633.111).");
        Linea(dia28, "Salieron").Should().Be("Salieron 3, ya no aparecen en las fuentes: SAL465 (Barrancabermeja, $1.288.030), SAL857 (Medellín, $1.266.101) y SAL594 (Medellín, $633.232).");
        Placas(dia28, "descuentos").Should().Equal(["CCC146", "CCC146", "CCC146", "DDD560"]);

        var dia29 = await SeguimientoAsync(empresa, En(29, "08:00"));
        Linea(dia29, "Consultas").Should().Be("Consultas: el SIMIT y 7 de 8 municipios respondieron bien. Bello falla desde hoy a las 7:10 a. m.: no se pudo abrir una conexión segura con su portal.");
        Linea(dia29, "Comparendos").Should().Be("Comparendos activos: 20, igual que en el corte anterior.");
        Placas(dia29, "entraron").Should().BeEmpty();
        Placas(dia29, "salieron").Should().BeEmpty();
        Linea(dia29, "Descuentos").Should().Be("Descuentos por vencer: el 50 % de EEE211 (2 comparendos, Montenegro) vence el jueves 31 de diciembre.");
        var rondas = Rondas(dia29);
        rondas.Select(r => r.Estado).Should().Equal(["Pendiente", "ConFallas", "Bien", "Bien", "Bien"]);
        rondas[0].Cuando.Should().Be(En(29, "14:30"));
        rondas[1].Detalle.Should().Be("Bello: no se pudo abrir una conexión segura con su portal. Falla desde esta consulta. Los otros 7 municipios respondieron bien.");
        dia29.GetProperty("rondas")[1].GetProperty("tecnico").GetString().Should().Be(ErrorSsl);

        // Un día pasado, visto después, da lo de ese día hasta su cierre.
        var pasado = await SeguimientoAsync(empresa, En(29, "08:00"), "&desde=2026-12-23T08:00&hasta=2026-12-24");
        pasado.GetProperty("activos").GetInt32().Should().Be(22);
        Placas(pasado, "salieron").Should().Equal(["SAL181"]);
    }

    [Fact]
    public async Task LosActivosDeAhora_SonLosMismosDeLaBandeja()
    {
        Omitir(api);
        var empresa = await DiciembreAsync();
        var s = await SeguimientoAsync(empresa, En(29, "08:00"));
        s.GetProperty("activos").GetInt32().Should().Be(await api.EnDbAsync(db => db.Comparendos.CountAsync(c => c.TenantId == empresa && c.Activo, Ct)));
    }

    [Fact]
    public async Task EntrarSalirYVolver_ElConteoSiempreCuadra()
    {
        Omitir(api);
        var empresa = await EmpresaAsync();
        var antes = En(10, "07:00");
        const TipoEventoTimeline sale = TipoEventoTimeline.InactivadoDesaparicion, usuario = TipoEventoTimeline.InactivadoOperador, vuelve = TipoEventoTimeline.Reactivado;
        await ComparendoAsync(empresa, "AAA001", "CALI", 1, antes);
        await ComparendoAsync(empresa, "AAA002", "CALI", 1, antes, eventos: [(sale, En(28, "14:30")), (usuario, En(28, "16:00"))]); // dos inactivaciones: sale una vez
        await ComparendoAsync(empresa, "AAA003", "CALI", 1, antes, eventos: [(sale, En(20, "07:00")), (vuelve, En(28, "14:30"))]); // vuelve
        await ComparendoAsync(empresa, "AAA004", "CALI", 1, antes, eventos: [(sale, En(28, "09:00")), (vuelve, En(28, "14:30"))]); // sale y vuelve
        await ComparendoAsync(empresa, "AAA005", "CALI", 1, En(28, "14:30"), eventos: (usuario, En(29, "07:30"))); // entra y sale
        await ComparendoAsync(empresa, "AAA006", "CALI", 1, antes, eventos: (sale, En(29, "09:00"))); // sale después del corte
        await ComparendoAsync(empresa, "AAA007", "CALI", 1, antes, pagado: true, fin50: new(2026, 12, 29)); // pagado: sigue activo, sin aviso de descuento

        // Se mira a las 9:30 el periodo de ayer a hoy, y también con el corte exacto en una de las salidas.
        var s = await SeguimientoAsync(empresa, En(29, "08:00"));
        (s.GetProperty("activosAlInicio").GetInt32(), s.GetProperty("activos").GetInt32()).Should().Be((5, 5));
        Placas(s, "entraron").Should().BeEquivalentTo(["AAA003", "AAA004", "AAA005"]);
        Placas(s, "salieron").Should().BeEquivalentTo(["AAA002", "AAA004", "AAA005"]);
        s.GetProperty("salieron").EnumerateArray().Single(m => m.GetProperty("placa").GetString() == "AAA005").GetProperty("motivo").GetString().Should().Be("Lo inactivó un usuario");
        s.GetProperty("entraron").EnumerateArray().Single(m => m.GetProperty("placa").GetString() == "AAA003").GetProperty("motivo").GetString().Should().Be("Volvió a aparecer en las fuentes");
        Linea(s, "Salieron").Should().Contain("2 ya no aparecen en las fuentes:").And.Contain("1 lo inactivó un usuario: AAA005");
        s.GetProperty("descuentos").GetArrayLength().Should().Be(0);

        foreach (var (desde, ahora) in new[] { ("2026-12-28T14:30", "08:00"), ("2026-12-28T09:00", "09:00"), ("2026-12-20T07:00", "09:01"), ("2026-12-01T00:00", "10:00") })
        {
            var x = await SeguimientoAsync(empresa, En(29, ahora), $"&desde={desde}");
            (x.GetProperty("activosAlInicio").GetInt32() + x.GetProperty("entraron").GetArrayLength() - x.GetProperty("salieron").GetArrayLength())
                .Should().Be(x.GetProperty("activos").GetInt32(), $"desde {desde} hasta las {ahora}");
        }
    }

    [Fact]
    public async Task Fallas_DesdeCuandoVienen_YCuandoSeRecuperan()
    {
        Omitir(api);
        var empresa = await EmpresaAsync();
        // Bello viene fallando desde antes del periodo; Chía falla y se recupera; un ciclo «parcial» de Bello el 24 no corta la racha.
        await DiaAsync(empresa, 26);
        await DiaAsync(empresa, 27, tarde: false, fallan: ["SEG-BEL"]);
        await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(27, "14:30"), ["SEG-BEL"]);
        await DiaAsync(empresa, 28, tarde: false, fallan: ["SEG-BEL"]);
        await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(28, "14:30"), ["SEG-BEL", "SEG-CHI"]);
        await DiaAsync(empresa, 29, tarde: false, fallan: ["SEG-BEL"]);

        var s = await SeguimientoAsync(empresa, En(29, "08:00"));
        Linea(s, "Consultas").Should().Be("Consultas: el SIMIT y 7 de 8 municipios respondieron bien. Bello falla desde el domingo 27 a las 7:10 a. m.: no se pudo abrir una conexión segura con su portal. Chía falló ayer a las 2:30 p. m. y ya se recuperó.");
        Rondas(s).Where(r => r.Estado == "ConFallas").Select(r => r.Detalle).Should().Equal(
            "Bello: no se pudo abrir una conexión segura con su portal. Falla desde el domingo 27 a las 7:10 a. m. Los otros 7 municipios respondieron bien.",
            "Bello: no se pudo abrir una conexión segura con su portal. Falla desde el domingo 27 a las 7:10 a. m. Chía: no se pudo abrir una conexión segura con su portal. Falla desde esta consulta. Los otros 6 municipios respondieron bien.");
    }

    [Fact]
    public async Task Falla_PorNitYPorPlaca_SeNombraUnaVez_YSoloSeRecuperaCuandoRespondeEnTodo()
    {
        Omitir(api);
        var empresa = await EmpresaAsync();
        await DiaAsync(empresa, 28, tarde: false, fallan: ["SEG-CHI"]);
        await CicloAsync(empresa, CanalIngesta.MunicipalPlaca, En(28, "14:00"), ["SEG-BEL", "SEG-CHI"]);
        await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(28, "14:30"), ["SEG-BEL"]);
        await DiaAsync(empresa, 29, tarde: false);

        // Los dos respondieron por NIT el 29, pero por placa la última sigue siendo una falla. Desde: la que no se ha recuperado.
        Linea(await SeguimientoAsync(empresa, En(29, "08:00")), "Consultas")
            .Should().Be("Consultas: el SIMIT y 6 de 8 municipios respondieron bien. Bello y Chía fallan desde ayer a las 2:00 p. m.: no se pudo abrir una conexión segura con su portal.");

        // Ya responde por placa, falla otra vez y se recupera: se dice una vez, con la última.
        await CicloAsync(empresa, CanalIngesta.MunicipalPlaca, En(29, "08:10"));
        await CicloAsync(empresa, CanalIngesta.MunicipalPlaca, En(29, "09:00"), ["SEG-BEL"]);
        await CicloAsync(empresa, CanalIngesta.MunicipalPlaca, En(29, "09:30"));
        Linea(await SeguimientoAsync(empresa, En(29, "10:00")), "Consultas")
            .Should().Be("Consultas: el SIMIT y los 8 municipios respondieron bien. Chía falló ayer a las 2:00 p. m. y ya se recuperó. Bello falló hoy a las 9:00 a. m. y ya se recuperó.");
    }

    [Fact]
    public async Task FallaDeTodaLaConsulta_NoCorrio_YEnCurso()
    {
        Omitir(api);
        var empresa = await EmpresaAsync();
        await DiaAsync(empresa, 28);
        // El 29: SIMIT por NIT no responde, SIMIT por placa no corrió y la de municipios está corriendo.
        await CicloAsync(empresa, CanalIngesta.SimitNit, En(29, "07:00"), todaLaFuente: true, error: "Sin respuesta en 30 s (timeout)");
        await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(29, "07:10"), resultado: ResultadoCiclo.EnCurso);
        await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(28, "10:00"), manual: true, obtenidas: 0);

        var s = await SeguimientoAsync(empresa, En(29, "08:00"));
        var rondas = Rondas(s);
        rondas.Select(r => (r.Estado, r.Fuente)).Should().Equal(
            ("Pendiente", "Municipios por NIT"), ("EnCurso", "Municipios por NIT"), ("NoCorrio", "SIMIT por placa"), ("NoRespondio", "SIMIT por NIT"), ("Bien", "Municipios por NIT"), ("Bien", "Municipios por NIT"));
        rondas[3].Detalle.Should().Be("No respondió a tiempo. Falla desde esta consulta.");
        rondas[4].Detalle.Should().Be("8 comparendos");
        rondas[5].Detalle.Should().Be("Sin comparendos", "responder sin comparendos no es una falla");
        s.GetProperty("rondas")[5].GetProperty("manual").GetBoolean().Should().BeTrue();
        Linea(s, "Consultas").Should().Be("Consultas: los 8 municipios respondieron bien. El SIMIT por NIT falla desde hoy a las 7:00 a. m.: no respondió a tiempo. No corrió la de SIMIT por placa de hoy a las 7:05 a. m. La de municipios por NIT de hoy a las 7:10 a. m. sigue corriendo.");

        // A los 10 minutos todavía se espera; a los 15 ya no corrió.
        Rondas(await SeguimientoAsync(empresa, En(29, "07:19"))).Should().Contain(r => r.Estado == "Pendiente" && r.Fuente == "SIMIT por placa");
        Rondas(await SeguimientoAsync(empresa, En(29, "07:20"))).Should().Contain(r => r.Estado == "NoCorrio" && r.Fuente == "SIMIT por placa");
    }

    private Task HorarioAsync(Guid empresa, CanalIngesta canal, params string[] horas) =>
        api.EnDbAsync(async db =>
        {
            (await db.ConfiguracionConsultaCanales.SingleAsync(c => c.TenantId == empresa && c.Canal == canal, Ct)).Horas = [.. horas];
            await db.SaveChangesAsync(Ct);
        });

    /// <summary>Revisión de REX: lo que corre a la hora del corte no puede salir como «no hubo ninguna» ni perderse entre dos seguimientos.</summary>
    [Fact]
    public async Task LaQueCorreALaHoraDelCorte_SaleEnCurso_YConSuResultadoEnElSiguiente()
    {
        Omitir(api);
        var empresa = await EmpresaAsync();
        foreach (var c in new[] { CanalIngesta.SimitNit, CanalIngesta.SimitPlaca })
            await HorarioAsync(empresa, c);
        await HorarioAsync(empresa, CanalIngesta.MunicipalNit, "07:50", "14:30");
        await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(29, "07:50"), ["SEG-BEL"], fin: En(29, "08:06"));

        var corte = await SeguimientoAsync(empresa, En(29, "08:00"), "&desde=2026-12-29T00:00");
        Rondas(corte).Select(r => r.Estado).Should().Equal(["Pendiente", "EnCurso"]);
        corte.GetProperty("consultas").GetProperty("enCurso").GetInt32().Should().Be(1);
        Linea(corte, "Consultas").Should().Be("Consultas: la de municipios por NIT de hoy a las 7:50 a. m. sigue corriendo.");

        // Bello falló en esa consulta y se recuperó por la tarde: el seguimiento que empieza a las 8:00 lo cuenta.
        await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(29, "14:30"));
        var siguiente = await SeguimientoAsync(empresa, En(29, "18:00"), "&desde=2026-12-29T08:00");
        Rondas(siguiente).Select(r => r.Estado).Should().Equal(["Bien", "ConFallas"]);
        Linea(siguiente, "Consultas").Should().Contain("Bello falló hoy a las 7:50 a. m. y ya se recuperó.");
        // Si termina justo a la hora del corte, sale con su resultado en ese y no se repite en el siguiente.
        Rondas(await SeguimientoAsync(empresa, En(29, "08:06"), "&desde=2026-12-29T00:00")).Select(r => r.Estado).Should().Equal(["Pendiente", "ConFallas"]);
        Rondas(await SeguimientoAsync(empresa, En(29, "18:00"), "&desde=2026-12-29T08:06")).Should().ContainSingle();
    }

    [Fact]
    public async Task DeUnDiaPasado_LaQueCruzoLaMedianoche_SeguiaCorriendoAlCierre()
    {
        Omitir(api);
        var empresa = await EmpresaAsync();
        await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(27, "23:50"), fin: En(28, "00:10"));
        var s = await SeguimientoAsync(empresa, En(29, "08:00"), "&desde=2026-12-27T00:00&hasta=2026-12-27");
        Rondas(s).Should().Contain(r => r.Estado == "EnCurso" && r.Detalle == "Seguía corriendo al cierre del día.");
        Linea(s, "Consultas").Should().Contain("a de municipios por NIT del domingo 27 a las 11:50 p. m. seguía corriendo al cierre.");
        Rondas(await SeguimientoAsync(empresa, En(29, "08:00"), "&desde=2026-12-28T00:00")).Should().Contain(r => r.Estado == "Bien");
    }

    [Fact]
    public async Task LaPendienteALaHoraDelCorte_SeResuelveEnElSiguiente_YLaQueSiCorrioNoSeReclama()
    {
        Omitir(api);
        var empresa = await EmpresaAsync();
        await HorarioAsync(empresa, CanalIngesta.SimitNit, "07:44");
        await HorarioAsync(empresa, CanalIngesta.SimitPlaca, "07:50");
        await HorarioAsync(empresa, CanalIngesta.MunicipalNit, "07:52");
        await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(29, "07:52"));

        Rondas(await SeguimientoAsync(empresa, En(29, "08:00"), "&desde=2026-12-29T00:00")).Select(r => (r.Estado, r.Fuente)).Should().Equal(
            ("Bien", "Municipios por NIT"), ("Pendiente", "SIMIT por placa"), ("NoCorrio", "SIMIT por NIT"));
        // La de las 7:44 ya se dijo en el corte anterior; la de las 7:52 corrió y también. Solo queda la que estaba pendiente.
        var s = await SeguimientoAsync(empresa, En(29, "09:00"), "&desde=2026-12-29T08:00");
        Rondas(s).Select(r => (r.Estado, r.Fuente)).Should().Equal(("NoCorrio", "SIMIT por placa"));
        Linea(s, "Consultas").Should().Be("Consultas: no corrió la de SIMIT por placa de hoy a las 7:50 a. m.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnaConsultaSinRespuestaDeNadie_NoAcortaDesdeCuandoFallaUnMunicipio(bool incompleta)
    {
        Omitir(api);
        var empresa = await EmpresaAsync();
        await DiaAsync(empresa, 26);
        await DiaAsync(empresa, 27, tarde: false, fallan: ["SEG-BEL"]);
        await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(27, "14:30"), todaLaFuente: true, incompleta: incompleta);
        await DiaAsync(empresa, 28, tarde: false, fallan: ["SEG-BEL"]);
        await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(28, "14:30"), ["SEG-BEL"]);
        await DiaAsync(empresa, 29, tarde: false, fallan: ["SEG-BEL"]);
        foreach (var desde in new[] { "", "&desde=2026-12-26T08:00" })
            Linea(await SeguimientoAsync(empresa, En(29, "08:00"), desde), "Consultas").Should().Contain("Bello falla desde el domingo 27 a las 7:10 a. m.", $"desde «{desde}»");
    }

    [Fact]
    public async Task ColgadaMasDeDosHoras_NoRespondio_YSinClavesNoSeDiceQueElSimitRespondio()
    {
        Omitir(api);
        var empresa = await EmpresaAsync();
        await CicloAsync(empresa, CanalIngesta.MunicipalNit, En(29, "07:10"), resultado: ResultadoCiclo.EnCurso);
        await CicloAsync(empresa, CanalIngesta.SimitNit, En(29, "07:00"), claves: 0, obtenidas: 0);
        Rondas(await SeguimientoAsync(empresa, En(29, "09:09"))).Should().Contain(r => r.Estado == "EnCurso");
        var s = await SeguimientoAsync(empresa, En(29, "09:11"));
        Rondas(s).Should().Contain(r => r.Estado == "NoRespondio" && r.Detalle.StartsWith("La consulta no terminó."));
        Rondas(s).Should().Contain(r => r.Detalle == "No había NIT ni placas para consultar.");
        Linea(s, "Consultas").Should().NotContain("respondió bien").And.Contain("la consulta de municipios falla desde hoy a las 7:10 a. m.: la consulta no terminó.");
    }

    /// <summary>Con el ciclo de verdad, para que un cambio en lo que registra la ingesta se note aquí.</summary>
    [Fact]
    public async Task ConElCicloReal_FallaUnaParteDeLasPlacas_YUnaParteDeLosMunicipios()
    {
        Omitir(api);
        var empresa = await EmpresaAsync();
        api.Reloj.En(En(29, "07:05"));
        string[] placas = ["SGA101", "SGA102", "SGA103", "SGA104"];
        var gestora = api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoGestionar]));
        (await gestora.PostAsJsonAsync("/api/v1/comparendos/monitoreo/placas", new { placas }, Ct)).EnsureSuccessStatusCode();
        (await gestora.PostAsJsonAsync("/api/v1/comparendos/monitoreo/nits", new { numero = "900777123" }, Ct)).EnsureSuccessStatusCode();
        api.Fuente.Respuestas["SimitPlaca:SGA102"] = () => RespuestaFuente.Error(TipoErrorFuente.Timeout, "Sin respuesta en 30 s");
        await api.CicloAsync(CanalIngesta.SimitPlaca, empresa);
        var variantes = Flit.Comparendos.Domain.Identificadores.Nit.Variantes("900777123").ToList();
        variantes.Should().HaveCount(2);
        var activos = await api.EnDbAsync(db => db.MunicipiosFuente.Where(m => m.Activo).Select(m => m.CodigoFuente).ToListAsync(Ct));
        api.Fuente.Respuestas[$"MunicipalNit:{variantes[0]}"] = () => new RespuestaFuente(activos.Select(m => new ResultadoParcial(m, ResultadoConsulta.ExitosaVacia, [])).ToList(), 200, 5, null, null);
        api.Fuente.Respuestas[$"MunicipalNit:{variantes[1]}"] = () => RespuestaFuente.Error(TipoErrorFuente.Timeout, "Sin respuesta en 30 s");
        await api.CicloAsync(CanalIngesta.MunicipalNit, empresa);

        var s = await SeguimientoAsync(empresa, En(29, "08:00"));
        Rondas(s).Single(r => r.Fuente == "SIMIT por placa" && r.Estado == "ConFallas").Detalle.Should().Be("No respondió a tiempo en 1 de 4 placas. Falla desde esta consulta.");
        var municipal = Rondas(s).Single(r => r.Fuente == "Municipios por NIT" && r.Estado == "ConFallas");
        municipal.Detalle.Should().StartWith("No respondió a tiempo. Falla desde esta consulta.").And.NotContain("Bello");
        Linea(s, "Consultas").Should().Contain("La consulta de municipios falla desde hoy a las 7:05 a. m.: no respondió a tiempo.").And.NotContain("municipios respondieron");
    }

    [Fact]
    public async Task NoCorrio_NoSeInventaAntesDelUltimoCambioDeHorario_NiEnFestivosSiSoloVaEnHabiles()
    {
        Omitir(api);
        var empresa = await EmpresaAsync();
        // Configurada el 22 a las 3:00 p. m.: lo del 22 por la mañana no se reclama.
        var s = await SeguimientoAsync(empresa, En(22, "16:00"), "&desde=2026-12-21T08:00");
        s.GetProperty("rondas").GetArrayLength().Should().Be(0);
        Linea(s, "Consultas").Should().Be("Consultas: no hubo ninguna en este periodo.");

        await api.EnDbAsync(db => db.ConfiguracionConsultaCanales.Where(c => c.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(c => c.SoloDiasHabiles, true), Ct));
        // El 25 es festivo y el 26 y 27, fin de semana: solo faltan las del 24 y el 28.
        Rondas(await SeguimientoAsync(empresa, En(28, "12:00"), "&desde=2026-12-24T00:00")).Where(r => r.Estado == "NoCorrio").Select(r => Flit.Comparendos.Domain.Tiempo.ColombiaTime.DayOf(r.Cuando).Day).Distinct().Should().BeEquivalentTo([24, 28]);

        await api.EnDbAsync(db => db.ConfiguracionConsultaCanales.Where(c => c.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(c => c.Encendido, false), Ct));
        Linea(await SeguimientoAsync(empresa, En(28, "12:00")), "Consultas").Should().Be("Consultas: la empresa no tiene consultas programadas.");
    }

    [Fact]
    public async Task UnaEmpresaNoRecibeNadaDeOtra_YLasConsultasDeTodasNoSeMezclan()
    {
        Omitir(api);
        var (a, b) = (await EmpresaAsync(), await EmpresaAsync("Otra S.A."));
        await ComparendoAsync(b, "BBB001", "CALI", 1, En(28, "14:30"), new(2026, 12, 29), eventos: (TipoEventoTimeline.InactivadoDesaparicion, En(29, "07:00")));
        await ComparendoAsync(b, "BBB002", "CALI", 1, En(28, "14:30"), new(2026, 12, 29));
        await DiaAsync(b, 28);
        await CicloAsync(b, CanalIngesta.MunicipalNit, En(29, "07:10"), ["SEG-CAL"]);
        // Una consulta de todas las empresas a la vez (las de antes): no se sabe qué parte es de esta, y no se cuenta.
        await CicloAsync(null, CanalIngesta.SimitNit, En(28, "09:00"), dueno: a);

        var s = await SeguimientoAsync(a, En(29, "08:00"));
        (s.GetProperty("activos").GetInt32(), s.GetProperty("activosAlInicio").GetInt32()).Should().Be((0, 0));
        foreach (var lista in new[] { "entraron", "salieron", "descuentos" })
            s.GetProperty(lista).GetArrayLength().Should().Be(0, lista);
        Rondas(s).Should().OnlyContain(r => r.Estado == "NoCorrio" || r.Estado == "Pendiente");
        s.GetRawText().Should().NotContain("BBB00").And.NotContain("Cali");
        Placas(await SeguimientoAsync(b, En(29, "08:00")), "entraron").Should().BeEquivalentTo(["BBB001", "BBB002"]);
    }

    [Fact]
    public async Task EnRevision_CuentaLosRetenidos_SoloConElProveedorVigente()
    {
        Omitir(api);
        var empresa = await EmpresaAsync();
        await DiaAsync(empresa, 28);
        var revision = await api.EnDbAsync(db => db.ConfiguracionConsultaCanales.Where(c => c.TenantId == empresa && c.Canal == CanalIngesta.SimitNit).Select(c => c.RevisionProveedor).SingleAsync(Ct));
        Guid[] retenidos = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        await api.EnDbAsync(async db =>
        {
            var log = await db.LogMigracion.FirstAsync(l => l.TenantId == empresa && l.Canal == CanalIngesta.SimitNit, Ct);
            (log.ComparendosEnRevisionPorAusencia, log.RevisionProveedor) = (retenidos, revision);
            var viejo = await db.LogMigracion.FirstAsync(l => l.TenantId == empresa && l.Canal == CanalIngesta.SimitPlaca, Ct);
            (viejo.ComparendosEnRevisionPorAusencia, viejo.RevisionProveedor) = ([Guid.NewGuid()], Guid.NewGuid());
            await db.SaveChangesAsync(Ct);
        });
        var s = await SeguimientoAsync(empresa, En(29, "08:00"));
        s.GetProperty("enRevision").GetInt32().Should().Be(3);
        Linea(s, "En revisión").Should().StartWith("En revisión: 3 comparendos");
    }

    [Fact]
    public async Task SoloSuperAdmin_ConEmpresaYRangoValidos()
    {
        Omitir(api);
        var empresa = await EmpresaAsync();
        api.Reloj.En(En(29, "08:00"));
        (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ReportesVer, Permisos.BandejaVer, Permisos.MonitoreoGestionar])).GetAsync($"{Base}?empresa={empresa}", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.ReportesVer])).GetAsync(Base, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await api.Anonimo().GetAsync($"{Base}?empresa={empresa}", Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        async Task Rechaza(string consulta, HttpStatusCode estado, string codigo)
        {
            var r = await Super.GetAsync($"{Base}{consulta}", Ct);
            r.StatusCode.Should().Be(estado, consulta);
            (await r.Content.ReadAsStringAsync(Ct)).Should().Contain(codigo);
        }

        await Rechaza("", HttpStatusCode.BadRequest, "EMPRESA_REQUERIDA");
        await Rechaza($"?empresa={empresa}&hasta=2026-12-30", HttpStatusCode.UnprocessableEntity, "RANGO_INVALIDO");
        await Rechaza($"?empresa={empresa}&desde=2026-11-01T08:00", HttpStatusCode.UnprocessableEntity, "RANGO_INVALIDO");
        await Rechaza($"?empresa={empresa}&hasta=0001-01-01", HttpStatusCode.UnprocessableEntity, "RANGO_INVALIDO");
        await Rechaza($"?empresa={empresa}&desde=9999-12-31T23:59", HttpStatusCode.UnprocessableEntity, "RANGO_INVALIDO");
        (await Super.GetAsync($"{Base}?empresa={Guid.NewGuid()}", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
