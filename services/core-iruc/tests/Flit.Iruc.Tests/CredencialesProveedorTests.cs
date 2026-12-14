using System.Security.Cryptography;
using System.Text;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Api.Seguridad;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>
/// HU #14864 — la credencial del proveedor se guarda cifrada (la base nunca tiene el texto claro) y no aparece en los
/// logs cuando falla una consulta. Persistencia contra Postgres real (base efímera, migraciones reales).
/// </summary>
public sealed class CredencialesProveedorTests : BaseEfimera
{
    private const string Credencial = "k-ABC123-credencial-de-prueba-9z";
    private static readonly DateTimeOffset Ahora = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    internal static IConfiguration Llaves(params (int Version, byte Valor)[] llaves) =>
        new ConfigurationBuilder().AddInMemoryCollection(llaves.ToDictionary(
            l => $"{CifradorCredenciales.SeccionLlaves}:{l.Version}",
            l => (string?)Convert.ToBase64String(Enumerable.Repeat(l.Valor, 32).ToArray()))).Build();

    private static CifradorCredenciales Cifrador(byte valor = 7) => new(Llaves((1, valor)));

    [Fact]
    public void Cifrar_NoDejaTextoClaro_YSeDescifraConSuContexto()
    {
        var cifrador = Cifrador();

        var a = cifrador.Cifrar(Credencial, "ctx-1");
        var b = cifrador.Cifrar(Credencial, "ctx-1");

        Encoding.UTF8.GetString(a).Should().NotContain(Credencial);
        a.Should().NotEqual(b, "cada cifrado lleva su propio nonce");
        cifrador.Descifrar(a, "ctx-1").Should().Be(Credencial);
    }

    [Fact]
    public void ValorCopiadoAOtroContexto_OAlterado_NoSeAbre()
    {
        var cifrador = Cifrador();
        var cifrado = cifrador.Cifrar(Credencial, "ctx-1");

        var otroContexto = () => cifrador.Descifrar(cifrado, "ctx-2");
        otroContexto.Should().Throw<CryptographicException>();

        cifrado[^1] ^= 0xFF;
        var alterado = () => cifrador.Descifrar(cifrado, "ctx-1");
        alterado.Should().Throw<CryptographicException>();
    }

    [Fact]
    public void RotacionDeLlave_LoViejoSigueAbriendo_YLoNuevoUsaLaNueva()
    {
        var cifradoViejo = new CifradorCredenciales(Llaves((1, 7))).Cifrar(Credencial, "ctx");

        var conAmbas = new CifradorCredenciales(Llaves((1, 7), (2, 9)));
        var cifradoNuevo = conAmbas.Cifrar(Credencial, "ctx");

        cifradoNuevo[0].Should().Be(2);
        conAmbas.Descifrar(cifradoViejo, "ctx").Should().Be(Credencial);
        conAmbas.Descifrar(cifradoNuevo, "ctx").Should().Be(Credencial);
    }

    [Fact]
    public void SinLlaveEnConfiguracion_NoCifra_YNombraLaVariableSinValores()
    {
        var vacia = new ConfigurationBuilder().Build();

        var act = () => new CifradorCredenciales(vacia);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Iruc__Credenciales__Llaves__1*");
    }

