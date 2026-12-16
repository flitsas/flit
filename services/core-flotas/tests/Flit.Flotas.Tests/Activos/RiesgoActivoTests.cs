using Flit.Flotas.Api.Modulos.Activos;
using FluentAssertions;
using Xunit;

namespace Flit.Flotas.Tests.Activos;

/// <summary>Riesgo del activo, portado de <c>riesgoDelActivo</c> de Kyverum (ADR-0102).</summary>
public sealed class RiesgoActivoTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 16);

    private static DatosRiesgo Datos(
        string estado = "activo", bool otro = false, DateOnly? soat = null, DateOnly? rtm = null, int pendientes = 0, int coactivo = 0,
        int mora = 0, int cobro = 0, int siniestros = 0, int graves = 0, bool usaContratos = false, bool contrato = false) =>
        new(estado, otro, soat, rtm, Hoy, pendientes, coactivo, mora, cobro, siniestros, graves, usaContratos, contrato);

    [Fact]
    public void Sin_nada_pendiente_es_bajo()
    {
        var (nivel, motivos) = RiesgoActivo.Calcular(Datos(soat: Hoy.AddDays(200), rtm: Hoy.AddDays(200)));

        nivel.Should().Be(Nivel.Bajo);
        motivos.Should().BeEmpty();
    }

    [Fact]
    public void Documento_vencido_es_alto_y_por_vencer_es_medio()
    {
        RiesgoActivo.Calcular(Datos(soat: Hoy.AddDays(-3))).Should().Match<(Nivel, IReadOnlyList<Motivo>)>(r => r.Item1 == Nivel.Alto && r.Item2[0].Clave == "soat_vencido" && r.Item2[0].Texto == "El seguro obligatorio venció hace 3 días");
        var (nivel, motivos) = RiesgoActivo.Calcular(Datos(rtm: Hoy));
        nivel.Should().Be(Nivel.Medio);
        motivos.Single().Texto.Should().Be("La revisión técnico-mecánica vence hoy");
    }

    [Fact]
    public void Otro_propietario_solo_alerta_si_sigue_activo_sin_conciliar()
    {
        RiesgoActivo.Calcular(Datos(otro: true)).Nivel.Should().Be(Nivel.Alto);
        RiesgoActivo.Calcular(Datos(estado: "por_aclarar", otro: true)).Motivos.Should().ContainSingle(m => m.Clave == "por_aclarar");
        RiesgoActivo.Calcular(Datos(estado: "traspasado", otro: true)).Nivel.Should().Be(Nivel.Bajo);
    }

    [Fact]
    public void Fuera_del_inventario_no_calcula_documentos_pero_si_pendientes()
    {
        var (nivel, motivos) = RiesgoActivo.Calcular(Datos(estado: "vendido", soat: Hoy.AddDays(-30), pendientes: 2));

        nivel.Should().Be(Nivel.Medio);
        motivos.Should().ContainSingle().Which.Clave.Should().Be("fuera_con_pendientes");
    }

    [Fact]
    public void Cobro_coactivo_siniestro_grave_y_leves_se_separan_de_los_pendientes()
    {
        var (nivel, motivos) = RiesgoActivo.Calcular(Datos(pendientes: 3, coactivo: 1, siniestros: 3, graves: 1, mora: 1));

        nivel.Should().Be(Nivel.Alto);
        motivos.Select(m => m.Clave).Should().Equal("cobro_coactivo", "siniestro_grave", "pendientes", "impuesto_mora", "siniestros");
        motivos.Single(m => m.Clave == "pendientes").Texto.Should().Be("2 comparendos pendientes");
        motivos.Single(m => m.Clave == "siniestros").Texto.Should().Be("2 siniestros en los últimos 12 meses");
    }

    [Fact]
    public void Sin_contrato_solo_cuenta_si_la_empresa_usa_contratos()
    {
        RiesgoActivo.Calcular(Datos(usaContratos: false)).Nivel.Should().Be(Nivel.Bajo);
        RiesgoActivo.Calcular(Datos(usaContratos: true)).Motivos.Should().ContainSingle(m => m.Clave == "sin_contrato");
        RiesgoActivo.Calcular(Datos(usaContratos: true, contrato: true)).Nivel.Should().Be(Nivel.Bajo);
    }
}
