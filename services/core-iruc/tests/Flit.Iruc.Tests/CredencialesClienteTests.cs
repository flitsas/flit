using System.Security.Cryptography;
using Flit.Iruc.Api.Catalogo;
using Flit.Iruc.Api.Habilitaciones;
using Flit.Iruc.Api.Persistence;
using Flit.Iruc.Api.Seguridad;
using Flit.Iruc.Tests.Apoyo;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Flit.Iruc.Tests;

/// <summary>HU #14865 — la consulta usa la credencial del cliente que la hace: sin credencial propia no sale, y la de un cliente solo sirve para él.</summary>
public sealed class CredencialesClienteTests : BaseEfimera
{
    private const string SecretoA = "clave-cliente-a-ficticia-001";
    private static readonly CifradorCredenciales Cifrador = new CifradorCredenciales(new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Iruc:Credenciales:Llaves:1"] = Convert.ToBase64String(new byte[32].Select((_, i) => (byte)(i + 1)).ToArray()) })
        .Build());

    private static CredencialesClienteHandler Handler(IrucDb db) =>
        new(new CatalogoRepositorio(db), new CredencialesClienteRepositorio(db), Cifrador, new RelojDePrueba(Semilla.T0));

    [Fact]
    public async Task ClienteSinCredencialPropia_NoHayNadaQueUsar_AunqueOtroClienteTengaLaSuya()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        Guid proveedorId;
        await using (var db = NuevoContexto())
        {
            (_, proveedorId) = await Semilla.ServicioAsync(db);
            (await Handler(db).FijarAsync(Semilla.ClienteA, proveedorId, new FijarCredencialClienteSolicitud { Credencial = SecretoA }, "admin-1", ct)).Estado.Should().Be(EstadoOperacion.Ok);
        }

        await using var lectura = NuevoContexto();
        var proveedor = (await new CatalogoRepositorio(lectura).ObtenerProveedorAsync(proveedorId, ct))!;
        var deB = await Handler(lectura).ResolverAsync(Semilla.ClienteB, proveedor, ct);
        var deA = await Handler(lectura).ResolverAsync(Semilla.ClienteA, proveedor, ct);

        deB.Estado.Should().Be(EstadoCredencialCliente.Faltante);
        deB.Credencial.Should().BeNull();
        deA.Estado.Should().Be(EstadoCredencialCliente.Disponible);
        deA.Credencial!.Revelar().Should().Be(SecretoA);
    }

    [Fact]
    public async Task LaCredencialSeGuardaCifrada_YAtadaAlCliente()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        Guid proveedorId;
        await using (var db = NuevoContexto())
        {
            (_, proveedorId) = await Semilla.ServicioAsync(db);
            await Handler(db).FijarAsync(Semilla.ClienteA, proveedorId, new FijarCredencialClienteSolicitud { Credencial = SecretoA }, "admin-1", ct);
        }

        await using var lectura = NuevoContexto();
        var fila = await lectura.CredencialesCliente.SingleAsync(ct);
        System.Text.Encoding.UTF8.GetString(fila.Cifrada).Should().NotContain(SecretoA);
        var ajeno = () => Cifrador.Descifrar(fila.Cifrada, CredencialesClienteHandler.Contexto(Semilla.ClienteB, proveedorId));
        ajeno.Should().Throw<CryptographicException>("copiada a la fila de otro cliente no se abre");
    }

    [Fact]
    public async Task CambiarLaCredencial_ReemplazaLaDelMismoCliente_SinDuplicar()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using var db = NuevoContexto();
        var (_, proveedorId) = await Semilla.ServicioAsync(db);
        await Handler(db).FijarAsync(Semilla.ClienteA, proveedorId, new FijarCredencialClienteSolicitud { Credencial = SecretoA }, "admin-1", ct);
        await using var db2 = NuevoContexto();
        await Handler(db2).FijarAsync(Semilla.ClienteA, proveedorId, new FijarCredencialClienteSolicitud { Credencial = "otra-clave-ficticia-0002" }, "admin-1", ct);

        await using var lectura = NuevoContexto();
        (await lectura.CredencialesCliente.CountAsync(ct)).Should().Be(1);
        var proveedor = (await new CatalogoRepositorio(lectura).ObtenerProveedorAsync(proveedorId, ct))!;
        (await Handler(lectura).ResolverAsync(Semilla.ClienteA, proveedor, ct)).Credencial!.Revelar().Should().Be("otra-clave-ficticia-0002");
    }

    [Fact]
    public async Task CredencialInvalida_OProveedorSinAutenticacion_OInexistente_SeRechaza()
    {
        Assert.SkipWhen(Omitir is not null, Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        await using var db = NuevoContexto();
        var (_, conAuth) = await Semilla.ServicioAsync(db);
        var (_, sinAuth) = await Semilla.ServicioAsync(db, "IRUC-ABIERTO", tipo: TipoAutenticacion.Ninguna);

        (await Handler(db).FijarAsync(Semilla.ClienteA, conAuth, new FijarCredencialClienteSolicitud { Credencial = "corta" }, "admin-1", ct)).Errores.Should().ContainKey("credencial");
        (await Handler(db).FijarAsync(Semilla.ClienteA, sinAuth, new FijarCredencialClienteSolicitud { Credencial = SecretoA }, "admin-1", ct)).Estado.Should().Be(EstadoOperacion.Invalido);
        (await Handler(db).FijarAsync(Semilla.ClienteA, Guid.NewGuid(), new FijarCredencialClienteSolicitud { Credencial = SecretoA }, "admin-1", ct)).Estado.Should().Be(EstadoOperacion.NoEncontrado);

        var abierto = (await new CatalogoRepositorio(db).ObtenerProveedorAsync(sinAuth, ct))!;
        (await Handler(db).ResolverAsync(Semilla.ClienteA, abierto, ct)).Estado.Should().Be(EstadoCredencialCliente.NoAplica);
        (await db.CredencialesCliente.CountAsync(ct)).Should().Be(0);
    }

    [Fact]
    public void LaSolicitudNoImprimeLaCredencial()
    {
        new FijarCredencialClienteSolicitud { Credencial = SecretoA }.ToString().Should().NotContain(SecretoA);
    }
}
