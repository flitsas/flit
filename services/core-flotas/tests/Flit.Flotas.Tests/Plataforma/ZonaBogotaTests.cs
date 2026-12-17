using Flit.Flotas.Api.Plataforma;
using FluentAssertions;
using Xunit;

namespace Flit.Flotas.Tests.Plataforma;

/// <summary>La hora de Colombia no depende de que la imagen traiga la base de zonas horarias (Alpine no la trae).</summary>
public sealed class ZonaBogotaTests
{
    private sealed class Reloj(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }

    [Fact]
    public void Colombia_va_cinco_horas_atras_de_UTC_todo_el_ano()
    {
        // 04:30 UTC del 17 de diciembre todavía es el 16 en Bogotá; 05:00 UTC ya es el 17.
        ZonaBogota.Hoy(new Reloj(new DateTimeOffset(2026, 12, 17, 4, 30, 0, TimeSpan.Zero))).Should().Be(new DateOnly(2026, 12, 16));
        ZonaBogota.Hoy(new Reloj(new DateTimeOffset(2026, 12, 17, 5, 0, 0, TimeSpan.Zero))).Should().Be(new DateOnly(2026, 12, 17));
        ZonaBogota.Local(new DateTimeOffset(2026, 7, 1, 13, 0, 0, TimeSpan.Zero)).Hour.Should().Be(8);
    }

    [Fact]
    public void Sin_la_zona_del_sistema_se_usa_un_desfase_fijo_equivalente()
    {
        var fija = TimeZoneInfo.CreateCustomTimeZone("America/Bogota", TimeSpan.FromHours(-5), "Colombia", "Colombia");
        var instante = new DateTimeOffset(2026, 12, 17, 4, 30, 0, TimeSpan.Zero);

        TimeZoneInfo.ConvertTime(instante, fija).DateTime.Should().Be(ZonaBogota.Local(instante));
    }
}
