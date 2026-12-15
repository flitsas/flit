using System.Security.Cryptography;
using Flit.Infrastructure.CargaDocumentos;
using Flit.Infrastructure.Security;
using Flit.Tramites.Application.Storage;
using Flit.Tramites.Application.UseCases.ConsolidadoLotes;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Xunit;

namespace Flit.Infrastructure.Tests.CargaDocumentos;

/// <summary>
/// HU #14997 (Épica #14676, ADR-0100 §3) — los temporales del lote se guardan CIFRADOS con la DEK del lote: lo que llega al
/// almacenamiento no contiene el documento, solo se recupera con la DEK y el lote correctos, y sin DEK (purga) queda ilegible.
/// Usa un almacenamiento en memoria: nunca el bucket de PDN.
/// </summary>
public sealed class CargaDocumentosTemporalesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class AlmacenEnMemoria : IConsolidadoLoteParteStorage
    {
        public Dictionary<string, byte[]> Objetos { get; } = [];

        public async Task<StoredFile> SubirAsync(Guid loteId, int partNumber, string rutaArchivoCifrado, CancellationToken ct = default)
        {
            var bytes = await File.ReadAllBytesAsync(rutaArchivoCifrado, ct);
            var id = $"mem/{loteId:N}/{partNumber}";
            Objetos[id] = bytes;
            return new StoredFile(id, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.Length);
        }

        public Task<Stream?> OpenReadAsync(string storagePath, CancellationToken ct = default) =>
            Task.FromResult<Stream?>(Objetos.TryGetValue(storagePath, out var b) ? new MemoryStream(b) : null);

        public void Delete(string storagePath) => Objetos.Remove(storagePath);
    }

    private static (CargaDocumentosTemporales Sut, AlmacenEnMemoria Almacen) Crear()
    {
        var almacen = new AlmacenEnMemoria();
        var cifrador = new ConsolidadoLoteCipher(new EphemeralDataProtectionProvider());
        return (new CargaDocumentosTemporales(cifrador, almacen), almacen);
    }

    [Fact]
    public async Task Lo_que_llega_al_almacenamiento_esta_cifrado_y_se_recupera_con_la_DEK_del_lote()
    {
        var (sut, almacen) = Crear();
        var dek = sut.GenerarDekEnvuelta();
        var lote = Guid.NewGuid();
        var archivo = Guid.CreateVersion7();
        var claro = "%PDF-1.4 cedula 1234567890 JUAN PEREZ"u8.ToArray();

        var guardado = await sut.GuardarAsync(dek, lote, archivo, new MemoryStream(claro), Ct);

        var enAlmacen = almacen.Objetos[guardado.StoragePath];
        enAlmacen.Should().NotBeEquivalentTo(claro);
        System.Text.Encoding.UTF8.GetString(enAlmacen).Should().NotContain("JUAN PEREZ").And.NotContain("1234567890");
        guardado.SizeBytes.Should().Be(enAlmacen.Length);

        using var recuperado = new MemoryStream();
        (await sut.LeerAsync(dek, lote, archivo, guardado.StoragePath, recuperado, Ct)).Should().BeTrue();
        recuperado.ToArray().Should().Equal(claro);
    }

    [Fact]
    public async Task Sin_la_DEK_del_lote_o_con_otro_lote_el_contenido_es_ilegible()
    {
        var (sut, almacen) = Crear();
        var dek = sut.GenerarDekEnvuelta();
        var lote = Guid.NewGuid();
        var archivo = Guid.CreateVersion7();
        var guardado = await sut.GuardarAsync(dek, lote, archivo, new MemoryStream("%PDF-1.4 secreto"u8.ToArray()), Ct);
        almacen.Objetos.Should().ContainKey(guardado.StoragePath);

        // Purga = DEK destruida (NULL): no hay forma de leerlo.
        var sinDek = async () => await sut.LeerAsync(null, lote, archivo, guardado.StoragePath, new MemoryStream(), Ct);
        await sinDek.Should().ThrowAsync<ConsolidadoLoteCifradoException>();

        // Otro lote (aunque tuviera la misma DEK) o la DEK de otro lote tampoco abre el objeto.
        var otraDek = sut.GenerarDekEnvuelta();
        var conOtraDek = async () => await sut.LeerAsync(otraDek, lote, archivo, guardado.StoragePath, new MemoryStream(), Ct);
        await conOtraDek.Should().ThrowAsync<ConsolidadoLoteCifradoException>();
        var otroLote = async () => await sut.LeerAsync(dek, Guid.NewGuid(), archivo, guardado.StoragePath, new MemoryStream(), Ct);
        await otroLote.Should().ThrowAsync<ConsolidadoLoteCifradoException>();
    }

    [Fact]
    public async Task Leer_un_objeto_que_no_existe_devuelve_false_y_no_deja_el_temporal_cifrado_en_disco()
    {
        var (sut, _) = Crear();
        var dek = sut.GenerarDekEnvuelta();
        var antes = Directory.GetFiles(Path.GetTempPath(), "flit-carga-doc-*.flz").Length;

        (await sut.LeerAsync(dek, Guid.NewGuid(), Guid.NewGuid(), "mem/no-existe", new MemoryStream(), Ct)).Should().BeFalse();
        await sut.GuardarAsync(dek, Guid.NewGuid(), Guid.NewGuid(), new MemoryStream([1, 2, 3]), Ct);

        Directory.GetFiles(Path.GetTempPath(), "flit-carga-doc-*.flz").Length.Should().Be(antes, "el temporal cifrado se borra tras subir");
    }

    [Fact]
    public void La_parte_derivada_del_archivo_es_positiva_y_estable()
    {
        var id = Guid.CreateVersion7();

        CargaDocumentosTemporales.ParteDe(id).Should().BePositive().And.Be(CargaDocumentosTemporales.ParteDe(id));
        CargaDocumentosTemporales.ParteDe(Guid.Empty).Should().Be(1);
    }

    [Fact]
    public async Task Descartar_pide_el_borrado_de_cada_objeto_una_vez_y_nunca_lanza()
    {
        var (sut, almacen) = Crear();
        var dek = sut.GenerarDekEnvuelta();
        var lote = Guid.NewGuid();
        var a = await sut.GuardarAsync(dek, lote, Guid.CreateVersion7(), new MemoryStream("%PDF-a"u8.ToArray()), Ct);
        var b = await sut.GuardarAsync(dek, lote, Guid.CreateVersion7(), new MemoryStream("%PDF-b"u8.ToArray()), Ct);

        sut.Descartar([a.StoragePath, a.StoragePath, "  ", b.StoragePath]);

        almacen.Objetos.Should().BeEmpty("el almacenamiento en memoria sí borra; el real es no-op y queda la DEK");
        var act = () => sut.Descartar(["no-existe"]);
        act.Should().NotThrow();
    }
}
