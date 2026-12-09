using Flit.Tramites.Application.EnvioOtMasivo;
using Flit.Tramites.Domain.Repositories;
using Flit.Tramites.Domain.Tramites.Estados;
using FluentAssertions;
using NSubstitute;
using Xunit;
using static Flit.Tramites.Application.Tests.EnvioOtMasivo.EnvioOtMasivoTestKit;

namespace Flit.Tramites.Application.Tests.EnvioOtMasivo;

/// <summary>HU #14910 AC1 — veredictos de la vista previa: solo lectura, sin RUNT ni correos, sin revelar otras compañías.</summary>
public sealed class EnvioOtMasivoEvaluadorTests
{
    [Fact]
    public async Task UsuarioDeCompania_CadaVeredicto()
    {
        var listo = Tramite(TenantA, "R-LISTO");
        var yaEntregado = Tramite(TenantA, "R-YA", TramiteEstado.Entregado);
        var noAsignado = Tramite(TenantA, "R-NA", TramiteEstado.Preasignacion);
        var sinFirma = Tramite(TenantA, "R-FIRMA");
        var radicadoMalo = Tramite(TenantA, "R-REAL");
        var inexistente = Tramite(TenantA, "R-NOEXISTE");
        var ajeno = Tramite(TenantB, "R-AJENO");
        var repo = Repo(listo, yaEntregado, noAsignado, sinFirma, radicadoMalo, ajeno);
        var sut = new EnvioOtMasivoEvaluador(repo, FirmaGate((sinFirma.Id, ["comprador"])), Owners());
        var lineas = new[]
        {
            new EnvioOtMasivoLinea(2, listo.Id, "r-listo"), // el radicado no distingue mayúsculas
            new EnvioOtMasivoLinea(3, yaEntregado.Id, "R-YA"),
            new EnvioOtMasivoLinea(4, noAsignado.Id, "R-NA"),
            new EnvioOtMasivoLinea(5, sinFirma.Id, "R-FIRMA"),
            new EnvioOtMasivoLinea(6, radicadoMalo.Id, "OTRO"),
            new EnvioOtMasivoLinea(7, inexistente.Id, "R-NOEXISTE"),
            new EnvioOtMasivoLinea(8, ajeno.Id, "R-AJENO"),
        };

        var r = await sut.EvaluarAsync(Compania(TenantA), lineas, Ct);

        r.Select(i => i.Veredicto).Should().Equal(
            "listo", "ya_entregado", "no_asignado", "firma_pendiente", "radicado_no_coincide", "no_encontrado", "no_encontrado");
        r[0].EstadoActual.Should().Be("asignado");
        // El trámite de otra compañía es indistinguible de uno inexistente (mismo veredicto, detalle y estado nulo).
        r[6].Should().BeEquivalentTo(r[5] with { Linea = 8, ProcedureInstanceId = ajeno.Id, Radicado = "R-AJENO" });
        r[6].EstadoActual.Should().BeNull();
        r[6].TenantId.Should().BeNull();
    }

    [Fact]
    public async Task EsSoloLectura_NoEscribeNiGuardaNada()
    {
        var t = Tramite(TenantA);
        var repo = Repo(t);

        await new EnvioOtMasivoEvaluador(repo, FirmaGate(), Owners()).EvaluarAsync(Compania(TenantA), Lote("LT-1", t).Lineas, Ct);

        await repo.DidNotReceive().SaveChangesAsync(Ct);
        await repo.DidNotReceive().SaveChangesWithConcurrencyGuardAsync(Ct);
    }

    [Fact]
    public async Task SuperAdmin_LoteMixto_ResuelveElTenantDeCadaItem()
    {
        var deA = Tramite(TenantA, "RA");
        var deB = Tramite(TenantB, "RB");
        var sut = new EnvioOtMasivoEvaluador(Repo(deA, deB), FirmaGate(), Owners(deA, deB));

        var r = await sut.EvaluarAsync(SuperAdmin(), Lote("LT-1", deA, deB).Lineas, Ct);

        r.Select(i => (i.Veredicto, i.TenantId)).Should().Equal(("listo", (Guid?)TenantA), ("listo", (Guid?)TenantB));
    }

    [Fact]
    public async Task SuperAdminAcotado_UnItemDeOtraCompania_EsNoEncontrado()
    {
        var deA = Tramite(TenantA, "RA");
        var deB = Tramite(TenantB, "RB");
        var sut = new EnvioOtMasivoEvaluador(Repo(deA, deB), FirmaGate(), Owners(deA, deB));

        var r = await sut.EvaluarAsync(SuperAdmin(acotado: TenantA), Lote("LT-1", deA, deB).Lineas, Ct);

        r.Select(i => i.Veredicto).Should().Equal("listo", "no_encontrado");
    }

    [Fact]
    public async Task SuperAdmin_TramiteInexistente_EsNoEncontrado()
    {
        var fantasma = Tramite(TenantA);
        var sut = new EnvioOtMasivoEvaluador(Repo(), FirmaGate(), Owners());

        var r = await sut.EvaluarAsync(SuperAdmin(), Lote("LT-1", fantasma).Lineas, Ct);

        r.Single().Veredicto.Should().Be("no_encontrado");
    }

    [Fact]
    public async Task EscrituraYFamilia_SeAplicanPorItem_SinTumbarElLote()
    {
        var propio = Tramite(TenantA, "R1");
        var sinEscritura = Tramite(TenantB, "R2"); // p. ej. un hijo de la cabeza: CanWrite = false
        var familiaOculta = Tramite(TenantA, "R3");
        var alcance = new EnvioOtMasivoAlcance(
            true, null, PuedeEscribir: t => t == TenantA, IdsNoLegibles: new HashSet<Guid> { familiaOculta.Id });
        var sut = new EnvioOtMasivoEvaluador(
            Repo(propio, sinEscritura, familiaOculta), FirmaGate(), Owners(propio, sinEscritura, familiaOculta));

        var r = await sut.EvaluarAsync(alcance, Lote("LT-1", propio, sinEscritura, familiaOculta).Lineas, Ct);

        r.Select(i => i.Veredicto).Should().Equal("listo", "no_encontrado", "no_encontrado");
    }

    [Fact]
    public async Task UsuarioDeCompaniaSinTenant_Falla()
    {
        var sut = new EnvioOtMasivoEvaluador(Repo(), FirmaGate(), Owners());

        var act = () => sut.EvaluarAsync(new EnvioOtMasivoAlcance(false, null), [], Ct);

        await act.Should().ThrowAsync<ArgumentException>();
    }
}
