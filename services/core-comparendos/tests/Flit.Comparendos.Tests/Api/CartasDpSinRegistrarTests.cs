using System.Net.Http.Json;
using System.Text;
using Flit.Comparendos.Api.Modulos.Comparendos;
using Flit.Comparendos.Api.Modulos.Comun;
using Flit.Comparendos.Api.Modulos.DerechosPeticion.Cartas;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// DP 2.0: qué correos del organismo siguen sin registrar, uno por uno. La regla la comparten el siguiente paso, la lista de cartas, la ficha
/// y el freno de la insistencia (<see cref="SiguientePasoServicio.SinRegistrar"/>).
/// </summary>
public sealed class CartasDpSinRegistrarTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    private readonly Dictionary<Guid, string> _casos = [];
    private readonly List<string> _esperan = [];

    [Fact]
    public async Task CadaCorreo_SigueSinRegistrar_HastaQueUnaPersonaRegistreLoSuyo()
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);

        // Nadie ha registrado nada.
        var nada = await EnviadaAsync("NADA", 2);
        await LlegaAsync(nada, "de la carta, sin registrar", espera: true);
        await LlegaAsync(nada, "de un comparendo, sin registrar", espera: true, nada.Dps[0]);
        await LlegaAsync(nada, "sin PDF, sin registrar", espera: true, conPdf: false);

        // Con PDF: cuenta el archivo, sin importar en cuál comparendo de la carta se registró.
        var conPdf = await EnviadaAsync("CONPDF", 4);
        await RegistrarAsync(conPdf, 0, await LlegaAsync(conPdf, "registrado en el mismo", espera: false, conPdf.Dps[0]));
        await RegistrarAsync(conPdf, 1, await LlegaAsync(conPdf, "registrado en otro de la misma carta", espera: false, conPdf.Dps[3]));
        await RegistrarAsync(conPdf, 2, await LlegaAsync(conPdf, "de la carta, registrado en uno", espera: false));
        await LlegaAsync(conPdf, "otro PDF para uno que ya tiene respuesta", espera: true, conPdf.Dps[0]);

        // Anular la respuesta obliga a volver a leer el correo; reemplazarla, no.
        var anulada = await EnviadaAsync("ANULADA", 3);
        await RegistrarAsync(anulada, 0, await LlegaAsync(anulada, "registrado en el mismo y anulado", espera: true, anulada.Dps[0]));
        await RegistrarAsync(anulada, 1, await LlegaAsync(anulada, "registrado en otro de la misma carta y anulado", espera: true, anulada.Dps[2]));
        await AnularAsync(anulada, 0);
        await AnularAsync(anulada, 1);
        await RegistrarAsync(anulada, 2, await LlegaAsync(anulada, "registrado y reemplazado por otra respuesta", espera: false, anulada.Dps[2]), "SinFondo");
        await RegistrarAsync(anulada, 2, await PdfAsync(anulada.Empresa));

        // Contestaron en el cuerpo: vale lo que una persona registre después de que el correo se asoció.
        var antes = await EnviadaAsync("ANTES", 2);
        await RegistrarAsync(antes, 0, await PdfAsync(antes.Empresa));
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(1);
        await LlegaAsync(antes, "sin PDF, de la carta, registrada antes", espera: true, conPdf: false);
        await LlegaAsync(antes, "sin PDF, de un comparendo, registrada antes", espera: true, antes.Dps[0], conPdf: false);
        var despues = await EnviadaAsync("DESPUES", 2);
        await LlegaAsync(despues, "sin PDF, de la carta, registrada después", espera: false, conPdf: false);
        await LlegaAsync(despues, "sin PDF, del mismo, registrada después", espera: false, despues.Dps[0], conPdf: false);
        await LlegaAsync(despues, "sin PDF, de otro de la misma carta, registrada después", espera: false, despues.Dps[1], conPdf: false);
        // Asociado antes de que el correo guardara la carta: solo se sabe de qué comparendo es.
        await LlegaAsync(despues, "sin PDF ni carta, del mismo, registrada después", espera: false, despues.Dps[0], conPdf: false, conCarta: false);
        await LlegaAsync(despues, "sin PDF ni carta, de otro de la misma carta, registrada después", espera: true, despues.Dps[1], conPdf: false, conCarta: false);
        // Lo que registra una empresa no atiende el correo de otra.
        var otra = Guid.NewGuid();
        await LlegaAsync(despues, "de otra empresa, por la carta", espera: true, conPdf: false, empresa: otra);
        await LlegaAsync(despues, "de otra empresa, por el comparendo", espera: true, despues.Dps[0], conPdf: false, conCarta: false, empresa: otra);
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(1);
        await RegistrarAsync(despues, 0, await PdfAsync(despues.Empresa));

        // Derechos de petición sin carta, como nacían en la versión anterior: cada uno responde solo por lo suyo.
        var sueltos = await EnviadaAsync("SUELTOS", 3);
        var suyo = await LlegaAsync(sueltos, "sin carta, registrado en el mismo", espera: false, sueltos.Dps[0], conCarta: false);
        await LlegaAsync(sueltos, "sin carta ni PDF, registrada después", espera: false, sueltos.Dps[0], conPdf: false, conCarta: false);
        await LlegaAsync(sueltos, "sin carta, sin registrar", espera: true, sueltos.Dps[1], conCarta: false);
        await LlegaAsync(sueltos, "sin carta ni PDF, se registró otro", espera: true, sueltos.Dps[2], conPdf: false, conCarta: false);
        Api.Reloj.Ahora = Api.Reloj.Ahora.AddMinutes(1);
        await RegistrarAsync(sueltos, 0, suyo);
        await Api.EnDbAsync(db => db.DerechosPeticion.Where(d => d.CartaId == sueltos.Carta)
            .ExecuteUpdateAsync(u => u.SetProperty(d => d.CartaId, (Guid?)null).SetProperty(d => d.Radicado, d => "DP-" + d.Id.ToString()), Ct));

        var ids = _casos.Keys.ToList();
        var sinRegistrar = await Api.EnDbAsync(db => SiguientePasoServicio.SinRegistrar(db).Where(k => ids.Contains(k.Id)).Select(k => k.Id).ToListAsync(Ct));

        sinRegistrar.Select(id => _casos[id]).Should().BeEquivalentTo(_esperan);
    }

    private sealed record Enviada(Guid Carta, Guid Empresa, List<DerechoPeticion> Dps);

    private async Task<Enviada> EnviadaAsync(string prefijo, int cuantos)
    {
        var (empresa, cliente, ids) = await ListaAsync(prefijo, cuantos);
        var (id, _) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        var (carta, dps, _) = await LeerAsync(id);
        carta.Estado.Should().Be(EstadoCartaDp.Enviada);
        return new(id, empresa, dps);
    }

    /// <summary>Un correo del organismo que el buzón ya asoció. Devuelve su PDF.</summary>
    private async Task<Guid> LlegaAsync(Enviada e, string caso, bool espera, DerechoPeticion? dp = null, bool conPdf = true, bool conCarta = true, Guid? empresa = null)
    {
        var (id, archivo) = (Guid.CreateVersion7(), await PdfAsync(e.Empresa));
        await Api.EnDbAsync(async db =>
        {
            db.CorreosEntrantes.Add(new CorreoEntrante
            {
                Id = id, MessageId = $"<{id}@movilidad.test>", Remitente = Buzon, Asunto = "Respuesta", RecibidoEn = Api.Reloj.Ahora, CreadoEn = Api.Reloj.Ahora, AsociadoEn = Api.Reloj.Ahora,
                Clasificacion = ClasificacionCorreo.RespuestaFondo, Estado = EstadoCorreoEntrante.Asociado, TenantId = empresa ?? e.Empresa, CartaId = conCarta ? e.Carta : null, DerechoPeticionId = dp?.Id, ComparendoId = dp?.ComparendoId,
            });
            if (conPdf)
                db.CorreoEntranteAdjuntos.Add(new CorreoEntranteAdjunto { Id = Guid.CreateVersion7(), CorreoId = id, ArchivoId = archivo, Nombre = "r.pdf", ContentType = "application/pdf", TamanoBytes = 1, Sha256 = new string('0', 64) });
            return await db.SaveChangesAsync(Ct);
        });
        _casos.Add(id, caso);
        if (espera)
            _esperan.Add(caso);
        return archivo;
    }

    private async Task RegistrarAsync(Enviada e, int cual, Guid archivo, string sentido = "Favorable")
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IRespuestasCarta>().RegistrarAsync(e.Empresa, e.Carta, new RespuestaCarta(Hoy, "OT-1", archivo, [new RespuestaRenglon(e.Dps[cual].ComparendoId, sentido)]), Actor.Sistema, Ct);
        await scope.ServiceProvider.GetRequiredService<ComparendosDb>().SaveChangesAsync(Ct);
    }

    private async Task AnularAsync(Enviada e, int cual) =>
        (await Api.Cliente(new UsuarioDePrueba(e.Empresa, [Permisos.DpAnular])).PostAsJsonAsync($"{Raiz}/comparendos/{e.Dps[cual].ComparendoId}/dp/anular-respuesta", new { motivo = "Era de otra carta" }, Ct)).EnsureSuccessStatusCode();

    private async Task<Guid> PdfAsync(Guid empresa)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var id = await scope.ServiceProvider.GetRequiredService<RegistroArchivos>().GuardarAsync(empresa, "correo_entrante", "r.pdf", "application/pdf", Encoding.ASCII.GetBytes($"%PDF-1.4 {Guid.NewGuid()}"), Ct);
        await scope.ServiceProvider.GetRequiredService<ComparendosDb>().SaveChangesAsync(Ct);
        return id;
    }
}
