using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #15174 — «Enviar ahora» contra Postgres real y con un emisor falso: no sale correo de verdad.</summary>
public sealed class EnviarAhoraTests : BaseEnvios
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class EmisorFalso : IEmisorConsultas
    {
        public List<CorreoConsulta> Enviados { get; } = [];

        public void Enviar(CorreoConsulta correo) => Enviados.Add(correo);
    }

    private readonly EmisorFalso _emisor = new();
    private LimiteEnviarAhora? _limite;

    private async Task<RespuestaEnviarAhora> EnviarAsync(Alcance quien, Guid id, SolicitudMensajeEnvio? solicitud = null)
    {
        await using var db = NuevoContexto();
        var handler = new EnviarAhoraHandler(new ConsultasGuardadasRepositorio(db), Armador(db), _emisor, _limite ??= new LimiteEnviarAhora(Reloj));
        return await handler.EjecutarAsync(quien, id.ToString(), solicitud ?? Mensaje(), Ct);
    }

    private static SolicitudMensajeEnvio Mensaje() =>
        new() { Para = ["gerencia@cliente.test"], Asunto = "Ahora {{consulta}}", Cuerpo = "{{tabla}}" };

    private async Task<Guid> PrepararAsync(FiltrosConsulta? filtros = null)
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        await SembrarConsumosAsync();
        return await GuardarConsultaAsync(Ana, filtros: filtros);
    }

    [Fact]
    public async Task ConFilas_SaleElCorreo_YDiceAQuien_SinTocarLaProgramacion()
    {
        var id = await PrepararAsync();
        await ProgramandoAsync(h => h.GuardarAsync(Ana, id.ToString(), Semanal(), Ct));
        var antes = (await ProgramacionesAsync()).Single();

        var r = await EnviarAsync(Ana, id, Mensaje() with { Cc = ["conta@cliente.test"] });

        r.Resultado!.Valor!.Enviado.Should().BeTrue();
        r.Resultado.Valor.Mensaje.Should().Be("El correo salió a gerencia@cliente.test. Copia a conta@cliente.test.");
        r.Resultado.Valor.Cc.Should().Equal("conta@cliente.test");
        var correo = _emisor.Enviados.Should().ContainSingle().Subject;
        correo.Asunto.Should().Be("Ahora Mis placas");
        correo.Html.Should().Contain(PlacaA).And.NotContain(PlacaB);
        var despues = (await ProgramacionesAsync()).Single();
        despues.ProximaEjecucion.Should().Be(antes.ProximaEjecucion);
        despues.UltimoEnvio.Should().BeNull();
    }

    [Fact]
    public async Task SinFilas_LoDice_YNoSale()
    {
        var id = await PrepararAsync(new FiltrosConsulta { Placas = "ZZZ999" });

        var r = await EnviarAsync(Ana, id);

        r.Resultado!.Valor!.Enviado.Should().BeFalse();
        r.Resultado.Valor.Mensaje.Should().Be("No hay filas. El correo no sale.");
        _emisor.Enviados.Should().BeEmpty();
    }

    [Fact]
    public async Task SinPara_LoDice_YNoSale()
    {
        var id = await PrepararAsync();

        var r = await EnviarAsync(Ana, id, Mensaje() with { Para = null });

        r.Resultado!.Estado.Should().Be(EstadoOperacion.Invalido);
        r.Resultado.Errores["para"].Should().Equal("Escriba al menos un Para.");
        _emisor.Enviados.Should().BeEmpty();
    }

    [Fact]
    public async Task ElSeptimoEnUnMinuto_Excede_YPasadoElMinutoVuelveASalir()
    {
        var id = await PrepararAsync();
        for (var i = 0; i < 6; i++)
            (await EnviarAsync(Ana, id)).ExcedeLimite.Should().BeFalse();

        var septimo = await EnviarAsync(Ana, id);
        var octavo = await EnviarAsync(Ana, id);
        var otroUsuario = _limite!.Intentar(Semilla.ClienteA, "beto");
        Reloj.Avanzar(TimeSpan.FromMinutes(1));
        var despues = await EnviarAsync(Ana, id);

        septimo.ExcedeLimite.Should().BeTrue();
        octavo.ExcedeLimite.Should().BeTrue();
        otroUsuario.Should().BeTrue("el tope es por usuario");
        despues.ExcedeLimite.Should().BeFalse();
        _emisor.Enviados.Should().HaveCount(7);
    }

    [Fact]
    public async Task LaDeOtraCompaniaOUsuario_NoSeEnvia_YLaDelSistemaEs409()
    {
        var id = await PrepararAsync();

        var otraCompania = await EnviarAsync(Cliente(Semilla.ClienteB, "ana"), id);
        var superAdmin = await EnviarAsync(SuperAdmin(), id);
        await using var db = NuevoContexto();
        var sistema = await new EnviarAhoraHandler(new ConsultasGuardadasRepositorio(db), Armador(db), _emisor, new LimiteEnviarAhora(Reloj))
            .EjecutarAsync(Ana, "sistema-todas", Mensaje(), Ct);

        otraCompania.Resultado!.Estado.Should().Be(EstadoOperacion.NoEncontrado);
        superAdmin.Resultado!.Estado.Should().Be(EstadoOperacion.NoEncontrado);
        sistema.Resultado!.Estado.Should().Be(EstadoOperacion.Conflicto);
        _emisor.Enviados.Should().BeEmpty();
    }
}
