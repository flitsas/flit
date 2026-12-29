using Flit.Comparendos.Api.Modulos.Configuracion;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Domain.Modelo;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.Dp;

/// <summary>Quién es el propietario de un comparendo y quién firma por él, con los datos de la empresa ya leídos.</summary>
public sealed class PropietariosEmpresaTests
{
    private const string Empresa = "900123456";
    private static readonly Guid Vigilado = Guid.NewGuid();
    private static readonly Guid SinRepresentante = Guid.NewGuid();

    private static readonly PropietariosEmpresa Propietarios = new(Empresa, [(Vigilado, "811011779"), (SinRepresentante, "860002964")],
    [
        new RepresentanteLegal { Alcance = AlcanceRepresentante.Identificacion, IdentificacionMonitoreadaId = null, Nombres = "Suelto" },
        new RepresentanteLegal { Alcance = AlcanceRepresentante.Empresa, Nombres = "Empresa" },
        new RepresentanteLegal { Alcance = AlcanceRepresentante.Identificacion, IdentificacionMonitoreadaId = Vigilado, Nombres = "Vigilado" },
    ]);

    [Theory]
    [InlineData("811011779", TipoDocumento.NIT, true, "Vigilado")]
    [InlineData("8110117798", TipoDocumento.NIT, true, "Vigilado")] // con el dígito pegado
    [InlineData("0811.011.779", null, true, "Vigilado")]
    [InlineData("860002964", TipoDocumento.NIT, true, null)] // de la empresa, pero nadie firma por él: no se usa el representante de otro
    [InlineData("900123456", TipoDocumento.NIT, true, "Empresa")]
    [InlineData("830054539", TipoDocumento.NIT, false, null)]
    [InlineData("---", null, false, null)]
    [InlineData("811011779", TipoDocumento.CC, false, null)]
    public void ConDocumento(string documento, TipoDocumento? tipo, bool propio, string? firma)
    {
        var (esDeLaEmpresa, representante) = Propietarios.De(new Comparendo { NumeroDocumentoInfractor = documento, TipoDocumentoInfractor = tipo });

        esDeLaEmpresa.Should().Be(propio);
        representante?.Nombres.Should().Be(firma);
        (representante is null).Should().Be(firma is null);
    }

    [Fact]
    public void SinDocumento_ValeElNitConsultado_SiSigueVigilado()
    {
        Propietarios.De(new Comparendo { IdentificacionMonitoreadaId = Vigilado }).Representante!.Nombres.Should().Be("Vigilado");
        Propietarios.De(new Comparendo { IdentificacionMonitoreadaId = Guid.NewGuid(), NitConsultado = "811011779" }).EsDeLaEmpresa.Should().BeFalse("ese NIT ya no está activo");
        Propietarios.De(new Comparendo { NitConsultado = Empresa }).Should().Be((false, null));
    }
}