    [Fact]
    public void LlaveMalFormada_FallaSinMostrarElValorConfigurado()
    {
        var mala = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{CifradorCredenciales.SeccionLlaves}:1"] = "valor-secreto-que-no-es-una-llave",
        }).Build();

        var act = () => new CifradorCredenciales(mala);

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().NotContain("valor-secreto");
    }

    [Fact]
    public void CredencialSecreta_NoSeMuestraAlInterpolarla()
    {
        var secreta = new CredencialSecreta(Credencial);

        $"intento con {secreta}".Should().NotContain(Credencial);
        secreta.Revelar().Should().Be(Credencial);
    }

    [Fact]
    public async Task CredencialGuardada_LaBaseNoTieneElTextoClaro_YSePuedeAbrirDespues()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var servicio = new CredencialesProveedor(Cifrador());
        var proveedor = Proveedor.Crear("Proveedor cifrado", "https://api.proveedor.test", TipoAutenticacion.ApiKey, null, "sistema", Ahora);
        servicio.Proteger(proveedor, new CredencialSecreta(Credencial));

        await using (var db = NuevoContexto())
            await new CatalogoRepositorio(db).AgregarProveedorAsync(proveedor, ct);

        await using var conexion = new NpgsqlConnection(ConexionBase);
        await conexion.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT credential_enc, (SELECT p::text FROM iruc.providers p WHERE p.id = @id) FROM iruc.providers WHERE id = @id", conexion);
        cmd.Parameters.AddWithValue("id", proveedor.Id);
        await using var lector = await cmd.ExecuteReaderAsync(ct);
        (await lector.ReadAsync(ct)).Should().BeTrue();
        var enBase = (byte[])lector[0];
        var filaComoTexto = lector.GetString(1);

        enBase.Should().NotBeEmpty();
        Encoding.UTF8.GetString(enBase).Should().NotContain(Credencial);
        filaComoTexto.Should().NotContain(Credencial, "ninguna columna de la fila guarda la credencial en claro");
        filaComoTexto.Should().NotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(Credencial)));

        await using var lectura = NuevoContexto();
        var leido = await lectura.Proveedores.AsNoTracking().SingleAsync(p => p.Id == proveedor.Id, ct);
        servicio.Abrir(leido)!.Revelar().Should().Be(Credencial);
    }

    [Fact]
    public async Task ErrorDeConsulta_ElLogNoContieneLaCredencial()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var registro = new RegistroCapturado();
        using var fabrica = registro.ComoFabrica();
        var servicio = new CredencialesProveedor(Cifrador());

        await using (var db = NuevoContexto())
            await new CatalogoRepositorio(db).AgregarProveedorAsync(
                Proveedor.Crear("Repetido", "https://api.proveedor.test", TipoAutenticacion.ApiKey, null, "sistema", Ahora), ct);

        // Un insert que la base rechaza (nombre repetido), con el logger de EF en el nivel más detallado.
        var repetido = Proveedor.Crear("Repetido", "https://api.proveedor.test", TipoAutenticacion.ApiKey, null, "sistema", Ahora);
        servicio.Proteger(repetido, new CredencialSecreta(Credencial));
        await using (var db = NuevoContexto(fabrica))
        {
            var act = () => new CatalogoRepositorio(db).AgregarProveedorAsync(repetido, ct);
            await act.Should().ThrowAsync<DbUpdateException>();
        }

        // Y el error de consulta tal como lo registra el servicio: aunque la excepción traiga la credencial en el mensaje.
        var logger = registro.ComoFabrica().CreateLogger("Prueba");
        var fallo = new InvalidOperationException(
            $"GET https://api.proveedor.test/consulta?apikey={Uri.EscapeDataString(Credencial)} falló",
            new HttpRequestException($"Authorization: Bearer {Credencial} rechazada"));
        logger.ErrorSinSecretos("Consulta al proveedor", fallo, Credencial);

        registro.Lineas.Should().NotBeEmpty();
        registro.Todo.Should().NotContain(Credencial);
        registro.Todo.Should().NotContain(Uri.EscapeDataString(Credencial));
        registro.Todo.Should().Contain("Consulta al proveedor falló").And.Contain(RedactorSecretos.Marca);
    }

    [Fact]
    public void Redactor_QuitaElValorYSusFormasCodificadas()
    {
        var texto = $"a {Credencial} b {Convert.ToBase64String(Encoding.UTF8.GetBytes(Credencial))} c {Uri.EscapeDataString(Credencial)}";

        var limpio = RedactorSecretos.Redactar(texto, Credencial);

        limpio.Should().Be("a *** b *** c ***");
    }
}
