using Flit.Queries.Domain.Time;
using Flit.Tramites.Domain.Enums;
using Flit.Tramites.Domain.Tramites.ValueObjects;

namespace Flit.Tramites.Domain.Tramites.Cotizacion;

/// <summary>
/// Motor de la cotización de compañía (Feature #15283): insumos ya resueltos → rubros, total y avisos. Sin base de datos, red ni
/// reloj. Lo que no se puede calcular queda No disponible con su motivo; nunca se inventa un valor. Es independiente
/// del cotizador de Persona Natural.
/// </summary>
public static class CotizadorCompaniaCalculator
{
    /// <summary>Máximo guardable de un rubro, de la venta y del total (C-5).</summary>
    public const long MaximoCop = 999_999_999_999;

    private const int MaximoCobrosAdicionales = 200;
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

    /// <summary>Persona jurídica es solo quien tiene NIT; sin tipo de documento cuenta como natural.</summary>
    public static bool EsPersonaJuridica(string? tipoDocumento) =>
        ActorPersonTypes.IsJuridical(ActorPersonTypes.ResolveForDocument(tipoDocumento, declared: null));

    /// <summary>Basta un vendedor natural; null si no hay vendedores.</summary>
    public static bool? HayVendedorNatural(IEnumerable<string?> tiposDocumento) =>
        tiposDocumento.Select(t => (bool?)!EsPersonaJuridica(t)).Max();

    /// <exception cref="CotizacionFueraDeRangoException">La venta, un rubro o el total supera <see cref="MaximoCop"/>.</exception>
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
        var organismoCalculado = organismo.Estado == CotizacionEstados.Calculado;
        var comparendos = CotizadorComparendos.Evaluar(insumos);
        CotizacionRubro[] rubros =
        [
            organismo,
            CalcularRetencion(insumos, venta, avaluo),
            CalcularServicioFlit(insumos),
            CalcularSoat(insumos),
            CalcularComparendos(insumos, comparendos),
        ];

