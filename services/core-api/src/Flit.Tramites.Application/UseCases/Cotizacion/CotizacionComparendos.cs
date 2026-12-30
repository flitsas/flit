using System.Diagnostics;
using System.Text.Json;
using Flit.Tramites.Application.UseCases.Consultations;
using Flit.Tramites.Domain.Certifications;
using Flit.Tramites.Domain.Tramites.Cotizacion;
using Microsoft.Extensions.Logging;

namespace Flit.Tramites.Application.UseCases.Cotizacion;

/// <summary>
/// Consulta los comparendos del vehículo y de cada comprador y vendedor (contrato F4a §3.4). Un fallo queda en su
/// consulta y no detiene a las demás. No usa la base de datos: corre en paralelo con el avalúo.
/// </summary>
public sealed class CotizacionComparendos(IConsultationProviderRegistry proveedores, ILogger<CotizacionComparendos> logger)
{
    private const int MaximoALaVez = 5;

    /// <param name="fuenteMultas">Fuente configurada por la empresa para las personas; la placa siempre va por Verifik.</param>
    /// <param name="plazo">Tope para todas las consultas juntas; ya incluye a <paramref name="cliente"/>.</param>
    /// <param name="cliente">Si lo cancela quien llama, se propaga en vez de contarse como fallo.</param>
    public async Task<CotizacionComparendosInsumo> ConsultarAsync(
        CotizacionSolicitud solicitud, string? placa, string? fuenteMultas, CancellationToken plazo, CancellationToken cliente)
    {
        ArgumentNullException.ThrowIfNull(solicitud);

        var pedidos = new List<Pedido>();
        if (placa is not null)
        {
            pedidos.Add(new Pedido(
                [ComparendosRol.Vehiculo], FinesProviderResolver.VerifikSimit,
                new Dictionary<string, string?> { [CotizacionCampos.Placa] = placa }));
        }

        pedidos.AddRange(solicitud.Compradores.Select(d => (Rol: ComparendosRol.Comprador, Documento: d))
            .Concat(solicitud.Vendedores.Select(d => (Rol: ComparendosRol.Vendedor, Documento: d)))
            .Where(p => p.Documento.Completo)
            .GroupBy(p => Clave(p.Documento))
            .Select(g =>
            {
                var documento = g.First().Documento;
                var tipo = documento.Tipo!.Trim();
                return new Pedido(
                    [.. g.Select(p => p.Rol).Distinct()],
                    FinesProviderResolver.Resolve(fuenteMultas, !CotizadorCompaniaCalculator.EsPersonaJuridica(tipo)),
                    new Dictionary<string, string?>
                    {
                        [CotizacionCampos.TipoDocumentoPropietario] = tipo,
                        [CotizacionCampos.NumeroDocumentoPropietario] = documento.Numero!.Trim(),
                    });
            }));

        using var turnos = new SemaphoreSlim(MaximoALaVez);
        var consultas = await Task.WhenAll(pedidos.Select(p => ConsultarUnaAsync(solicitud, p, turnos, plazo, cliente))).ConfigureAwait(false);
        return Insumo(solicitud, placa, inhabilitados: false, consultas);
    }

    /// <summary>La empresa los inhabilitó para ese organismo: no se consulta ni la placa (CF-8).</summary>
    public static CotizacionComparendosInsumo SinConsultar(CotizacionSolicitud solicitud, string? placa) =>
        Insumo(solicitud, placa, inhabilitados: true, []);

    private static CotizacionComparendosInsumo Insumo(
        CotizacionSolicitud solicitud, string? placa, bool inhabilitados, IReadOnlyList<ComparendosConsulta> consultas) => new()
        {
            Inhabilitados = inhabilitados,
            TienePlaca = placa is not null,
            Compradores = PersonasDistintas(solicitud.Compradores),
            Vendedores = PersonasDistintas(solicitud.Vendedores),
            Consultas = consultas,
        };

