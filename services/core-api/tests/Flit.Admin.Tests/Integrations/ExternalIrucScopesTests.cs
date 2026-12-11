using Flit.Admin.Domain.Integrations;
using FluentAssertions;
using Xunit;

namespace Flit.Admin.Tests.Integrations;

/// <summary>Épica #14780 — el alcance de IRUC solo lo lleva el tipo iruc, ligado a una compañía.</summary>
public sealed class ExternalIrucScopesTests
{
    [Fact]
    public void Tipo_iruc_acepta_solo_el_alcance_de_consultas()
    {
        ExternalScopes.EsValidoPara(ExternalIntegrationTypes.Iruc, ExternalScopes.IrucConsultas).Should().BeTrue();
        ExternalScopes.EsValidoPara(ExternalIntegrationTypes.Iruc, ExternalScopes.TramitesRead).Should().BeFalse();
        ExternalScopes.EsValidoPara(ExternalIntegrationTypes.Iruc, ExternalScopes.PersonaNatural).Should().BeFalse();
    }

    [Fact]
    public void Un_cliente_externo_no_puede_recibir_el_alcance_de_iruc()
    {
        ExternalScopes.EsValidoPara(ExternalIntegrationTypes.Externa, ExternalScopes.IrucConsultas).Should().BeFalse();
        ExternalScopes.Todos.Should().NotContain(ExternalScopes.IrucConsultas);
    }

    [Fact]
    public void Iruc_es_un_tipo_por_compania_con_su_unico_alcance()
    {
        ExternalIntegrationTypes.EsPorCompania(ExternalIntegrationTypes.Iruc).Should().BeTrue();
        ExternalIntegrationTypes.AlcancesDe(ExternalIntegrationTypes.Iruc)
            .Should().Equal(ExternalScopes.IrucConsultas);
    }

    [Fact]
    public void Persona_natural_conserva_su_alcance()
    {
        ExternalScopes.EsValidoPara(ExternalIntegrationTypes.PersonaNatural, ExternalScopes.PersonaNatural).Should().BeTrue();
        ExternalIntegrationTypes.AlcancesDe(ExternalIntegrationTypes.PersonaNatural)
            .Should().Equal(ExternalScopes.PersonaNatural);
    }
}
