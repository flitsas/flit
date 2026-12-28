using System.Net.Http.Json;
using Flit.Comparendos.Api.Modulos.Buzon;
using Flit.Comparendos.Api.Modulos.Correo;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>DP 2.0: un rebote de punta a punta, desde el buzón hasta la carta o la insistencia.</summary>
public sealed class CartasDpRebotesTests(ApiConCartas api) : PruebasDeCartas(api), IClassFixture<ApiConCartas>
{
    /// <summary>Lo que se envió: la carta o, con <see cref="Insistencia"/>, la insistencia.</summary>
    private sealed record Envio(Guid Empresa, HttpClient Cliente, Guid Carta, Guid? Insistencia, string Radicado, Guid[] Comparendos, DateTimeOffset Salio);

    // ── Cuándo cuenta ──

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SiUnaCopiaSaleDespuesDelRebote_FallaIgual(bool insistencia)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadoAsync($"COPIA{insistencia}", insistencia, "Otro");
        await SalioAsync(e, Buzon, 0);
        await SalioAsync(e, Copia, 20);

        await ReboteAsync(e, Buzon, 5);

        (await EstadoAsync(e)).Should().Be(EstadoCartaDp.EnvioFallido, "que salga una copia no quiere decir que el organismo la tenga");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConDosBuzones_ElQueSalioTardeNoTapaElReboteDelOtro(bool insistencia)
    {
        Assert.SkipWhen(Api.Omitir is not null, Api.Omitir ?? string.Empty);
        var e = await EnviadoAsync($"TARDE{insistencia}", insistencia, "Peticiones");
        await SalioAsync(e, Buzon, 0);
        await SalioAsync(e, Copia, 20);

        // El buzón se lee en cualquier orden: primero el rebote del que salió de último.
        await ReboteAsync(e, Copia, 25);
        (await EstadoAsync(e)).Should().Be(EstadoCartaDp.Enviada, "al otro le llegó");
        await ReboteAsync(e, Buzon, 5);

        (await EstadoAsync(e)).Should().Be(EstadoCartaDp.EnvioFallido, "ya no le llegó a ninguno");
    }

    // ── Ayudas ──

    private async Task<Envio> EnviadoAsync(string prefijo, bool insistencia, string usoDelSegundo, int cuantos = 2)
    {
        var (empresa, cliente, ids) = await ListaAsync(prefijo, cuantos);
        await CanalAsync(CanalRadicacionDp.Correo, (Buzon, "Peticiones"), (Copia, usoDelSegundo));
        var (carta, radicado) = await CrearAsync(cliente, ids);
        await ProcesarAsync();
        Guid? cual = null;
        if (insistencia)
        {
            Api.Reloj.Hoy(new DateOnly(2026, 11, 4));
            (await cliente.PostAsJsonAsync($"{Raiz}/cartas-dp/{carta}/insistencias", new { claveSolicitud = Guid.NewGuid() }, Ct)).EnsureSuccessStatusCode();
            await ProcesarAsync();
            (cual, radicado) = await Api.EnDbAsync(async db => await db.CartaDpInsistencias.Where(i => i.CartaId == carta).Select(i => new ValueTuple<Guid?, string>(i.Id, i.Radicado)).SingleAsync(Ct));
        }

        var e = new Envio(empresa, cliente, carta, cual, radicado, ids, Api.Reloj.Ahora);
        (await EstadoAsync(e)).Should().Be(EstadoCartaDp.Enviada);
        Api.Reloj.Ahora = e.Salio.AddHours(1);
        return e;
    }

    private Task<EstadoCartaDp> EstadoAsync(Envio e) => Api.EnDbAsync(db => e.Insistencia is { } i
        ? db.CartaDpInsistencias.Where(x => x.Id == i).Select(x => x.Estado).SingleAsync(Ct) : db.CartasDp.Where(x => x.Id == e.Carta).Select(x => x.Estado).SingleAsync(Ct));

    /// <summary>Los correos de ese envío, por buzón.</summary>
    private async Task<ComunicacionSaliente> CorreoAsync(Envio e, string buzon) =>
        (await Api.EnDbAsync(db => db.Comunicaciones.AsNoTracking().Where(m => m.CartaId == e.Carta && m.CartaInsistenciaId == e.Insistencia).OrderByDescending(m => m.CreadoEn).ToListAsync(Ct)))
        .First(m => ServicioCorreo.Para(m.Destinatarios).Contains(buzon));

    private async Task SalioAsync(Envio e, string buzon, int segundos)
    {
        var (id, cuando) = ((await CorreoAsync(e, buzon)).Id, e.Salio.AddSeconds(segundos));
        (await Api.EnDbAsync(db => db.Comunicaciones.Where(m => m.Id == id).ExecuteUpdateAsync(u => u.SetProperty(m => m.EnviadoEn, cuando), Ct))).Should().Be(1);
    }

    /// <summary>Llega el rebote de ese buzón, tantos segundos después de haber salido, y el buzón lo asocia.</summary>
    private async Task<Guid> ReboteAsync(Envio e, string buzon, int segundos)
    {
        await using var scope = Api.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ComparendosDb>();
        var correo = new CorreoEntrante
        {
            Id = Guid.CreateVersion7(), MessageId = $"<{Guid.NewGuid():N}@rebote.prueba>", Remitente = "MAILER-DAEMON@mx.flitsas.com", Asunto = "Undelivered Mail Returned to Sender", Clasificacion = ClasificacionCorreo.AcuseEntrega,
            Cuerpo = $"This is the mail system.\n\n<{buzon}>: host mx.organismo said: 550 5.1.1 <{buzon}>: Recipient address rejected: User unknown\n\nSubject: Derecho de petición {e.Radicado}\n",
            RecibidoEn = e.Salio.AddSeconds(segundos), CreadoEn = e.Salio.AddSeconds(segundos),
        };
        db.CorreosEntrantes.Add(correo);
        await db.SaveChangesAsync(Ct);
        (await scope.ServiceProvider.GetRequiredService<IAsociadorRespuesta>().AsociarAsync(correo.Id, Ct)).Estado.Should().Be(EstadoCorreoEntrante.Asociado);
        return correo.Id;
    }
}
