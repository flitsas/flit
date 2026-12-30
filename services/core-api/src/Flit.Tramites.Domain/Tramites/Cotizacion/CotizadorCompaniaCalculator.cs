using Flit.Queries.Domain.Time;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.ValueObjects;

namespace Flit.Tramites.Domain.Tramites.Cotizacion;

/// <summary>
/// Motor de la cotización de compañía (Feature #15283): insumos ya resueltos → rubros. Sin base de datos, red ni
/// reloj. Lo que no se puede calcular queda No disponible con su motivo; nunca se inventa un valor. Es independiente
/// del cotizador de Persona Natural.
/// </summary>
public static class CotizadorCompaniaCalculator
{
    /// <summary>Máximo guardable de un rubro, de la venta y del total (C-5).</summary>
    public const long MaximoCop = 999_999_999_999;

    private const string FuenteFasecolda = "fasecolda";
    private const string AvaluoEncontrado = "ok";

    /// <summary>Año de las tarifas: el de America/Bogota en ese instante.</summary>
    public static int AnioTarifario(DateTimeOffset quotedAt) => ColombiaTime.DayOf(quotedAt).Year;

    /// <summary>
    /// Venta redondeada al peso; null si falta o es negativa. Quien resuelve los insumos la llama antes de consultar
    /// proveedores, para no pagar consultas de una venta que no se puede cotizar (CF-6).
    /// </summary>
    /// <exception cref="CotizacionFueraDeRangoException">La venta supera <see cref="MaximoCop"/>.</exception>
    public static long? NormalizarVenta(decimal? valorVenta)
    {
        if (valorVenta is not { } valor || valor < 0)
            return null;

        var redondeada = Math.Round(valor, 0, MidpointRounding.AwayFromZero);
        return redondeada <= MaximoCop ? (long)redondeada : throw new CotizacionFueraDeRangoException();
    }

    /// <exception cref="CotizacionFueraDeRangoException">La venta o un rubro supera <see cref="MaximoCop"/>.</exception>
    /// <exception cref="ArgumentException">Las tarifas son de un año distinto al de la cotización.</exception>
    public static CotizacionCalculada Calcular(CotizacionInsumos insumos)
    {
        ArgumentNullException.ThrowIfNull(insumos);

        var anio = AnioTarifario(insumos.QuotedAt);
        if (insumos.AnioTarifas != anio)
            throw new ArgumentException("Las tarifas no son del año de la cotización.", nameof(insumos));

        var venta = NormalizarVenta(insumos.ValorVenta);
        var avaluo = AvaluoFasecolda(insumos);
        var organismo = CalcularOrganismo(insumos);

        return new CotizacionCalculada
        {
            AnioTarifas = anio,
            Rubros = [organismo, CalcularRetencion(insumos, venta, avaluo)],
            VentaCop = venta,
            AvaluoCop = avaluo,
            VentaMenorAlAvaluo = venta > 0 && venta < avaluo,
            DesgloseOrganismo = organismo.Estado == CotizacionEstados.Calculado ? insumos.Organismo.Fila!.Desglose : [],
        };
    }

    private static CotizacionRubro CalcularOrganismo(CotizacionInsumos insumos)
    {
        var organismo = insumos.Organismo;
        var motivo = MotivoSinClase(insumos)
            ?? (organismo.Id is null ? CotizacionMotivos.OrganismoNoIdentificado
                : !organismo.AnioExiste ? CotizacionMotivos.AnioSinTarifario
                : organismo.Fila?.TotalCop is not > 0 ? CotizacionMotivos.TarifaOrganismoNoEncontrada
                : null);

        var rubro = Rubro(CotizacionConceptos.Organismo);
        if (motivo is not null)
            return NoDisponible(rubro, motivo);

        var fila = organismo.Fila!;
        var aviso = fila.PorRevisar ? CotizacionTextos.AvisoTarifaPorRevisar : null;
        return SegunVehiculoSimulado(Calculado(rubro, fila.TotalCop!.Value, fila.Id, aviso), insumos);
    }

