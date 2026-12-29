using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Flit.Comparendos.Api.Modulos.DerechosPeticion;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0, pieza S1.1: qué cartas salen, con qué anexos y advertencias, y los tres escritos que siguen a mano.</summary>
public sealed class CartasDpPrepararTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    // ── Anexos y advertencias ──

    [Fact]
    public async Task LosAnexos_SonLosQueDeVerdadVanAdjuntos_YLoQueFaltaSeAvisa()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("ANEXOS", 1);
        await SubirAsync(cliente, empresa, "cedula");
        await SubirAsync(cliente, empresa, "certificado");
        // El representante dice tener escritura, pero ese archivo ya no existe.
        await Api.EnDbAsync(db => db.RepresentantesLegales.Where(r => r.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(r => r.EscrituraArchivoId, Guid.NewGuid()), Ct));

        var carta = await UnaAsync(cliente, ids);

        string[] esperados = ["Cédula del representante legal", "Certificado de existencia y representación"];
        Textos(carta, "anexos").Should().Equal(esperados);
        Textos(carta, "advertencias").Should().Contain("Falta la escritura o el poder: se envía sin ese anexo.").And.NotContain(a => a.Contains("cédula"));

        var (id, radicado) = await CrearAsync(cliente, ids);
        await ProcesarAsync();

        (await LeerAsync(id)).Carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        Api.Armadas.Single(s => s.Radicado == radicado).Anexos.Should().Equal(esperados, "la carta los enumera");
        Api.Enviados.Single(c => c.Asunto.Contains(radicado)).Adjuntos.Select(a => a.Nombre).Should().BeEquivalentTo([$"{radicado}.pdf", .. esperados.Select(e => $"{e}.pdf")]);
    }

    [Fact]
    public async Task AnexosQueNoCabenEnUnCorreo_SeAvisanAntesDeEnviar_YPorPortalNoImportan()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("PESOS", 1);
        await SubirAsync(cliente, empresa, "cedula");
        await SubirAsync(cliente, empresa, "certificado");
        await Api.EnDbAsync(db => db.Archivos.Where(a => a.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(a => a.TamanoBytes, (EnvioCartas.TopeCorreoBytes / 2) + 1), Ct));

        Codigos(await UnaAsync(cliente, ids), "bloqueos").Should().Equal("ANEXOS_MUY_PESADOS");
        (await EnviarAsync(cliente, ids)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        await CanalAsync(CanalRadicacionDp.Portal);
        Codigos(await UnaAsync(cliente, ids), "bloqueos").Should().BeEmpty();
    }

    [Fact]
    public async Task ConDescuentoVigente_SeAvisaCuantos_YNoSeBloquea()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("DESCUENTO", 3);
        // Los plazos se guardan ya calculados.
        await Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[2])
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.FechaFinDescuento50, new DateOnly(2025, 7, 1)).SetProperty(c => c.FechaFinDescuento25, new DateOnly(2025, 8, 1)), Ct));

        var carta = await UnaAsync(cliente, ids);

        carta.GetProperty("total").GetInt32().Should().Be(3);
        Codigos(carta, "bloqueos").Should().BeEmpty();
        Textos(carta, "advertencias").Should().Contain("2 comparendos todavía tienen descuento por pago.");
        Textos(await UnaAsync(cliente, ids[..1]), "advertencias").Should().Contain("1 comparendo todavía tiene descuento por pago.");
        Textos(await UnaAsync(cliente, ids[2..]), "advertencias").Should().NotContain(a => a.Contains("descuento"));
    }

    [Fact]
    public async Task ElNombreDelPropietario_NuncaEsElDeLaGestora_SiElNitEsDeOtro()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("NOMBRE", 1);
        async Task<JsonElement> ConAsync(string documento, string? nombre)
        {
            await Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.NumeroDocumentoInfractor, documento).SetProperty(c => c.NombreInfractor, nombre), Ct));
            return await UnaAsync(cliente, ids);
        }

        string? Nombre(JsonElement carta) => carta.GetProperty("propietarioNombre").GetString();
        var vigilado = await Api.EnDbAsync(db => db.IdentificacionesMonitoreadas.Where(n => n.TenantId == empresa).Select(n => n.NumeroBase).SingleAsync(Ct));
        Task TitularAsync(string? nombre) => Api.EnDbAsync(db => db.IdentificacionesMonitoreadas.Where(n => n.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(n => n.NombreTitular, nombre), Ct));
        await TitularAsync("Titular Vigilado S.A.S.");

        Nombre(await ConAsync(vigilado, "TITULAR VIGILA")).Should().Be("Titular Vigilado S.A.S.", "la fuente corta los nombres largos");
        Nombre(await ConAsync(NitGestora, null)).Should().Be("Gestora de prueba", "el NIT sí es el suyo");
        await TitularAsync(null);
        Nombre(await ConAsync(vigilado, "El de la Fuente S.A.")).Should().Be("El de la Fuente S.A.");
        var sinNombre = await ConAsync(vigilado, " ");
        Nombre(sinNombre).Should().BeNull();
        Codigos(sinNombre, "bloqueos").Should().Contain("SIN_NOMBRE_PROPIETARIO");
        Codigos(await UnaAsync(cliente, ids, await HabilitarAsync(empresa, "DA")), "bloqueos").Should().Contain("SIN_NOMBRE_PROPIETARIO");
        (await EnviarAsync(cliente, ids)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task SiAUnoLeFaltaElValor_SeDiceCuantos_ParaQueElTotalNoParezcaCompleto()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (_, cliente, ids) = await ListaAsync("SINVALOR", 3);
        Textos(await UnaAsync(cliente, ids), "advertencias").Should().NotContain(a => a.Contains("valor"));
        await Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[0] || c.Id == ids[1]).ExecuteUpdateAsync(u => u.SetProperty(c => c.ValorTotal, (decimal?)null), Ct));

        var carta = await UnaAsync(cliente, ids);

        carta.GetProperty("valorTotal").GetDecimal().Should().Be(604100m);
        Textos(carta, "advertencias").Should().Contain("2 comparendos no traen valor: el total no los incluye.");
    }

    [Fact]
    public async Task SiSoloHayCorreoJudicial_ONadieComproboElCanal_SeAvisaAntesDeEnviar()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        const string judicial = "De este organismo solo tenemos el correo de notificaciones judiciales: puede que ahí no reciba peticiones.";
        const string sinComprobar = "Nadie ha comprobado por dónde recibe peticiones este organismo.";
        var (_, cliente, ids) = await ListaAsync("JUDICIAL", 1);
        await Api.EnDbAsync(db => db.OrganismosTransito.ExecuteUpdateAsync(u => u.SetProperty(o => o.CorreosRadicacion, new List<string> { "notificacionesjudiciales@movilidad.test" }), Ct));
        async Task<string?[]> AvisosAsync(bool comprobado)
        {
            await Api.EnDbAsync(db => db.OrganismosCanalDp.ExecuteUpdateAsync(u => u.SetProperty(o => o.Comprobado, comprobado), Ct));
            var carta = await UnaAsync(cliente, ids);
            Codigos(carta, "bloqueos").Should().BeEmpty("se avisa, pero se puede enviar");
            return [.. Textos(carta, "advertencias")];
        }

        await CanalAsync(CanalRadicacionDp.Correo);
        (await AvisosAsync(true)).Should().Contain(judicial).And.NotContain(sinComprobar);
        await CanalAsync(CanalRadicacionDp.Correo, ("pqr@movilidad.test", "Peticiones"));
        (await AvisosAsync(true)).Should().NotContain(judicial).And.NotContain(sinComprobar);
        (await AvisosAsync(false)).Should().Contain(sinComprobar).And.NotContain(judicial);
        await CanalAsync(CanalRadicacionDp.Portal);
        (await AvisosAsync(true)).Should().NotContain(judicial, "la carta no va a ese correo").And.NotContain(sinComprobar);
    }

    // ── Audiencia, notificación y acto ──

    [Fact]
    public async Task SinCorreoDeLaEmpresaNiDelRepresentante_NoSeBloquea_PorqueContestanAlBuzonDeFlit()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("SINCORREOS", 1);
        await Api.EnDbAsync(db => db.RepresentantesLegales.Where(r => r.TenantId == empresa).ExecuteUpdateAsync(u => u.SetProperty(r => r.Correo, (string?)null), Ct));

        foreach (var tipologia in new Guid?[] { null, await HabilitarAsync(empresa, "DA") })
            Codigos(await UnaAsync(cliente, ids, tipologia), "bloqueos").Should().BeEmpty();
    }

    [Fact]
    public async Task UnEscritoAMano_SaleConSuPlantilla_AunqueNoHayaTextoAprobado()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("AUDIENCIA", 1);
        var da = await HabilitarAsync(empresa, "DA");
        var membrete = await Api.EnDbAsync(async db =>
        {
            var m = new MembreteEmpresa { Id = Guid.CreateVersion7(), TenantId = empresa, NumeroVersion = 1, Estado = EstadoMembrete.Publicado, TextoPieDocumento = "Pie propio", ClavePublica = Guid.NewGuid(), CreadoEn = Api.Reloj.Ahora };
            db.MembretesEmpresa.Add(m);
            await db.SaveChangesAsync(Ct);
            return m.Id;
        });
        await SinTextoAprobadoAsync(async () =>
        {
            Codigos(await UnaAsync(cliente, ids), "bloqueos").Should().Contain("SIN_TEXTO_APROBADO", "una carta con argumentos sí lo exige");
            var carta = await UnaAsync(cliente, ids, da);
            Codigos(carta, "bloqueos").Should().BeEmpty();
            carta.GetProperty("comparendos")[0].GetProperty("argumentos").GetArrayLength().Should().Be(0);
            var pedido = new { comparendoIds = ids, clave = carta.GetProperty("clave").GetString(), tipologiaId = da };
            Encoding.ASCII.GetString(await (await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/vista-previa.pdf", pedido, Ct)).EnsureSuccessStatusCode().Content.ReadAsByteArrayAsync(Ct), 0, 5).Should().Be("%PDF-");
            (await JsonAsync(await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/vista-previa-correo", pedido, Ct))).GetProperty("asunto").GetString().Should().Contain("DA-XXXXXXXXXXXX-XXX");

            var r = await EnviarAsync(cliente, ids, claves: [pedido.clave!], tipologia: da);
            r.StatusCode.Should().Be(HttpStatusCode.Accepted, await r.Content.ReadAsStringAsync(Ct));
            await ProcesarAsync();
        });

        var id = await Api.EnDbAsync(db => db.CartasDp.Where(c => c.TenantId == empresa).Select(c => c.Id).SingleAsync(Ct));
        var (enviada, dps, comparendos) = await LeerAsync(id);
        enviada.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, TipologiaId = (Guid?)da, Total = 1, TextoVersionId = (Guid?)null, MembreteId = (Guid?)membrete, FechaLimiteRespuestaOt = (DateOnly?)new DateOnly(2026, 11, 3) }, enviada.MotivoFallo);
        enviada.Radicado.Should().StartWith("DA-261009");
        var dp = dps.Should().ContainSingle().Subject;
        dp.Should().BeEquivalentTo(new { Estado = EstadoDp.Enviado, TipologiaId = (Guid?)da, enviada.Radicado, enviada.DocumentoArchivoId });
        dp.PlantillaVersionId.Should().NotBeNull();
        dp.Argumentos.Should().BeEmpty();
        comparendos.Should().OnlyContain(c => c.TieneDp && c.EstadoGestion == EstadoGestion.DpEnviado);
        Api.Armadas.Should().NotContain(s => s.Radicado == enviada.Radicado, "no pasa por el texto del abogado");
        var correo = Api.Enviados.Should().ContainSingle(c => c.Asunto.Contains(enviada.Radicado)).Subject;
        correo.Asunto.Should().NotStartWith("Petición", "el correo también sale de su plantilla");
        Encoding.ASCII.GetString(correo.Adjuntos[0].Contenido, 0, 5).Should().Be("%PDF-");
        var registrado = await Api.EnDbAsync(db => db.Comunicaciones.SingleAsync(m => m.CartaId == id, Ct));
        registrado.ComparendoId.Should().Be(ids[0], "se sigue viendo en la ficha del comparendo");
        registrado.PlantillaVersionId.Should().NotBeNull();
    }

    [Fact]
    public async Task UnEscritoAManoFallido_SeReintentaConElCorreoCorregido_YElMismoPdf()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("REINTENTO", 1);
        var an = await HabilitarAsync(empresa, "AN");
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"));
        await NombreOficialAsync("Secretaría de Movilidad de Prueba");
        Api.Fallan[Buzon] = "ERROR";
        (await EnviarAsync(cliente, ids, tipologia: an)).EnsureSuccessStatusCode();
        await ProcesarAsync();
        var id = await Api.EnDbAsync(db => db.CartasDp.Where(c => c.TenantId == empresa).Select(c => c.Id).SingleAsync(Ct));
        var fallida = (await LeerAsync(id)).Carta;
        fallida.Estado.Should().Be(EstadoCartaDp.EnvioFallido);
        await CanalAsync(CanalRadicacionDp.Correo, ("nuevo@movilidad.test", "Peticiones"));

        (await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct)).EnsureSuccessStatusCode();
        await ProcesarAsync();

        var (carta, dps, _) = await LeerAsync(id);
        carta.Should().BeEquivalentTo(new { Estado = EstadoCartaDp.Enviada, fallida.Radicado, fallida.DocumentoArchivoId });
        dps.Should().ContainSingle().Which.DocumentoArchivoId.Should().Be(fallida.DocumentoArchivoId);
        var correo = Api.Enviados.Single(c => c.Asunto.Contains(carta.Radicado));
        correo.DestinatarioEmail.Should().Be("nuevo@movilidad.test");
        WebUtility.HtmlDecode(correo.Html).Should().Contain("Señores Secretaría de Movilidad de Prueba:", "no el nombre abreviado del catálogo");
        // El PDF nombra al organismo con otra variable: las dos dicen lo mismo.
        await using var scope = Api.App.Services.CreateAsyncScope();
        var comparendo = await Api.EnDbAsync(db => db.Comparendos.AsNoTracking().SingleAsync(c => c.Id == ids[0], Ct));
        var valores = await scope.ServiceProvider.GetRequiredService<ServicioDp>().ValoresAsync(comparendo, new(), Ct);
        new[] { valores["ot.nombre"], valores["comparendo.secretaria"] }.Should().AllBe("Secretaría de Movilidad de Prueba");
        await NombreOficialAsync(null);
    }

    private Task<int> NombreOficialAsync(string? nombre) => Api.EnDbAsync(db =>
        db.OrganismosCanalDp.Where(o => o.OrganismoTransitoId == Guid.Parse("aaaaaaaa-0001-4000-8000-000000000001")).ExecuteUpdateAsync(u => u.SetProperty(o => o.NombreOficial, nombre), Ct));

    [Fact]
    public async Task UnEscritoAMano_QueYaNoProcede_NoSeReintenta()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("PAGADO", 1);
        Api.Fallan[Buzon] = "ERROR";
        (await EnviarAsync(cliente, ids, tipologia: await HabilitarAsync(empresa, "AA"))).EnsureSuccessStatusCode();
        await ProcesarAsync();
        var id = await Api.EnDbAsync(db => db.CartasDp.Where(c => c.TenantId == empresa).Select(c => c.Id).SingleAsync(Ct));
        await Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[0]).ExecuteUpdateAsync(u => u.SetProperty(c => c.Pagado, true), Ct));

        var r = await cliente.PostAsync($"{Raiz}/cartas-dp/{id}/reintentar", null, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await JsonAsync(r)).GetProperty("error").GetString().Should().Contain("PAGADO-1").And.Contain("pagado");
    }

    [Fact]
    public async Task LosEscritosAMano_VanDeAUno_SoloLosTres_YDicenQueLosDetiene()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync("REGLAS", 2);
        var da = await HabilitarAsync(empresa, "DA");
        async Task<string?> ErrorAsync(Guid[] comparendos, Guid tipologia, HttpStatusCode esperado)
        {
            var r = await PrepararAsync(cliente, comparendos, tipologia);
            r.StatusCode.Should().Be(esperado);
            return await CodigoAsync(r);
        }

        (await ErrorAsync(ids, da, HttpStatusCode.UnprocessableEntity)).Should().Be("TIPOLOGIA_DE_A_UNO");
        (await ErrorAsync(ids[..1], await ConTesisRetiradaAsync(empresa, "DBN"), HttpStatusCode.UnprocessableEntity)).Should().Be("TIPOLOGIA_NO_DISPONIBLE");
        var (_, _, ajenos) = await ListaAsync("REGLASAJENA", 1);
        (await ErrorAsync(ajenos, da, HttpStatusCode.NotFound)).Should().Be("NO_ENCONTRADO");
        Codigos(await UnaAsync(cliente, ids[..1], await TipologiaAsync("AA")), "bloqueos").Should().Contain("TIPOLOGIA_NO_HABILITADA");

        // Lo que es del comparendo lo saca; la audiencia solo procede mientras corre el término.
        await Api.EnDbAsync(db => db.Comparendos.Where(c => c.Id == ids[1]).ExecuteUpdateAsync(u => u.SetProperty(c => c.FechaLimiteGestion, new DateOnly(2026, 10, 8)), Ct));
        var vencido = await JsonAsync(await PrepararAsync(cliente, ids[1..], da));
        vencido.GetProperty("cartas").GetArrayLength().Should().Be(0);
        Codigos(vencido, "fuera").Should().Equal("ESTADO_LEGAL_NO_PERMITIDO");

        // El canal del organismo manda: sin correos en el catálogo pero con portal, el escrito queda por radicar.
        await CanalAsync(CanalRadicacionDp.Portal);
        Codigos(await UnaAsync(cliente, ids[..1], da), "bloqueos").Should().BeEmpty();
        (await EnviarAsync(cliente, ids[..1], tipologia: da)).EnsureSuccessStatusCode();
        await ProcesarAsync();
        (await Api.EnDbAsync(db => db.CartasDp.SingleAsync(c => c.TenantId == empresa, Ct))).Estado.Should().Be(EstadoCartaDp.PorRadicar);
        await CanalAsync(CanalRadicacionDp.Correo);
        await Api.EnDbAsync(db => db.OrganismosTransito.ExecuteUpdateAsync(u => u.SetProperty(o => o.CorreosRadicacion, new List<string>()), Ct));
        Codigos(await UnaAsync(cliente, ids[1..]), "bloqueos").Should().Contain("OT_SIN_CORREO");
    }

    // ── La misma solicitud ──

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SiLaPrimeraPeticionTerminaMientrasLaSegundaSePrepara_LaSegundaDevuelveSusCartas(bool conClaves)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var (empresa, cliente, ids) = await ListaAsync(conClaves ? "REDCLAVE" : "REDCORTADA", 2);
        var solicitud = Guid.NewGuid();
        string[]? claves = conClaves ? [(await UnaAsync(cliente, ids)).GetProperty("clave").GetString()!] : null;
        Guid primera = default;
        Api.AlLeerTexto = async () => primera = (await JsonAsync(await EnviarAsync(cliente, ids, solicitud, claves))).GetProperty("cartas")[0].GetProperty("id").GetGuid();

        var r = await EnviarAsync(cliente, ids, solicitud, claves);

        primera.Should().NotBeEmpty();
        r.StatusCode.Should().Be(HttpStatusCode.Accepted, await r.Content.ReadAsStringAsync(Ct));
        (await JsonAsync(r)).GetProperty("cartas").EnumerateArray().Should().ContainSingle().Which.GetProperty("id").GetGuid().Should().Be(primera);
        (await Api.EnDbAsync(db => db.CartasDp.CountAsync(c => c.TenantId == empresa, Ct))).Should().Be(1);
    }

    // ── Mil comparendos ──

    [Fact]
    public async Task ConMilComparendos_HaceLasMismasConsultasQueConUno()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        const int Propietarios = 40, Organismos = 5;
        var (empresa, cliente, ids) = await ListaAsync("MIL", 1);
        await SubirAsync(cliente, empresa, "cedula");
        var todos = await Api.EnDbAsync(async db =>
        {
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            var modelo = await db.Comparendos.AsNoTracking().SingleAsync(c => c.Id == ids[0], Ct);
            var rl = await db.RepresentantesLegales.AsNoTracking().SingleAsync(r => r.TenantId == empresa, Ct);
            var organismos = await db.OrganismosTransito.OrderBy(o => o.Id).Select(o => o.Id).Take(Organismos).ToListAsync(Ct);
            var nits = Enumerable.Range(0, Propietarios).Select(i => new IdentificacionMonitoreada { Id = Guid.CreateVersion7(), TenantId = empresa, NumeroBase = $"{700000000 + i}", CreadoEn = Api.Reloj.Ahora }).ToList();
            db.IdentificacionesMonitoreadas.AddRange(nits);
            db.RepresentantesLegales.AddRange(nits.Select((n, i) =>
            {
                var suyo = (RepresentanteLegal)db.Entry(rl).CurrentValues.Clone().ToObject();
                (suyo.Id, suyo.Alcance, suyo.IdentificacionMonitoreadaId, suyo.Nombres) = (Guid.CreateVersion7(), AlcanceRepresentante.Identificacion, n.Id, $"Representante {i}");
                return suyo;
            }));
            var nuevos = Enumerable.Range(0, PreparadorCartas.MaximoSeleccion).Select(i =>
            {
                var c = (Comparendo)db.Entry(modelo).CurrentValues.Clone().ToObject();
                (c.Id, c.Numero, c.NumeroNormalizado) = (Guid.CreateVersion7(), $"MIL-{1000 + i}", $"MIL{1000 + i}");
                (c.NumeroDocumentoInfractor, c.OrganismoTransitoId) = (nits[i % Propietarios].NumeroBase, organismos[i / Propietarios % Organismos]);
                return c;
            }).ToList();
            db.Comparendos.AddRange(nuevos);
            await db.SaveChangesAsync(Ct);
            return nuevos.Select(c => c.Id).ToArray();
        });

        // La primera calienta el calendario, que se guarda en memoria.
        await ContarAsync(empresa, ids);
        var (conUno, _) = await ContarAsync(empresa, ids);
        var (conMil, preparacion) = await ContarAsync(empresa, todos);

        preparacion.Fuera.Should().BeEmpty();
        preparacion.Cartas.Should().HaveCount(Propietarios * Organismos).And.OnlyContain(c => c.Representante!.StartsWith("Representante ") && c.Bloqueos.All(b => b.Codigo == "OT_SIN_CORREO"));
        conMil.Should().BeEquivalentTo(conUno, "ninguna consulta se repite por comparendo, propietario, organismo ni carta");
    }

    // ── Apoyo ──

    /// <summary>Las consultas que hace preparar, vistas desde el contexto de base de datos de ese pedido.</summary>
    private async Task<(List<string> Consultas, PreparacionCartasDto Preparacion)> ContarAsync(Guid empresa, Guid[] ids)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        using var consultas = new Contador(db);
        using var _ = DiagnosticListener.AllListeners.Subscribe(consultas);
        var r = await scope.ServiceProvider.GetRequiredService<PreparadorCartas>().PrepararAsync(empresa, new PedidoPreparar(ids), Ct);
        return (consultas.Vistas, r);
    }

    private sealed class Contador(DbContext db) : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly List<IDisposable> _suscripciones = [];

        public List<string> Vistas { get; } = [];

        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == DbLoggerCategory.Name)
                _suscripciones.Add(value.Subscribe(this));
        }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (value.Key == RelationalEventId.CommandExecuting.Name && value.Value is CommandEventData d && ReferenceEquals(d.Context, db))
                Vistas.Add(d.Command.CommandText);
        }

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }

        public void Dispose() => _suscripciones.ForEach(s => s.Dispose());
    }

    private Task<Guid> TipologiaAsync(string codigo) => Api.EnDbAsync(db => db.Tipologias.Where(t => t.Codigo == codigo).Select(t => t.Id).SingleAsync(Ct));

    private async Task<Guid> HabilitarAsync(Guid empresa, string codigo)
    {
        var id = await TipologiaAsync(codigo);
        (await Super.PutAsJsonAsync($"{Raiz}/admin/empresas/{empresa}/tipologias/{id}", new { habilitada = true }, Ct)).EnsureSuccessStatusCode();
        return id;
    }

    /// <summary>Una empresa que tenía habilitada una tesis que ya no se ofrece.</summary>
    private Task<Guid> ConTesisRetiradaAsync(Guid empresa, string codigo) => Api.EnDbAsync(async db =>
    {
        var id = await db.Tipologias.Where(t => t.Codigo == codigo).Select(t => t.Id).SingleAsync(Ct);
        db.TipologiasEmpresa.Add(new TipologiaEmpresa { TenantId = empresa, TipologiaId = id, Habilitada = true, CreadoEn = Api.Reloj.Ahora });
        await db.SaveChangesAsync(Ct);
        return id;
    });

    private async Task SubirAsync(HttpClient cliente, Guid empresa, string tipo)
    {
        var rl = await Api.EnDbAsync(db => db.RepresentantesLegales.Where(r => r.TenantId == empresa).Select(r => r.Id).FirstAsync(Ct));
        using var archivo = new ByteArrayContent(Encoding.ASCII.GetBytes($"%PDF-1.4 {tipo}"));
        archivo.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        using var formulario = new MultipartFormDataContent { { archivo, "archivo", $"{tipo}.pdf" } };
        (await cliente.PostAsync($"{Raiz}/representantes/{rl}/documentos/{tipo}", formulario, Ct)).EnsureSuccessStatusCode();
    }

    private static Task<HttpResponseMessage> PrepararAsync(HttpClient cliente, Guid[] ids, Guid? tipologia = null) =>
        cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/preparar", new { comparendoIds = ids, tipologiaId = tipologia }, Ct);

    private static async Task<JsonElement> UnaAsync(HttpClient cliente, Guid[] ids, Guid? tipologia = null) =>
        (await JsonAsync(await PrepararAsync(cliente, ids, tipologia))).GetProperty("cartas").EnumerateArray().Should().ContainSingle().Subject;

    private static List<string> Textos(JsonElement e, string campo) => [.. e.GetProperty(campo).EnumerateArray().Select(x => x.GetString()!)];

    private static List<string> Codigos(JsonElement e, string campo) => [.. e.GetProperty(campo).EnumerateArray().Select(x => x.GetProperty("codigo").GetString()!)];
}
