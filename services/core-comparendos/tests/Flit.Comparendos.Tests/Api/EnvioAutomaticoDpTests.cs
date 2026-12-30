using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.DerechosPeticion;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Modulos.Ingesta.Fuentes;
using Flit.Comparendos.Api.Modulos.Trabajos;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// Epic #14606 y DP 2.0 (S1.5): el trabajo diario que arma y envía solo las cartas, sin duplicar, con tope de cartas por empresa y día,
/// apagado por defecto y solo con un texto aprobado. Cada prueba arma su propia empresa; ninguna depende del orden.
/// </summary>
public sealed class EnvioAutomaticoDpTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>, IAsyncLifetime
{
    private static readonly Guid Organismo = Guid.Parse("aaaaaaaa-0001-4000-8000-000000000001");
    private static int _nit = 700_000_000;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync()
    {
        (Api.AlArmarTodas, Api.AlLeerMarca) = (null, null);
        Api.Fallan.Clear();
        Api.Productos.Apagadas.Clear();
        Api.Productos.Fallan.Clear();
        Api.Productos.Expiran.Clear();
        return ValueTask.CompletedTask;
    }

    // ───────────────────────── Herramientas ─────────────────────────

    /// <summary>Comparendo de agente impuesto y notificado hace más de un año: tiene argumentos y ya no tiene descuento.</summary>
    private static ItemFuente Viejo(string numero) => Item(numero, fotomulta: false) with { FechaImposicion = new DateOnly(2025, 6, 1), FechaNotificacion = new DateOnly(2025, 6, 5) };

    /// <summary>Empresa con el envío automático encendido, un representante con firma y un organismo que recibe por correo.</summary>
    private async Task<Guid> EmpresaListaAsync(int tope = 50, bool encendido = true, bool conRepresentante = true, bool admiteOrganismo = true, bool conFirma = true, bool exigeRepresentante = true)
    {
        Api.Reloj.Hoy(Hoy);
        await ProcesarAsync();
        (await Super.PatchAsJsonAsync($"{Raiz}/admin/organismos/{Organismo}", new { correosRadicacion = new[] { Buzon }, admiteDpPorCorreo = admiteOrganismo }, Ct)).EnsureSuccessStatusCode();
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"));
        var empresa = await EmpresaAsync(Api, dp: true, requiereRl: exigeRepresentante);
        if (conRepresentante)
        {
            var cliente = Api.Cliente(new UsuarioDePrueba(empresa, Operador));
            var rl = await (await cliente.PostAsJsonAsync($"{Raiz}/representantes", new
            {
                alcance = "Empresa", tipoDocumento = "CC", numeroDocumento = "52123456", nombres = "Persona de Prueba", correo = "rl@gestora.test", cargo = "Representante legal",
                direccionNotificacion = "Calle 100 # 9A-45", permisoEnvioDp = true, permisoCambioContraventor = true,
            }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
            if (conFirma)
                await FirmaAsync(empresa, rl.GetProperty("id").GetGuid());
        }

        if (encendido)
            (await Super.PutAsJsonAsync($"{Raiz}/admin/empresas/{empresa}/envio-automatico-dp", new { activo = true, topeDiario = tope }, Ct)).EnsureSuccessStatusCode();
        return empresa;
    }

    /// <summary>Comparendos viejos de un mismo propietario ante un mismo organismo: caben en una carta. Devuelve los de la empresa por número.</summary>
    private Task<Dictionary<string, Guid>> ComparendosAsync(Guid empresa, string prefijo, int cantidad) =>
        IngresarAsync(Api, empresa, [.. Enumerable.Range(1, cantidad).Select(i => Viejo($"{prefijo}-{i}"))]);

    /// <summary>Un comparendo viejo de cada propietario, del más antiguo al más reciente: salen en cartas separadas.</summary>
    private async Task<Guid[]> DeVariosAsync(Guid empresa, string prefijo, int cantidad)
    {
        var primero = (await ComparendosAsync(empresa, prefijo, 1)).Single(x => x.Key == $"{prefijo}1").Value;
        return await Api.EnDbAsync(async db =>
        {
            var modelo = await db.Comparendos.SingleAsync(c => c.Id == primero, Ct);
            var rl = await db.RepresentantesLegales.AsNoTracking().SingleOrDefaultAsync(r => r.TenantId == empresa && r.Alcance == AlcanceRepresentante.Empresa, Ct);
            var ids = new List<Guid>();
            for (var i = 1; i <= cantidad; i++)
            {
                var nit = new IdentificacionMonitoreada { Id = Guid.CreateVersion7(), TenantId = empresa, NumeroBase = $"{Interlocked.Increment(ref _nit)}", NombreTitular = $"PROPIETARIO {i} S.A.S.", CreadoEn = Api.Reloj.Ahora };
                db.IdentificacionesMonitoreadas.Add(nit);
                if (rl is not null)
                {
                    var suyo = (RepresentanteLegal)db.Entry(rl).CurrentValues.Clone().ToObject();
                    (suyo.Id, suyo.Alcance, suyo.IdentificacionMonitoreadaId) = (Guid.CreateVersion7(), AlcanceRepresentante.Identificacion, nit.Id);
                    db.RepresentantesLegales.Add(suyo);
                }

                var c = i == 1 ? modelo : Clon(db.Entry(modelo).CurrentValues.Clone().ToObject(), modelo, i);
                c.NumeroDocumentoInfractor = nit.NumeroBase;
                if (i > 1)
                    db.Comparendos.Add(c);
                ids.Add(c.Id);
            }

            await db.SaveChangesAsync(Ct);
            return ids.ToArray();
        });
    }

    private Task<Guid> OtroDelMismoDuenoAsync(Guid comparendo) => Api.EnDbAsync(async db =>
    {
        var modelo = await db.Comparendos.SingleAsync(c => c.Id == comparendo, Ct);
        var otro = Clon(db.Entry(modelo).CurrentValues.Clone().ToObject(), modelo, 9);
        db.Comparendos.Add(otro);
        await db.SaveChangesAsync(Ct);
        return otro.Id;
    });

    private static Comparendo Clon(object clon, Comparendo modelo, int i)
    {
        var c = (Comparendo)clon;
        (c.Id, c.Numero, c.NumeroNormalizado, c.CreadoEn) = (Guid.CreateVersion7(), $"{modelo.Numero[..^1]}{i}", $"{modelo.NumeroNormalizado[..^1]}{i}", modelo.CreadoEn.AddSeconds(i));
        return c;
    }

    private Task<List<CartaDp>> CartasAsync(Guid empresa) =>
        Api.EnDbAsync(db => db.CartasDp.AsNoTracking().Where(c => c.TenantId == empresa).OrderBy(c => c.CreadoEn).ThenBy(c => c.Radicado).ToListAsync(Ct));

    private Task<List<Guid>> EnviadosAsync(Guid empresa) =>
        Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.TenantId == empresa && d.Estado == EstadoDp.Enviado).Select(d => d.ComparendoId).ToListAsync(Ct));

    private Task<int> CorreosAsync(Guid empresa, TipoComunicacion tipo = TipoComunicacion.DpOt) => Api.EnDbAsync(db => db.Comunicaciones.CountAsync(c => c.TenantId == empresa && c.Tipo == tipo, Ct));

    private Task<List<LineaDeTiempo>> OmisionesAsync(Guid empresa) => Api.EnDbAsync(db => db.Timeline
        .Where(t => t.TenantId == empresa && t.Tipo == TipoEventoTimeline.DpAutomaticoOmitido).Select(t => new LineaDeTiempo(t.ComparendoId, t.Descripcion, t.Datos!)).ToListAsync(Ct));

    private sealed record LineaDeTiempo(Guid Comparendo, string Descripcion, string Datos);