        return new CotizacionCalculada
        {
            AnioTarifas = anio,
            Rubros = rubros,
            TotalCop = Sumar(rubros),
            VentaCop = venta,
            AvaluoCop = avaluo,
            VentaMenorAlAvaluo = venta > 0 && venta < avaluo,
            DesgloseOrganismo = organismoCalculado ? insumos.Organismo.Fila!.Desglose : [],
            Matriz = MarcarCeldaUsada(insumos, organismoCalculado),
            CobrosAdicionales = [.. insumos.Organismo.CobrosAdicionales
                .Where(c => c.ClaseId is null || c.ClaseId == insumos.ClaseCanonicaId)
                .Take(MaximoCobrosAdicionales)],
            CobraImpuestoOSemaforizacion = insumos.Organismo.CobraImpuestoOSemaforizacion,
            TieneComparendos = comparendos.TieneComparendos,
            FuentesComparendos = comparendos.Fuentes,
            Comparendos = comparendos.Comparendos,
        };
    }

    private static CotizacionRubro CalcularOrganismo(CotizacionInsumos insumos)
    {
        var organismo = insumos.Organismo;
        var motivo = MotivoSinClase(insumos)
            ?? (organismo.Id is null ? (organismo.NoHabilitado ? CotizacionMotivos.OrganismoNoHabilitado : CotizacionMotivos.OrganismoNoIdentificado)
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
        if (insumos.VendedorNatural is null)
        {
            return insumos.EsSimulacion
                ? NoDisponible(rubro, CotizacionMotivos.VendedorNoInformado)
                : NoAplica(rubro, CotizacionMotivos.SinVendedor);
        }

        if (insumos.VendedorNatural == false)
            return NoAplica(rubro, CotizacionMotivos.VendedorJuridico);
        if (avaluo is null)
            return NoDisponible(rubro, CotizacionMotivos.AvaluoNoDisponible);
        if (venta is not > 0)
            return NoDisponible(rubro, CotizacionMotivos.VentaNoRegistrada);

        var retencion = UnoPorCiento(Math.Max(venta.Value, avaluo.Value));

        // El avalúo se consulta con los datos que devolvió el RUNT: si son de prueba, la retención también lo es.
        return SegunVehiculoSimulado(Calculado(rubro, retencion), insumos);
    }

    private static CotizacionRubro CalcularServicioFlit(CotizacionInsumos insumos)
    {
        var rubro = Rubro(CotizacionConceptos.ServicioFlit);
        return insumos.ServicioFlit is { ValorCop: >= 0 } tarifa
            ? Calculado(rubro, tarifa.ValorCop, tarifa.Id)
            : NoDisponible(rubro, CotizacionMotivos.ServicioFlitSinTarifa);
    }

    private static CotizacionRubro CalcularSoat(CotizacionInsumos insumos)
    {
        var soat = insumos.Soat;
        var rubro = Rubro(CotizacionConceptos.Soat);

        if (EsIgual(soat.EstadoCheck, "ok"))
            return SegunVehiculoSimulado(NoAplica(rubro, CotizacionMotivos.SoatVigente), insumos);
        if (!EsIgual(soat.EstadoCheck, "fail") || !soat.TieneRegistro)
            return NoDisponible(rubro, CotizacionMotivos.SoatSinVigencia);
        if (MotivoSinClase(insumos) is { } sinClase)
            return NoDisponible(rubro, sinClase);

        return soat.EstadoTarifa switch
        {
            CotizacionSoatTarifaEstado.SinCilindraje => NoDisponible(rubro, CotizacionMotivos.CilindrajeNoDisponible),
            CotizacionSoatTarifaEstado.SinTramo => NoDisponible(rubro, CotizacionMotivos.CilindrajeSinTramo),
            CotizacionSoatTarifaEstado.Disponible when soat.Tarifa is { ValorCop: > 0 } prima =>
                SegunVehiculoSimulado(Calculado(rubro, prima.ValorCop, prima.Id), insumos),
            _ => NoDisponible(rubro, CotizacionMotivos.SoatSinTarifa),
        };
    }

    private static CotizacionRubro CalcularComparendos(CotizacionInsumos insumos, ComparendosEvaluados comparendos)
    {
        var rubro = Rubro(CotizacionConceptos.Comparendos);
        if (comparendos.Motivo is { } motivo && motivo != CotizacionMotivos.SinComparendos)
            return NoDisponible(rubro, motivo);

        rubro = comparendos.Motivo is null
            ? Calculado(rubro, comparendos.SumaCop, aviso: CotizacionTextos.AvisoSinDocumento(comparendos.SinDocumento, insumos.Familia))
            : NoAplica(rubro, CotizacionMotivos.SinComparendos);
        return comparendos.Simulado ? Simulado(rubro, insumos.PermitirSimulado) : rubro;
    }

    private static long Sumar(IEnumerable<CotizacionRubro> rubros)
    {
        // Cada rubro ya está bajo el máximo, así que la suma de cinco no puede desbordar.
        var total = rubros.Sum(r => r.ValorCop ?? 0);
        return total <= MaximoCop ? total : throw new CotizacionFueraDeRangoException();
    }

    private static CotizacionMatriz? MarcarCeldaUsada(CotizacionInsumos insumos, bool organismoCalculado) =>
        insumos.Organismo.Matriz is not { } matriz ? null : matriz with
        {
            Filas = [.. matriz.Filas.Select(fila => fila with
            {
                Celdas = [.. fila.Celdas.Select(celda => celda with
                {
                    Usada = organismoCalculado
                        && fila.TipoTramiteId == insumos.TipoTramiteId
                        && celda.ClaseId == insumos.ClaseCanonicaId,
                })],
            })],
        };

    private static bool EsIgual(string? valor, string esperado) =>
        string.Equals(valor, esperado, StringComparison.OrdinalIgnoreCase);

    /// <summary>1 % al peso más cercano, con la mitad hacia arriba y sin decimales intermedios.</summary>
    private static long UnoPorCiento(long baseCop) => (baseCop + 50) / 100;

    private static long? AvaluoFasecolda(CotizacionInsumos insumos) =>
        insumos.Avaluos.FirstOrDefault(a =>
            EsIgual(a.Source, FuenteFasecolda)
            && EsIgual(a.Status, AvaluoEncontrado)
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
                    : $"{rubro.Aviso} {CotizacionTextos.AvisoConsultaDePrueba}",
            }
            : NoDisponible(rubro, CotizacionMotivos.ConsultaSimulada);

    /// <summary>El rubro sin calcular: da el grupo, la etiqueta y la fuente, que dependen solo del concepto.</summary>
    /// <param name="concepto">De <see cref="CotizacionConceptos"/>.</param>
    public static CotizacionRubro Rubro(string concepto)
    {
        var (grupo, etiqueta, fuente) = concepto switch
        {
            CotizacionConceptos.Organismo =>
                (CotizacionGrupos.CostoTramite, CotizacionTextos.RubroOrganismo, CotizacionTextos.FuenteOrganismo),
            CotizacionConceptos.Retencion =>
                (CotizacionGrupos.CostoTramite, CotizacionTextos.RubroRetencion, CotizacionTextos.FuenteRetencion),
            CotizacionConceptos.ServicioFlit =>
                (CotizacionGrupos.CostoTramite, CotizacionTextos.RubroServicioFlit, CotizacionTextos.FuenteServicioFlit),
            CotizacionConceptos.Soat =>
                (CotizacionGrupos.HabilitarTramite, CotizacionTextos.RubroSoat, CotizacionTextos.FuenteSoat),
            CotizacionConceptos.Comparendos =>
                (CotizacionGrupos.HabilitarTramite, CotizacionTextos.RubroComparendos, CotizacionTextos.FuenteComparendos),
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