    private static CotizacionRubro CalcularRetencion(CotizacionInsumos insumos, long? venta, long? avaluo)
    {
        var rubro = Rubro(CotizacionConceptos.Retencion);

        if (insumos.Familia != ProcedureFamily.Traspaso)
            return NoAplica(rubro, CotizacionMotivos.NoEsTraspaso);
        if (insumos.TiposDocumentoVendedores.Count == 0)
            return NoAplica(rubro, CotizacionMotivos.SinVendedor);
        if (insumos.TiposDocumentoVendedores.All(EsPersonaJuridica))
            return NoAplica(rubro, CotizacionMotivos.VendedorJuridico);
        if (avaluo is null)
            return NoDisponible(rubro, CotizacionMotivos.AvaluoNoDisponible);
        if (venta is not > 0)
            return NoDisponible(rubro, CotizacionMotivos.VentaNoRegistrada);

        var retencion = UnoPorCiento(Math.Max(venta.Value, avaluo.Value));

        // El avalúo se consulta con los datos que devolvió el RUNT: si son de prueba, la retención también lo es.
        return SegunVehiculoSimulado(Calculado(rubro, retencion), insumos);
    }

    /// <summary>1 % al peso más cercano, con la mitad hacia arriba y sin decimales intermedios.</summary>
    private static long UnoPorCiento(long baseCop) => (baseCop + 50) / 100;

    private static bool EsPersonaJuridica(string? tipoDocumento) =>
        ActorPersonTypes.IsJuridical(ActorPersonTypes.ResolveForDocument(tipoDocumento, declared: null));

    private static long? AvaluoFasecolda(CotizacionInsumos insumos) =>
        insumos.Avaluos.FirstOrDefault(a =>
            string.Equals(a.Source, FuenteFasecolda, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.Status, AvaluoEncontrado, StringComparison.OrdinalIgnoreCase)
            && a.Value is > 0 and <= MaximoCop)?.Value;

    private static string? MotivoSinClase(CotizacionInsumos insumos) =>
        string.IsNullOrWhiteSpace(insumos.ClaseRunt) ? CotizacionMotivos.ClaseRuntAusente
            : insumos.ClaseCanonicaId is null ? CotizacionMotivos.ClaseSinMapeo
            : null;

    /// <summary>Un dato de prueba solo suma si la configuración lo permite, y entonces con aviso (CF-3).</summary>
    private static CotizacionRubro SegunVehiculoSimulado(CotizacionRubro rubro, CotizacionInsumos insumos) =>
        insumos.VehiculoSimulado ? Simulado(rubro, insumos.PermitirSimulado) : rubro;

    private static CotizacionRubro Simulado(CotizacionRubro rubro, bool permitido) =>
        permitido
            ? rubro with
            {
                Aviso = rubro.Aviso is null
                    ? CotizacionTextos.AvisoConsultaDePrueba
                    : $"{rubro.Aviso}. {CotizacionTextos.AvisoConsultaDePrueba}",
            }
            : NoDisponible(rubro, CotizacionMotivos.ConsultaSimulada);

    private static CotizacionRubro Rubro(string concepto)
    {
        var (grupo, etiqueta, fuente) = concepto switch
        {
            CotizacionConceptos.Organismo =>
                (CotizacionGrupos.CostoTramite, CotizacionTextos.RubroOrganismo, CotizacionTextos.FuenteOrganismo),
            CotizacionConceptos.Retencion =>
                (CotizacionGrupos.CostoTramite, CotizacionTextos.RubroRetencion, CotizacionTextos.FuenteRetencion),
            _ => throw new ArgumentOutOfRangeException(nameof(concepto)),
        };
        return new CotizacionRubro(concepto, grupo, etiqueta, fuente, CotizacionEstados.NoDisponible, null, null, null, null);
    }

    private static CotizacionRubro Calculado(CotizacionRubro rubro, long valor, Guid? referencia = null, string? aviso = null) =>
        valor <= MaximoCop
            ? rubro with { Estado = CotizacionEstados.Calculado, ValorCop = valor, Motivo = null, Aviso = aviso, ReferenciaId = referencia }
            : throw new CotizacionFueraDeRangoException();

    private static CotizacionRubro NoDisponible(CotizacionRubro rubro, string motivo) =>
        SinValor(rubro, CotizacionEstados.NoDisponible, motivo);

    private static CotizacionRubro NoAplica(CotizacionRubro rubro, string motivo) =>
        SinValor(rubro, CotizacionEstados.NoAplica, motivo);

    private static CotizacionRubro SinValor(CotizacionRubro rubro, string estado, string motivo) =>
        rubro with { Estado = estado, ValorCop = null, Motivo = motivo, Aviso = null, ReferenciaId = null };
}