    private Task<ResultadoCiclo?> UltimoResultadoAsync() => Api.EnDbAsync(db => db.TrabajosProgramados.Where(t => t.Tipo == TipoTrabajo.EnvioAutomaticoDp).Select(t => t.UltimoResultado).SingleAsync(Ct));

    private Task<int> MarcarAsync(Guid comparendo, bool pagado) => Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == comparendo).ExecuteUpdateAsync(u => u.SetProperty(c => c.Pagado, pagado), Ct));

    // ───────────────────────── Lo básico ─────────────────────────

    [Fact]
    public async Task Apagado_por_defecto_no_envia_nada()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync(encendido: false);
        await ComparendosAsync(empresa, "OFF", 2);

        await CorrerAsync(empresa);

        (await CartasAsync(empresa)).Should().BeEmpty("sin dpAutomaticoActivo el trabajo no hace nada");
    }

    [Fact]
    public async Task Los_de_un_propietario_van_en_una_carta_enviada_por_el_sistema_y_la_cola_no_la_toma()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        var ids = await ComparendosAsync(empresa, "OK", 2);
        // La cola de cartas corre todo el tiempo: si la tomara, el trabajo no sabría si salió.
        bool? laTomoLaCola = null;
        Api.AlArmarTodas = async s =>
        {
            if (s.TenantId == empresa)
                laTomoLaCola = await Api.App.Services.GetRequiredService<ProcesadorCartas>().ProcesarSiguienteAsync(Ct);
        };

        await CorrerAsync(empresa);

        laTomoLaCola.Should().BeFalse("la carta nace tomada por el trabajo");
        var carta = (await CartasAsync(empresa)).Should().ContainSingle().Subject;
        carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, Total = 2, EnvioAutomatico = true, EnviadoPor = (Guid?)null, Canal = CanalRadicacionDp.Correo, FechaRadicacion = (DateOnly?)Hoy });
        carta.Radicado.Should().StartWith("DP-");
        carta.TextoVersionId.Should().NotBeNull();
        var (_, dps, comparendos) = await LeerAsync(carta.Id);
        dps.Select(d => d.ComparendoId).Should().BeEquivalentTo(ids.Values);
        dps.Should().OnlyContain(d => d.EnvioAutomatico && d.EnviadoPor == Guid.Empty && d.Estado == EstadoDp.Enviado && d.Radicado == carta.Radicado, "no cuenta como trabajo de una persona");
        comparendos.Should().OnlyContain(c => c.TieneDp);
        (await CorreosAsync(empresa)).Should().Be(1);
        (await CorreosAsync(empresa, TipoComunicacion.ResumenEnvioAutomaticoDp)).Should().Be(0, "no hay nada que corregir");
    }

    [Fact]
    public async Task Un_segundo_dia_no_repite_lo_que_ya_tiene_dp()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await DeVariosAsync(empresa, "REP", 2);

        await CorrerAsync(empresa);
        await CorrerAsync(empresa);
        Api.Reloj.Hoy(Hoy.AddDays(1));
        await CorrerAsync(empresa);

        (await CartasAsync(empresa)).Should().HaveCount(2, "un derecho de petición por comparendo de por vida");
        (await CorreosAsync(empresa)).Should().Be(2);
    }

    [Fact]
    public async Task Sin_un_texto_aprobado_no_sale_nada_y_el_resumen_lo_dice()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await AlertasAsync(empresa);
        await ComparendosAsync(empresa, "SINTEXTO", 3);

        await SinTextoAprobadoAsync(() => CorrerAsync(empresa));

        (await CartasAsync(empresa)).Should().BeEmpty();
        (await OmisionesAsync(empresa)).Should().BeEmpty("a cada comparendo no le falta nada");
        (await ResumenAsync(empresa)).Should().Contain("Hay 3 comparendos pendientes").And.Contain("no hay un texto aprobado");

        await CorrerAsync(empresa);
        (await CartasAsync(empresa)).Should().ContainSingle("con el texto aprobado ya salen");
    }

    [Fact]
    public async Task Solo_toca_a_la_empresa_que_lo_tiene_encendido()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        // Las dos vigilan al mismo propietario ante el mismo organismo.
        var encendida = await EmpresaListaAsync();
        var suyos = await ComparendosAsync(encendida, "MIA", 2);
        var apagada = await EmpresaListaAsync(encendido: false);
        await ComparendosAsync(apagada, "AJENA", 2);

        await CorrerAsync(null);

        (await CartasAsync(encendida)).Should().ContainSingle().Which.Total.Should().Be(2);
        (await EnviadosAsync(encendida)).Should().BeEquivalentTo(suyos.Values);
        (await CartasAsync(apagada)).Should().BeEmpty();
        (await Api.EnDbAsync(db => db.Timeline.CountAsync(t => t.TenantId == apagada && t.Tipo == TipoEventoTimeline.DpAutomaticoOmitido, Ct))).Should().Be(0);
    }

    [Fact]
    public async Task Ejecutar_ahora_del_superadmin_si_envia_los_correos()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await ComparendosAsync(empresa, "AHORA", 2);

        var respuesta = await Super.PostAsync($"{Raiz}/admin/ingesta/trabajos/EnvioAutomaticoDp/ejecutar?empresaId={empresa}", null, Ct);
        respuesta.StatusCode.Should().Be(HttpStatusCode.Accepted);

        // En las pruebas los trabajos en segundo plano están apagados: se toma la solicitud de la cola y se procesa aquí.
        SolicitudTrabajo? solicitud = null;
        await foreach (var s in Api.App.Services.GetRequiredService<ColaTrabajos>().LeerAsync(Ct))
        {
            if (s.Tipo == TipoTrabajo.EnvioAutomaticoDp && s.TenantId == empresa)
            {
                solicitud = s;
                break;
            }
        }

        solicitud!.Disparo.Should().Be(Disparo.Manual);
        await ActivatorUtilities.CreateInstance<ProcesadorTrabajos>(Api.App.Services).ProcesarAsync(solicitud, Ct);
        var carta = (await CartasAsync(empresa)).Should().ContainSingle().Subject;
        Api.Enviados.Should().ContainSingle(c => c.Asunto.Contains(carta.Radicado)).Which.DestinatarioEmail.Should().Be(Buzon);
    }

    // ───────────────────────── Tope y reloj ─────────────────────────

    [Fact]
    public async Task El_tope_diario_deja_el_resto_para_el_siguiente_dia_habil()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync(tope: 3);
        await DeVariosAsync(empresa, "TOPE", 5);

        await CorrerAsync(empresa);
        (await CartasAsync(empresa)).Should().HaveCount(3, "con tope 3 y 5 propietarios salen 3 cartas");

        await CorrerAsync(empresa);
        (await CartasAsync(empresa)).Should().HaveCount(3, "otra corrida el mismo día no pasa del tope");

        Api.Reloj.Hoy(Hoy.AddDays(1));
        await CorrerAsync(empresa);
        (await CartasAsync(empresa)).Should().HaveCount(5).And.OnlyContain(c => c.Estado == EstadoCartaDp.Enviada);
    }

    [Fact]
    public async Task El_tope_cuenta_cartas_y_no_comparendos()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync(tope: 1);
        await ComparendosAsync(empresa, "TOPECARTA", 4);

        await CorrerAsync(empresa);

        (await CartasAsync(empresa)).Should().ContainSingle().Which.Total.Should().Be(4);
    }

    [Fact]
    public async Task Cuatro_corridas_simultaneas_con_tope_3_y_10_cartas_posibles_envian_exactamente_3()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync(tope: 3);
        await DeVariosAsync(empresa, "TOPECUATRO", 10);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => CorrerAsync(empresa), Ct)));

        (await CartasAsync(empresa)).Should().HaveCount(3);
        (await CorreosAsync(empresa)).Should().Be(3);
        (await EnviadosAsync(empresa)).Should().HaveCount(3).And.OnlyHaveUniqueItems();
    }

    /// <summary>La de arriba depende de que se crucen; esta detiene a la otra corrida justo cuando ya contó y todavía no guarda.</summary>
    [Fact]
    public async Task Mientras_otra_corrida_de_la_empresa_esta_contando_esta_espera()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await ComparendosAsync(empresa, "ESPERA", 1);
        var otra = await EmpresaListaAsync();
        await ComparendosAsync(otra, "NOESPERA", 1);
        await using var conexion = new NpgsqlConnection(await Api.EnDbAsync(db => Task.FromResult(db.Database.GetConnectionString()!)));
        await conexion.OpenAsync(Ct);
        await using var tx = await conexion.BeginTransactionAsync(Ct);
        await using (var candado = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@empresa, 14606))", conexion, tx))
        {
            candado.Parameters.AddWithValue("empresa", empresa.ToString());
            await candado.ExecuteNonQueryAsync(Ct);
        }

        var corrida = Task.Run(() => CorrerAsync(empresa), Ct);
        await CorrerAsync(otra);
        (await CartasAsync(otra)).Should().ContainSingle("el candado es de cada empresa");
        await Task.WhenAny(corrida, Task.Delay(1500, Ct));
        (await CartasAsync(empresa)).Should().BeEmpty();

        await tx.RollbackAsync(Ct);
        await corrida;
        (await CartasAsync(empresa)).Should().ContainSingle();
    }

    [Fact]
    public async Task A_las_2330_y_a_las_0030_de_Colombia_son_dias_distintos_para_el_tope()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync(tope: 2);
        await DeVariosAsync(empresa, "MEDIANOCHE", 4);
        var offset = TimeSpan.FromHours(-5);

        Api.Reloj.En(new DateTimeOffset(2026, 10, 9, 23, 30, 0, offset));
        await CorrerAsync(empresa);
        (await CartasAsync(empresa)).Should().HaveCount(2);

        Api.Reloj.En(new DateTimeOffset(2026, 10, 9, 23, 59, 0, offset));
        await CorrerAsync(empresa);
        (await CartasAsync(empresa)).Should().HaveCount(2, "sigue siendo el mismo día");

        Api.Reloj.En(new DateTimeOffset(2026, 10, 10, 0, 30, 0, offset));
        await CorrerAsync(empresa);
        (await CartasAsync(empresa)).Should().HaveCount(4, "pasada la medianoche de Colombia es otro día y otro tope");
    }

    [Fact]
    public async Task Las_cartas_de_una_persona_no_consumen_el_tope_del_automatico()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync(tope: 2);
        var ids = await DeVariosAsync(empresa, "MANUAL", 5);
        var cliente = Api.Cliente(new UsuarioDePrueba(empresa, Operador));
        foreach (var id in ids.Take(2))
            await CrearAsync(cliente, [id]);
        await ProcesarAsync();

        await CorrerAsync(empresa);

        var cartas = await CartasAsync(empresa);
        cartas.Should().HaveCount(4, "2 de una persona y 2 automáticas");
        cartas.Count(c => c.EnvioAutomatico).Should().Be(2);
    }

    [Fact]
    public async Task Lo_que_queda_para_manana_son_los_comparendos_mas_recientes()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync(tope: 2);
        var ids = await DeVariosAsync(empresa, "ORDEN", 4);
        // El último es el más antiguo.
        for (var i = 0; i < ids.Length; i++)
        {
            var (id, creado) = (ids[i], Api.Reloj.Ahora.AddDays(-10 - i));
            await Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.CreadoEn, creado), Ct));
        }

        await CorrerAsync(empresa);

        (await EnviadosAsync(empresa)).Should().BeEquivalentTo([ids[3], ids[2]], "salen los más antiguos");
    }

    // ───────────────────────── Duplicados y contención ─────────────────────────

    [Fact]
    public async Task Un_comparendo_bloqueado_por_otra_conexion_se_salta_sin_esperar_y_su_carta_sale_despues_completa()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        var ids = await ComparendosAsync(empresa, "BLOQUEO", 2);
        var cadena = await Api.EnDbAsync(db => Task.FromResult(db.Database.GetConnectionString()!));
        await using (var conexion = new NpgsqlConnection(cadena))
        {
            await conexion.OpenAsync(Ct);
            await using var tx = await conexion.BeginTransactionAsync(Ct);
            await using (var bloqueo = new NpgsqlCommand("SELECT 1 FROM comparendos.comparendo WHERE id = @id FOR UPDATE", conexion, tx))
            {
                bloqueo.Parameters.AddWithValue("id", ids["BLOQUEO1"]);
                await bloqueo.ExecuteScalarAsync(Ct);
            }

            var reloj = Stopwatch.StartNew();
            await CorrerAsync(empresa);
            reloj.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(20), "no espera al candado ajeno");

            (await CartasAsync(empresa)).Should().BeEmpty("no sale una carta a la que le falte uno de sus comparendos");
            (await CorreosAsync(empresa)).Should().Be(0);
            (await OmisionesAsync(empresa)).Should().BeEmpty("no es un error");
            await tx.RollbackAsync(Ct);
        }

        await CorrerAsync(empresa);
        (await CartasAsync(empresa)).Should().ContainSingle().Which.Total.Should().Be(2);
    }

    [Fact]
    public async Task Si_una_persona_lo_envia_mientras_el_trabajo_arma_la_suya_queda_solo_la_de_la_persona()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        var id = (await ComparendosAsync(empresa, "PERSONA", 1)).Values.Single();
        Api.AlLeerMarca = async () => await CrearAsync(Api.Cliente(new UsuarioDePrueba(empresa, Operador)), [id]);

        await CorrerAsync(empresa);
        await ProcesarAsync();

        var carta = (await CartasAsync(empresa)).Should().ContainSingle().Subject;
        carta.EnvioAutomatico.Should().BeFalse("la del trabajo se descartó entera");
        (await CorreosAsync(empresa)).Should().Be(1);
        (await OmisionesAsync(empresa)).Should().BeEmpty("no es un error ni una omisión");
    }

    [Fact]
    public async Task Si_algo_cambia_despues_de_armar_las_cartas_esa_espera_a_la_siguiente_corrida()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        var ids = await DeVariosAsync(empresa, "CAMBIO", 2);
        // El segundo propietario tiene dos comparendos y le pagan uno mientras sale la carta del primero.
        var otro = await OtroDelMismoDuenoAsync(ids[1]);
        Api.AlArmarTodas = _ => MarcarAsync(otro, pagado: true);

        await CorrerAsync(empresa);
        (await EnviadosAsync(empresa)).Should().Equal(ids[0]);

        await CorrerAsync(empresa);
        (await EnviadosAsync(empresa)).Should().BeEquivalentTo([ids[0], ids[1]], "el pagado no va en ninguna");
        (await OmisionesAsync(empresa)).Should().BeEmpty();
    }

    [Fact]
    public async Task Un_envio_del_trabajo_deja_exactamente_los_mismos_archivos_que_uno_de_una_persona()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        var ids = await DeVariosAsync(empresa, "ARCH", 2);
        Task<int> ArchivosAsync() => Api.EnDbAsync(db => db.Archivos.CountAsync(a => a.TenantId == empresa, Ct));

        var antes = await ArchivosAsync();
        await CrearAsync(Api.Cliente(new UsuarioDePrueba(empresa, Operador)), [ids[0]]);
        await ProcesarAsync();
        var suyos = await ArchivosAsync() - antes;
        suyos.Should().BeGreaterThan(0);

        antes = await ArchivosAsync();
        await CorrerAsync(empresa);

        (await CartasAsync(empresa)).Should().HaveCount(2);
        (await ArchivosAsync() - antes).Should().Be(suyos);
    }

    /// <remarks>No garantiza que el cruce ocurra en alguna vuelta: prueba el resultado. Los cruces concretos están en las dos pruebas de arriba.</remarks>
    [Fact]
    public async Task Una_persona_y_el_trabajo_sobre_el_mismo_comparendo_dejan_un_solo_dp_y_la_persona_nunca_ve_un_5xx()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync(tope: 500);
        var cliente = Api.Cliente(new UsuarioDePrueba(empresa, Operador));
        var ids = await DeVariosAsync(empresa, "CARRERA", 9);
        foreach (var id in ids)
        {
            var salida = new TaskCompletionSource();
            var manual = Task.Run(async () =>
            {
                await salida.Task;
                return await EnviarAsync(cliente, [id]);
            }, Ct);
            var trabajo = Task.Run(async () =>
            {
                await salida.Task;
                await CorrerAsync(empresa);
            }, Ct);
            salida.SetResult();
            await Task.WhenAll(manual, trabajo);

            var respuesta = await manual;
            respuesta.StatusCode.Should().BeOneOf([HttpStatusCode.Accepted, HttpStatusCode.Conflict, HttpStatusCode.UnprocessableEntity], await respuesta.Content.ReadAsStringAsync(Ct));
            (await Api.EnDbAsync(db => db.DerechosPeticion.CountAsync(d => d.ComparendoId == id, Ct))).Should().Be(1);
        }

        (await OmisionesAsync(empresa)).Should().BeEmpty("ningún error inesperado en el trabajo");
    }

    // ───────────────────────── Quién entra y quién no ─────────────────────────

    [Fact]
    public async Task Pagados_inactivos_sin_argumentos_y_fotomultas_con_el_50_por_ciento_no_se_envian_ni_se_anotan()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        // Una persona sí puede enviarla (solo se le avisa); sola no sale mientras se pueda pasar al conductor con el descuento.
        var ids = await IngresarAsync(Api, empresa, Viejo("PAGADO"), Viejo("INACTIVO"), Viejo("CONTROL"), Item("FOTOMULTA", fotomulta: true), Item("SINARGUMENTOS", fotomulta: false));
        await Api.EnDbAsync(async db =>
        {
            (await db.Comparendos.SingleAsync(c => c.Id == ids["PAGADO"])).Pagado = true;
            var inactivo = await db.Comparendos.SingleAsync(c => c.Id == ids["INACTIVO"]);
            (inactivo.Activo, inactivo.MotivoInactivacion) = (false, MotivoInactivacion.InactivadoOperador);
            return await db.SaveChangesAsync();
        });

        await CorrerAsync(empresa);

        (await EnviadosAsync(empresa)).Should().Equal(ids["CONTROL"]);
        (await OmisionesAsync(empresa)).Should().BeEmpty("no hay nada que corregir");

        // Vencido el descuento del 50 %, sale.
        Api.Reloj.Hoy(new DateOnly(2026, 11, 18));
        await CorrerAsync(empresa);
        (await EnviadosAsync(empresa)).Should().BeEquivalentTo([ids["CONTROL"], ids["FOTOMULTA"]]);
    }

    [Fact]
    public async Task Sin_representante_o_sin_su_firma_se_omite_con_el_motivo_una_sola_vez_aunque_la_empresa_no_lo_exija()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var sinFirma = await EmpresaListaAsync(conFirma: false);
        await ComparendosAsync(sinFirma, "SINFIRMA", 2);
        var sinRl = await EmpresaListaAsync(conRepresentante: false, exigeRepresentante: false);
        await ComparendosAsync(sinRl, "SINRL", 2);

        foreach (var empresa in new[] { sinFirma, sinRl, sinFirma, sinRl })
            await CorrerAsync(empresa);

        (await CartasAsync(sinFirma)).Should().BeEmpty();
        (await CartasAsync(sinRl)).Should().BeEmpty();
        (await OmisionesAsync(sinFirma)).Should().HaveCount(2, "una por comparendo: el mismo motivo no se repite cada día").And.OnlyContain(o => o.Descripcion.Contains("no tiene su firma cargada") && o.Datos.Contains("SIN_FIRMA_REPRESENTANTE"));
        (await OmisionesAsync(sinRl)).Should().HaveCount(2).And.OnlyContain(o => o.Descripcion.Contains("no hay un representante legal activo") && o.Datos.Contains("SIN_REPRESENTANTE_LEGAL"));
    }

    [Fact]
    public async Task Sin_el_nombre_del_propietario_o_de_un_propietario_ajeno_se_omite_y_el_resumen_dice_por_que()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await AlertasAsync(empresa);
        var ids = await DeVariosAsync(empresa, "DUENO", 3);
        await Api.EnDbAsync(async db =>
        {
            var sinNombre = await db.Comparendos.SingleAsync(c => c.Id == ids[0], Ct);
            sinNombre.NombreInfractor = null;
            await db.IdentificacionesMonitoreadas.Where(n => n.TenantId == empresa && n.NumeroBase == sinNombre.NumeroDocumentoInfractor).ExecuteUpdateAsync(u => u.SetProperty(n => n.NombreTitular, (string?)null), Ct);
            (await db.Comparendos.SingleAsync(c => c.Id == ids[1], Ct)).NumeroDocumentoInfractor = "811000222";
            return await db.SaveChangesAsync(Ct);
        });

        await CorrerAsync(empresa);

        (await EnviadosAsync(empresa)).Should().Equal([ids[2]], "los otros dos no frenan al que sí puede salir");
        var omisiones = (await OmisionesAsync(empresa)).ToDictionary(o => o.Comparendo);
        omisiones.Keys.Should().BeEquivalentTo([ids[0], ids[1]]);
        omisiones[ids[0]].Datos.Should().Contain("SIN_NOMBRE_PROPIETARIO");
        omisiones[ids[1]].Datos.Should().Contain("PROPIETARIO_AJENO");
        (await ResumenAsync(empresa)).Should().Contain("no pudo enviar 2 comparendos:").And.Contain("DUENO-1").And.Contain("DUENO-2").And.NotContain("DUENO-3");
    }

    [Fact]
    public async Task Un_organismo_que_no_admite_dp_por_correo_no_se_toca_y_el_resumen_avisa_una_sola_vez_al_dia()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync(admiteOrganismo: false);
        await AlertasAsync(empresa);
        await ComparendosAsync(empresa, "NOADMITE", 2);

        await CorrerAsync(empresa);
        await CorrerAsync(empresa);

        (await CartasAsync(empresa)).Should().BeEmpty();
        (await OmisionesAsync(empresa)).Should().BeEmpty("no se recorren uno por uno: se cuentan por organismo en el resumen");
        (await CorreosAsync(empresa, TipoComunicacion.ResumenEnvioAutomaticoDp)).Should().Be(1, "una sola alerta por empresa y día aunque el trabajo corra dos veces");
        Api.Enviados.Should().Contain(c => c.DestinatarioEmail == "alertas@gestora.test");
        (await ResumenAsync(empresa)).Should().Contain("<b>2</b> en ").And.Contain("marca el organismo").And.Contain("como que admite derechos de petición por correo");

        Api.Reloj.Hoy(Hoy.AddDays(1));
        await CorrerAsync(empresa);
        (await CorreosAsync(empresa, TipoComunicacion.ResumenEnvioAutomaticoDp)).Should().Be(2, "un aviso por día mientras siga igual");
    }

    [Theory]
    [InlineData(true, "como que admite derechos de petición por correo.")]
    [InlineData(false, "como que admite derechos de petición por correo y carga su correo de radicación.")]
    public async Task Al_organismo_sin_marcar_que_tampoco_tiene_correo_le_falta_todo_de_una_vez(bool conCorreo, string falta)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync(admiteOrganismo: false);
        await AlertasAsync(empresa);
        await ComparendosAsync(empresa, "LEFALTA", 1);
        if (!conCorreo)
        {
            await Api.EnDbAsync(db => db.OrganismosTransito.ExecuteUpdateAsync(u => u.SetProperty(o => o.CorreosRadicacion, new List<string>()), Ct));
            await CanalAsync(CanalRadicacionDp.Correo);
        }

        await CorrerAsync(empresa);

        (await ResumenAsync(empresa)).Should().Contain("Hay 1 comparendo pendiente que").And.Contain("para que salga, marca el organismo").And.Contain(falta).And.NotContain("(s)");
    }

    [Theory]
    [InlineData(CanalRadicacionDp.Portal, "radícala en el portal del organismo")]
    [InlineData(CanalRadicacionDp.Presencial, "radícala ante el organismo")]
    public async Task Un_organismo_que_no_recibe_por_correo_no_se_le_escribe_aunque_este_marcado_y_el_resumen_lo_dice(CanalRadicacionDp canal, string salida)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await AlertasAsync(empresa);
        await ComparendosAsync(empresa, canal == CanalRadicacionDp.Portal ? "PORTAL" : "PRESENCIAL", 2);
        await CanalAsync(canal);

        await CorrerAsync(empresa);

        (await CartasAsync(empresa)).Should().BeEmpty();
        (await ResumenAsync(empresa)).Should().Contain("<b>2</b> en ").And.Contain(salida).And.NotContain("marca el organismo");
    }

    [Fact]
    public async Task Sin_modulo_de_dp_o_con_el_producto_deshabilitado_no_se_envia()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var sinModulo = await EmpresaListaAsync();
        await ComparendosAsync(sinModulo, "SINMOD", 1);
        await Api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(e => e.TenantId == sinModulo).ExecuteUpdateAsync(u => u.SetProperty(e => e.HasRightPetitionModule, false), Ct));
        var sinProducto = await EmpresaListaAsync();
        await ComparendosAsync(sinProducto, "SINPROD", 1);
        Api.Productos.Apagadas[sinProducto] = true;

        await CorrerAsync(sinModulo);
        await CorrerAsync(sinProducto);

        (await CartasAsync(sinModulo)).Should().BeEmpty("el automático está encendido pero el módulo de DP está apagado");
        (await CartasAsync(sinProducto)).Should().BeEmpty("el producto Comparendos está deshabilitado para la empresa");
    }

    // ───────────────────────── Errores ─────────────────────────

    [Fact]
    public async Task El_ultimo_resultado_del_trabajo_se_ve_y_una_empresa_saltada_por_producto_no_pasa_en_silencio()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var sana = await EmpresaListaAsync();
        await ComparendosAsync(sana, "RESSANA", 1);
        var sinProducto = await EmpresaListaAsync();
        await ComparendosAsync(sinProducto, "RESSINPROD", 1);

        await CorrerAsync(sana);
        (await UltimoResultadoAsync()).Should().Be(ResultadoCiclo.Exitoso);

        Api.Productos.Apagadas[sinProducto] = true;
        await CorrerAsync(sinProducto);
        (await UltimoResultadoAsync()).Should().Be(ResultadoCiclo.Fallido, "la única empresa pedida se saltó: se ve en la pantalla de Trabajos, no en silencio");
        (await CartasAsync(sinProducto)).Should().BeEmpty();

        // Si Identidad "no responde" de verdad (gRPC no disponible) pasa lo mismo: ProductosHabilitadosIdentidad devuelve false.
        Api.Productos.Apagadas.Clear();
        await CorrerAsync(sinProducto);
        (await UltimoResultadoAsync()).Should().Be(ResultadoCiclo.Exitoso);
        (await CartasAsync(sinProducto)).Should().ContainSingle();
    }

    [Fact]
    public async Task Una_empresa_que_falla_no_frena_a_las_demas()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var rota = await EmpresaListaAsync();
        await ComparendosAsync(rota, "ROTA", 1);
        var sana = await EmpresaListaAsync();
        await ComparendosAsync(sana, "SANA", 1);
        Api.Productos.Fallan[rota] = true;

        await CorrerAsync(null);

        (await CartasAsync(rota)).Should().BeEmpty();
        (await CartasAsync(sana)).Should().ContainSingle("la otra empresa se procesó igual");
    }

    [Fact]
    public async Task Un_timeout_de_una_empresa_no_tumba_a_las_demas_pero_una_cancelacion_real_si_se_propaga()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var lenta = await EmpresaListaAsync();
        await ComparendosAsync(lenta, "LENTA", 1);
        var normal = await EmpresaListaAsync();
        await ComparendosAsync(normal, "NORMAL", 1);
        Api.Productos.Expiran[lenta] = true;

        await CorrerAsync(null);

        (await CartasAsync(lenta)).Should().BeEmpty();
        (await CartasAsync(normal)).Should().ContainSingle("el timeout de otra empresa (TaskCanceledException sin cancelación) no la frena");

        using var cancelada = new CancellationTokenSource();
        await cancelada.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CorrerConAsync(normal, cancelada.Token));
    }

    [Fact]
    public async Task Un_error_antes_de_crear_la_carta_se_anota_sin_el_detalle_tecnico_y_cinco_seguidos_la_cortan()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await AlertasAsync(empresa);
        await DeVariosAsync(empresa, "RADICADO", EnvioAutomaticoDp.MaxErroresConsecutivos + 2);
        // Cartas de otra empresa ya tienen los radicados que les tocarían: chocar con ellos es un error, no un «ya tiene derecho de petición».
        var momento = new DateTimeOffset(2026, 10, 9, 10, 15, 7, 123, TimeSpan.FromHours(-5));
        Api.Reloj.En(momento);
        await Api.EnDbAsync(async db =>
        {
            for (var i = 0; i < EnvioAutomaticoDp.MaxErroresConsecutivos; i++)
            {
                db.CartasDp.Add(new CartaDp
                {
                    Id = Guid.CreateVersion7(), TenantId = Guid.NewGuid(), Radicado = ServicioDp.FormatoRadicado("DP", momento.AddMilliseconds(i)), PropietarioDocumento = NitGestora, OrganismoTransitoId = Organismo, Total = 1,
                    Estado = EstadoCartaDp.Enviada, CreadoEn = momento.ToUniversalTime(),
                });
            }

            return await db.SaveChangesAsync(Ct);
        });

        await CorrerAsync(empresa);

        (await CartasAsync(empresa)).Should().BeEmpty("se detuvo antes de llegar a los que sí podían salir");
        (await OmisionesAsync(empresa)).Should().HaveCount(EnvioAutomaticoDp.MaxErroresConsecutivos)
            .And.OnlyContain(o => o.Datos.Contains("ERROR_ENVIO") && o.Descripcion.Contains("el equipo técnico lo revisará") && !o.Descripcion.Contains("23505"));
        (await ResumenAsync(empresa)).Should().Contain("se detuvo por errores repetidos");
        (await UltimoResultadoAsync()).Should().Be(ResultadoCiclo.Fallido);

        await CorrerAsync(empresa);
        (await CartasAsync(empresa)).Should().HaveCount(EnvioAutomaticoDp.MaxErroresConsecutivos + 2, "pasado el problema, salen todas");
    }

    [Fact]
    public async Task Cinco_cartas_seguidas_que_no_salen_cortan_la_corrida_y_el_resumen_lo_dice()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await AlertasAsync(empresa);
        await DeVariosAsync(empresa, "SISTEMICO", 9);
        // El plazo vencido de otro servicio llega como una cancelación que nadie pidió.
        Api.AlArmarTodas = _ => throw new TaskCanceledException("El servicio de archivos no responde (prueba).");

        await CorrerAsync(empresa);

        var cartas = await CartasAsync(empresa);
        cartas.Should().HaveCount(EnvioAutomaticoDp.MaxErroresConsecutivos, "se corta al llegar al límite, no se intentan las 9").And.OnlyContain(c => c.Estado == EstadoCartaDp.EnvioFallido);
        (await CorreosAsync(empresa)).Should().Be(0);
        (await CorreosAsync(empresa, TipoComunicacion.ResumenEnvioAutomaticoDp)).Should().Be(1);
        (await ResumenAsync(empresa)).Should().Contain("se detuvo por errores repetidos").And.Contain("5 cartas no salieron. Revísalas").And.Contain(cartas[0].Radicado).And.NotContain("servicio de archivos no responde");
        (await UltimoResultadoAsync()).Should().Be(ResultadoCiclo.Fallido);

        // Si sigue caído, la siguiente prueba con esas cinco y con las cuatro que faltaban: tampoco salen.
        await CorrerAsync(empresa);
        (await CartasAsync(empresa)).Should().HaveCount(9).And.OnlyContain(c => c.Estado == EstadoCartaDp.EnvioFallido);
    }

    [Theory]
    [InlineData(false)] // al armar el PDF
    [InlineData(true)] // antes de volver a ponerla en cola: el intento se deshace entero
    public async Task Las_que_fallan_siempre_no_detienen_a_las_nuevas_ni_tapan_a_las_demas_que_se_reintentan(bool alReintentar)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await AlertasAsync(empresa);
        var ids = await DeVariosAsync(empresa, alReintentar ? "SIEMPREB" : "SIEMPREA", EnvioAutomaticoDp.MaxErroresConsecutivos + 2);
        await MarcarAsync(ids[^1], pagado: true);
        Api.AlArmarTodas = _ => throw new InvalidOperationException("Falla de prueba.");
        await CorrerAsync(empresa);
        Api.Reloj.Hoy(Hoy.AddDays(1));
        await CorrerAsync(empresa);
        var fallidas = await CartasAsync(empresa);
        fallidas.Should().HaveCount(EnvioAutomaticoDp.MaxErroresConsecutivos + 1).And.OnlyContain(c => c.Estado == EstadoCartaDp.EnvioFallido);

        // Desde aquí solo fallan las cinco primeras, por algo suyo; y hay una nueva.
        var malas = fallidas.Take(EnvioAutomaticoDp.MaxErroresConsecutivos).Select(c => c.Radicado).ToHashSet();
        Api.AlArmarTodas = s => !alReintentar && malas.Contains(s.Radicado) ? throw new InvalidOperationException("Falla de prueba.") : Task.CompletedTask;
        await using var _ = alReintentar ? await SinPoderReintentarAsync(malas) : null;
        await MarcarAsync(ids[^1], pagado: false);
        Api.Reloj.Hoy(Hoy.AddDays(2));
        await CorrerAsync(empresa);
        (await EnviadosAsync(empresa)).Should().Equal([ids[^1]], "la nueva no espera a las otras, y los reintentos paran a las cinco seguidas");
        (await ResumenAsync(empresa)).Should().ContainAll(malas).And.NotContain("Falla de prueba", "el detalle técnico no es para la empresa");

        Api.Reloj.Hoy(Hoy.AddDays(3));
        await CorrerAsync(empresa);
        (await EnviadosAsync(empresa)).Should().BeEquivalentTo([ids[^2], ids[^1]], "la sexta también tuvo su turno");
        (await CartasAsync(empresa)).Count(c => malas.Contains(c.Radicado) && c.Estado == EstadoCartaDp.EnvioFallido).Should().Be(malas.Count);
    }

    /// <summary>La base rechaza volver a poner en cola esas cartas, hasta que se suelte lo que devuelve.</summary>
    private async Task<IAsyncDisposable> SinPoderReintentarAsync(IEnumerable<string> radicados)
    {
        const string Quitar = "DROP TRIGGER IF EXISTS prueba_no_reintenta ON comparendos.carta_dp; DROP FUNCTION IF EXISTS comparendos.prueba_no_reintenta();";
        // Los radicados los genera FLIT: no hay texto de nadie en esta consulta.
        var lista = string.Join(",", radicados.Select(r => $"'{r}'"));
        await SqlAsync($"""
            {Quitar}
            CREATE FUNCTION comparendos.prueba_no_reintenta() RETURNS trigger LANGUAGE plpgsql AS $f$ BEGIN RAISE EXCEPTION 'Falla de prueba.'; END $f$;
            CREATE TRIGGER prueba_no_reintenta BEFORE UPDATE ON comparendos.carta_dp FOR EACH ROW WHEN (NEW.estado = 'EnPreparacion' AND NEW.radicado IN ({lista})) EXECUTE FUNCTION comparendos.prueba_no_reintenta();
            """);
        return new AlSoltar(() => SqlAsync(Quitar));
    }

    private Task<int> SqlAsync(string sql) => Api.EnDbAsync(db => db.Database.ExecuteSqlRawAsync(sql, Ct));

    private sealed class AlSoltar(Func<Task> algo) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await algo();
    }

    [Fact]
    public async Task Una_carta_que_sale_reinicia_el_contador_de_errores_seguidos()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await DeVariosAsync(empresa, "INTERCALADO", 9);
        var llamadas = 0;
        // 4 fallos y 1 éxito, una y otra vez: nunca hay 5 seguidos.
        Api.AlArmarTodas = _ => Interlocked.Increment(ref llamadas) % 5 == 0 ? Task.CompletedTask : throw new InvalidOperationException("Falla intermitente (prueba).");

        await CorrerAsync(empresa);

        llamadas.Should().Be(9, "no se cortó");
        (await CartasAsync(empresa)).Count(c => c.Estado == EstadoCartaDp.Enviada).Should().Be(1);
    }

    [Fact]
    public async Task Una_carta_que_falla_no_frena_a_las_demas_y_la_siguiente_corrida_la_envia_con_su_radicado()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync(tope: 3);
        await AlertasAsync(empresa);
        await DeVariosAsync(empresa, "FALLA", 4);
        var llamadas = 0;
        Api.AlArmarTodas = _ => Interlocked.Increment(ref llamadas) == 1 ? throw new InvalidOperationException("Falla de prueba al generar el documento.") : Task.CompletedTask;

        await CorrerAsync(empresa);

        var cartas = await CartasAsync(empresa);
        cartas.Should().HaveCount(3);
        var fallida = cartas.Should().ContainSingle(c => c.Estado == EstadoCartaDp.EnvioFallido).Subject;
        (await ResumenAsync(empresa)).Should().Contain("1 carta no salió. Revísala").And.Contain(fallida.Radicado).And.NotContain("Falla de prueba", "al usuario no se le muestra el detalle técnico");

        // Al día siguiente sale la que quedó, que cuenta en el tope de ese día; la nueva espera al otro.
        await Super.PutAsJsonAsync($"{Raiz}/admin/empresas/{empresa}/envio-automatico-dp", new { activo = true, topeDiario = 1 }, Ct);
        Api.Reloj.Hoy(Hoy.AddDays(1));
        await CorrerAsync(empresa);
        (await CartasAsync(empresa)).Should().HaveCount(3).And.OnlyContain(c => c.Estado == EstadoCartaDp.Enviada);
        Api.Reloj.Hoy(Hoy.AddDays(2));
        await CorrerAsync(empresa);
        var despues = await CartasAsync(empresa);
        despues.Should().HaveCount(4).And.OnlyContain(c => c.Estado == EstadoCartaDp.Enviada);
        despues.Single(c => c.Id == fallida.Id).Radicado.Should().Be(fallida.Radicado);
        (await CorreosAsync(empresa)).Should().Be(4);
    }

    [Theory]
    [InlineData("PORTAL", "El organismo ya no recibe cartas automáticas")]
    [InlineData("PAGADO", "marcado como pagado")]
    public async Task La_que_fallo_y_ya_no_se_puede_enviar_igual_va_en_el_resumen_y_no_se_toca(string caso, string motivo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        var id = (await ComparendosAsync(empresa, $"YANO{caso}", 1)).Values.Single();
        Api.AlArmarTodas = _ => throw new InvalidOperationException("Falla de prueba.");
        await CorrerAsync(empresa);
        Api.AlArmarTodas = null;
        await AlertasAsync(empresa);
        if (caso == "PORTAL")
            await CanalAsync(CanalRadicacionDp.Portal);
        else
            await MarcarAsync(id, pagado: true);

        await CorrerAsync(empresa);

        var carta = (await CartasAsync(empresa)).Should().ContainSingle().Subject;
        carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido, "la revisa una persona, que puede radicarla o descartarla");
        (await ResumenAsync(empresa)).Should().Contain(carta.Radicado).And.Contain(motivo);
    }

    [Fact]
    public async Task No_se_reintenta_sola_la_que_alcanzo_a_tener_correo_ni_la_de_una_persona()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        var ids = await DeVariosAsync(empresa, "NOREINTENTA", 2);
        // La de la persona falla al armarse; la automática, al entregarse: esa pudo llegar a alguien.
        await CrearAsync(Api.Cliente(new UsuarioDePrueba(empresa, Operador)), [ids[0]]);
        Api.AlArmarTodas = _ => throw new InvalidOperationException("Falla de prueba.");
        await ProcesarAsync();
        Api.AlArmarTodas = null;
        Api.Fallan[Buzon] = "ERROR";
        await CorrerAsync(empresa);
        Api.Fallan.Clear();
        (await CartasAsync(empresa)).Should().HaveCount(2).And.OnlyContain(c => c.Estado == EstadoCartaDp.EnvioFallido);

        await CorrerAsync(empresa);

        (await CartasAsync(empresa)).Should().HaveCount(2).And.OnlyContain(c => c.Estado == EstadoCartaDp.EnvioFallido);
        (await CorreosAsync(empresa)).Should().Be(1);
    }

    [Theory]
    [InlineData("su correo rebotó después de la corrida", "el buzón no existe")]
    [InlineData("volvería a fallar", "Los anexos pesan demasiado. Descarta esta carta y ármala de nuevo")]
    public async Task La_que_fallo_despues_de_la_corrida_va_en_el_resumen_del_dia_siguiente_sin_reintentarse(string caso, string motivo)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await AlertasAsync(empresa);
        await DeVariosAsync(empresa, $"DESPUES{motivo.Length}", 1);
        var rebota = caso.StartsWith("su correo", StringComparison.Ordinal);
        Api.AlArmarTodas = _ => rebota ? Task.CompletedTask : throw new InvalidOperationException("Falla de prueba.");
        await CorrerAsync(empresa);
        Api.AlArmarTodas = null;
        var id = (await CartasAsync(empresa)).Single().Id;
        if (rebota)
            await RebotarAsync(empresa, id, motivo);
        else
            await Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.MotivoFallo, motivo), Ct));
        var (carta, correos) = ((await CartasAsync(empresa)).Single(), await CorreosAsync(empresa));
        carta.Estado.Should().Be(EstadoCartaDp.EnvioFallido);

        Api.Reloj.Hoy(Hoy.AddDays(1));
        await CorrerAsync(empresa);

        (await ResumenAsync(empresa)).Should().Contain(carta.Radicado).And.Contain($"{carta.MotivoFallo}.").And.Contain(motivo);
        (await CartasAsync(empresa)).Should().ContainSingle().Which.Should().BeEquivalentTo(carta, "la decide una persona");
        (await CorreosAsync(empresa)).Should().Be(correos);
    }

    private async Task RebotarAsync(Guid empresa, Guid carta, string motivo)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(Ct);
            (await scope.ServiceProvider.GetRequiredService<IRespuestasCarta>().MarcarReboteAsync(empresa, carta, null, Buzon, motivo, Api.Reloj.Ahora.AddMinutes(5), Ct)).Should().BeTrue();
            await db.SaveChangesAsync(Ct);
            await tx.CommitAsync(Ct);
        });
    }

    [Theory]
    [InlineData("INTERRUPTOR")]
    [InlineData("MODULO")]
    [InlineData("TOPE")]
    public async Task Apagarlo_o_bajar_el_tope_a_mitad_de_la_corrida_la_corta(string que)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await DeVariosAsync(empresa, $"CORTE{que}", 4);
        Api.AlArmarTodas = _ => Api.EnDbAsync(async db =>
        {
            var config = await db.ConfiguracionesEmpresa.SingleAsync(e => e.TenantId == empresa, Ct);
            (config.DpAutomaticoActivo, config.HasRightPetitionModule, config.DpAutomaticoTopeDiario) = (que != "INTERRUPTOR", que != "MODULO", (short)(que == "TOPE" ? 1 : 50));
            return await db.SaveChangesAsync(Ct);
        });

        await CorrerAsync(empresa);

        (await CartasAsync(empresa)).Should().ContainSingle("la que ya estaba en curso termina; el resto no sale").Which.Estado.Should().Be(EstadoCartaDp.Enviada);
        (await OmisionesAsync(empresa)).Should().BeEmpty();
    }

    [Fact]
    public async Task Las_fallidas_que_no_caben_en_el_tope_van_en_el_resumen()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await AlertasAsync(empresa);
        await DeVariosAsync(empresa, "NOCABEN", 2);
        Api.AlArmarTodas = _ => throw new InvalidOperationException("Falla de prueba.");
        await CorrerAsync(empresa);
        Api.AlArmarTodas = null;
        await Super.PutAsJsonAsync($"{Raiz}/admin/empresas/{empresa}/envio-automatico-dp", new { activo = true, topeDiario = 1 }, Ct);
        Api.Reloj.Hoy(Hoy.AddDays(1));

        await CorrerAsync(empresa);

        var espera = (await CartasAsync(empresa)).Should().ContainSingle(c => c.Estado == EstadoCartaDp.EnvioFallido).Subject;
        (await ResumenAsync(empresa)).Should().Contain("1 carta no salió. Revísala").And.Contain(espera.Radicado).And.Contain("se llegó al tope de hoy");
    }

    [Fact]
    public async Task Apagarlo_mientras_reintenta_detiene_los_demas_reintentos()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await DeVariosAsync(empresa, "APAGAREINT", 2);
        Api.AlArmarTodas = _ => throw new InvalidOperationException("Falla de prueba.");
        await CorrerAsync(empresa);
        Api.AlArmarTodas = _ => Api.EnDbAsync(db => db.ConfiguracionesEmpresa.Where(e => e.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(e => e.DpAutomaticoActivo, false), Ct));
        Api.Reloj.Hoy(Hoy.AddDays(1));

        await CorrerAsync(empresa);

        (await CartasAsync(empresa)).Select(c => c.Estado).Should().BeEquivalentTo([EstadoCartaDp.Enviada, EstadoCartaDp.EnvioFallido]);
    }

    // ───────────────────────── Resumen y rescate ─────────────────────────

    [Fact]
    public async Task HU14621_El_resumen_sale_con_el_marco_y_la_cabecera_de_la_empresa()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        // Sin firma → omisión → resumen, con marco FLIT y, después, con el conjunto Renting de la empresa.
        var empresa = await EmpresaListaAsync(conFirma: false);
        await AlertasAsync(empresa);
        await ComparendosAsync(empresa, "MARCO", 1);

        await CorrerAsync(empresa);
        (await ResumenAsync(empresa)).Should().Contain("flit-banner-correo.png");

        // El conjunto sigue al canal que Trámites tiene para la empresa (HU #13882): «API Renting cliente» en Renting ⇒ conjunto Renting.
        Api.Empresas.Agregar(empresa, "Renting Colombia S.A.S", CanalDeTramites.NitRenting, CanalCorreo.EmpresaApi);
        Api.App.Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>().Remove(CanalDeTramites.ClaveCache);
        Api.Reloj.Hoy(Hoy.AddDays(1));
        await CorrerAsync(empresa);
        var renting = await ResumenAsync(empresa);
        renting.Should().Contain("renting-cabecera-dp.jpg").And.NotContain("renting-cabecera.jpg").And.NotContain("flit-banner-correo.png").And.Contain("Derechos de petición");
        renting.ToLowerInvariant().Should().NotContain("flit");
    }

    [Fact]
    public async Task El_resumen_usa_a_quienes_gestionan_representantes_si_no_hay_correos_de_alerta_y_no_envia_si_no_hay_nadie()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var conGestores = await EmpresaListaAsync(conFirma: false);
        await ComparendosAsync(conGestores, "GEST", 1);
        Api.Usuarios.PorEmpresa[conGestores] = [new UsuarioConPermiso("gestor@gestora.test", "Gestor de representantes")];
        var sinNadie = await EmpresaListaAsync(conFirma: false);
        await ComparendosAsync(sinNadie, "NADIE", 1);

        await CorrerAsync(conGestores);
        await CorrerAsync(sinNadie);

        (await Api.EnDbAsync(db => db.Comunicaciones.Where(c => c.TenantId == conGestores && c.Tipo == TipoComunicacion.ResumenEnvioAutomaticoDp).Select(c => c.Destinatarios).ToListAsync(Ct)))
            .Should().ContainSingle().Which.Should().Contain("gestor@gestora.test");
        (await CorreosAsync(sinNadie, TipoComunicacion.ResumenEnvioAutomaticoDp)).Should().Be(0, "sin destinatarios no se envía nada");
    }

    [Fact]
    public async Task Una_carta_colgada_se_marca_a_las_dos_horas_no_antes_ni_si_es_de_una_persona_o_aun_no_tiene_correo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync();
        await AlertasAsync(empresa);
        await OtroDelMismoDuenoAsync((await DeVariosAsync(empresa, "COLGADA", 4))[3]);
        await CorrerAsync(empresa);
        var cartas = await CartasAsync(empresa);
        cartas.Should().HaveCount(4);
        var deDos = cartas.Single(c => c.Total == 2);
        var una = cartas.Where(c => c.Total == 1).ToList();
        var ahora = Api.Reloj.Ahora;
        async Task ColgarAsync(CartaDp carta, int horas, bool automatica = true, EstadoCartaDp estado = EstadoCartaDp.Enviando)
        {
            await Api.EnDbAsync(db => db.CartasDp.Where(c => c.Id == carta.Id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Estado, estado).SetProperty(c => c.CreadoEn, ahora.AddHours(-horas)).SetProperty(c => c.EnvioAutomatico, automatica)
                .SetProperty(c => c.TomadaEn, ahora), Ct));
            await Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.CartaId == carta.Id).ExecuteUpdateAsync(u => u.SetProperty(d => d.Estado, EstadoDp.Enviando).SetProperty(d => d.CreadoEn, ahora.AddHours(-horas)).SetProperty(d => d.EnvioAutomatico, automatica), Ct));
        }

        await ColgarAsync(deDos, 3);
        await ColgarAsync(una[0], 1);
        await ColgarAsync(una[1], 3, automatica: false);
        await ColgarAsync(una[2], 3, estado: EstadoCartaDp.EnPreparacion);
        var correos = await CorreosAsync(empresa);

        await CorrerAsync(empresa);
        await CorrerAsync(empresa);

        var suyos = (await LeerAsync(deDos.Id)).Dps.Select(d => (Guid?)d.Id);
        (await Api.EnDbAsync(db => db.Timeline.Where(t => t.TenantId == empresa && t.Tipo == TipoEventoTimeline.DpEnviandoSinReaccion).Select(t => t.RelacionadoId).ToListAsync(Ct)))
            .Should().BeEquivalentTo(suyos, "una vez por cada comparendo de la carta colgada");
        (await LeerAsync(deDos.Id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviando, "no se tocó el estado");
        (await CorreosAsync(empresa)).Should().Be(correos, "no se reenvía: pudo haber salido");
        (await ResumenAsync(empresa)).Should().Contain("1 carta lleva horas sin confirmación");
    }

    // ───────────────────────── Muchos ─────────────────────────

    /// <summary>
    /// 30 s en una máquina de desarrollo y 120 s en el CI (GitHub Actions define CI=true): el runner compartido tarda entre 36 s y 1 min 30 s
    /// con el mismo código. 120 s sigue atrapando una regresión real (minutos).
    /// </summary>
    private static readonly TimeSpan LimiteRendimiento = TimeSpan.FromSeconds(Environment.GetEnvironmentVariable("CI") == "true" ? 120 : 30);

    [Fact]
    public async Task Con_2000_comparendos_termina_en_un_tiempo_razonable_y_salen_todos_en_ocho_cartas()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var empresa = await EmpresaListaAsync(conFirma: false);
        var primero = (await ComparendosAsync(empresa, "PERF", 1)).Values.Single();
        await Api.EnDbAsync(async db =>
        {
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            var modelo = await db.Comparendos.AsNoTracking().SingleAsync(c => c.Id == primero, Ct);
            db.Comparendos.AddRange(Enumerable.Range(2, 1999).Select(i => Clon(db.Entry(modelo).CurrentValues.Clone().ToObject(), modelo, i)));
            return await db.SaveChangesAsync(Ct);
        });
        async Task<TimeSpan> MedirAsync()
        {
            var reloj = Stopwatch.StartNew();
            await CorrerAsync(empresa);
            reloj.Elapsed.Should().BeLessThan(LimiteRendimiento);
            return reloj.Elapsed;
        }

        // Sin firma se omiten todos, cada uno con su anotación; al otro día, los mismos sin anotar nada nuevo.
        var omitidos = await MedirAsync();
        (await OmisionesAsync(empresa)).Should().HaveCount(2000);
        Api.Reloj.Hoy(Hoy.AddDays(1));
        var segundo = await MedirAsync();
        (await OmisionesAsync(empresa)).Should().HaveCount(2000, "el segundo día no agrega anotaciones");

        // Con firma: son más de los 1.000 que se preparan a la vez, y salen todos.
        await FirmaAsync(empresa, await Api.EnDbAsync(db => db.RepresentantesLegales.Where(r => r.TenantId == empresa).Select(r => r.Id).SingleAsync(Ct)));
        var enviados = await MedirAsync();
        (await CartasAsync(empresa)).Should().HaveCount(8).And.OnlyContain(c => c.Total == 250 && c.Estado == EstadoCartaDp.Enviada);
        (await EnviadosAsync(empresa)).Should().HaveCount(2000).And.OnlyHaveUniqueItems();
        TestContext.Current.TestOutputHelper?.WriteLine($"2.000 comparendos: todos omitidos {omitidos.TotalSeconds:0.0} s; segundo día {segundo.TotalSeconds:0.0} s; en ocho cartas {enviados.TotalSeconds:0.0} s");
    }
}