    private async Task<ComparendosConsulta> ConsultarUnaAsync(
        CotizacionSolicitud solicitud, Pedido pedido, SemaphoreSlim turnos, CancellationToken plazo, CancellationToken cliente)
    {
        var nombre = $"comparendos_{string.Join('_', pedido.Roles)}";
        var reloj = Stopwatch.StartNew();
        var conTurno = false;
        try
        {
            await turnos.WaitAsync(plazo).ConfigureAwait(false);
            conTurno = true;
            var proveedor = proveedores.Resolve(pedido.Proveedor) ?? throw new InvalidOperationException("Proveedor de comparendos sin registrar.");
            var resultado = await proveedor.ConsultAsync(
                new ConsultationContext(solicitud.TramiteId ?? Guid.Empty, solicitud.TenantId, pedido.Proveedor, pedido.Datos), plazo).ConfigureAwait(false);
            cliente.ThrowIfCancellationRequested();

            var multas = resultado.Checks.FirstOrDefault(c => c.Key == FinesCheckFactory.KeyMultas);
            var estado = SinSeccionDeMultas(resultado.RawPayload) ? null : multas?.Status;
            CotizacionLog.Consulta(logger, solicitud.TramiteId, solicitud.TenantId, nombre, estado ?? "sin_respuesta", reloj.ElapsedMilliseconds);
            return new ComparendosConsulta(
                pedido.Roles, estado, resultado.Simulado,
                multas?.Details?.Select(d => new ComparendoReportado(d.Numero, d.Valor)).ToList());
        }
#pragma warning disable CA1031 // El fallo de una consulta deja el rubro no disponible; no tumba la cotización.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            cliente.ThrowIfCancellationRequested();
            CotizacionLog.ConsultaFallida(logger, solicitud.TramiteId, solicitud.TenantId, nombre, ex.GetType().Name, reloj.ElapsedMilliseconds);
            return new ComparendosConsulta(pedido.Roles, EstadoMultas: null, Simulada: false, Comparendos: null);
        }
        finally
        {
            if (conTurno)
                turnos.Release();
        }
    }

    /// <summary>Una persona sin documento completo cuenta como esperada: no se puede afirmar que no tenga comparendos.</summary>
    private static int PersonasDistintas(IReadOnlyList<CotizacionDocumento> personas) =>
        personas.Count(p => !p.Completo) + personas.Where(p => p.Completo).Select(Clave).Distinct().Count();

    private static (string Tipo, string Numero) Clave(CotizacionDocumento documento) => (Normal(documento.Tipo!), Normal(documento.Numero!));

    private static string Normal(string valor) => string.Concat(valor.Where(char.IsLetterOrDigit)).ToUpperInvariant();

    /// <summary>
    /// La lectura compartida de Verifik toma una sección «multas» ausente como «sin multas». Los gates dependen de eso,
    /// así que aquí se mira la respuesta original. Sin ella, o sin datos (404), vale lo que dijo la lectura.
    /// </summary>
    private static bool SinSeccionDeMultas(RawProviderPayload? respuesta)
    {
        if (respuesta?.ProviderKey != FinesProviderResolver.VerifikSimit)
            return false;

        try
        {
            using var json = JsonDocument.Parse(respuesta.PayloadJson);
            var datos = Seccion(json.RootElement, "data") ?? Seccion(Seccion(Seccion(json.RootElement, "value"), "value"), "data");
            return datos is { ValueKind: JsonValueKind.Object } && Seccion(datos, "multas") is not { ValueKind: JsonValueKind.Array };
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static JsonElement? Seccion(JsonElement? padre, string nombre) =>
        padre is { ValueKind: JsonValueKind.Object } objeto
            ? objeto.EnumerateObject()
                .Where(p => string.Equals(p.Name, nombre, StringComparison.OrdinalIgnoreCase))
                .Select(p => (JsonElement?)p.Value)
                .FirstOrDefault()
            : null;

    /// <summary>Lleva la placa o el documento: no es un record para que su texto no los muestre.</summary>
    private sealed class Pedido(IReadOnlyList<ComparendosRol> roles, string proveedor, IReadOnlyDictionary<string, string?> datos)
    {
        public IReadOnlyList<ComparendosRol> Roles { get; } = roles;

        public string Proveedor { get; } = proveedor;

        public IReadOnlyDictionary<string, string?> Datos { get; } = datos;
    }
}
