using System.Text.RegularExpressions;
using Flit.Comparendos.Api.Modulos.Bandeja;
using Flit.Comparendos.Api.Modulos.Reportes;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Microsoft.EntityFrameworkCore;

namespace Flit.Comparendos.Api.Infraestructura.Pdf.InformeGerencial;

/// <summary>
/// Arma el informe gerencial de UNA empresa con el mismo alcance que la pantalla de Reportes: cada cifra sale del mismo método de
/// <see cref="ServicioReportes"/> que pinta la pantalla (regla «cifra = pantalla»). Las consultas van en serie porque comparten el
/// DbContext. Lo usan la descarga (<c>GET /reportes/informe-gerencial.pdf</c>) y el cierre semanal y mensual.
/// </summary>
public sealed partial class InformeGerencialServicio(ComparendosDb db, ServicioReportes reportes, ConsultaBandeja bandeja, Reloj reloj)
{
    public async Task<(byte[] Pdf, string Archivo)> GenerarAsync(Alcance a, CancellationToken ct)
    {
        var datos = await LeerAsync(a, ct).ConfigureAwait(false);
        var pdf = new InformeGerencialPdfGenerador().Generar(InformeGerencialConstructor.Construir(datos));
        return (pdf, NombreArchivo(datos.Empresa, a.Desde, a.Hasta));
    }

    internal async Task<InformeGerencialDatos> LeerAsync(Alcance a, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(a);
        // El informe es de una empresa: el SuperAdmin con «todas» no llega aquí (400 EMPRESA_REQUERIDA en el endpoint).
        var tenant = a.Tenant ?? throw new ReglaException("EMPRESA_REQUERIDA", "Elige una empresa para generar el informe gerencial.", StatusCodes.Status400BadRequest);
        var empresa = await db.ConfiguracionesEmpresa.AsNoTracking().Where(e => e.TenantId == tenant)
            .Select(e => new { e.EmpresaNombre, e.ConjuntoPlantillas }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        string? nit = null;
        if (a.Nit is { } nitId)
        {
            // Soft-delete (IdentificacionMonitoreada.EliminadoEn / HU #14767) no está en release:
            // cherry-pick de reportería gerencial (#1198/#1279) trajo el filtro sin la propiedad ni la migración.
            // En PDN/release no hay baja lógica de NIT; equivalencia segura = filtrar por Id + TenantId.
            var n = await db.IdentificacionesMonitoreadas.AsNoTracking().Where(i => i.Id == nitId && i.TenantId == tenant)
                .Select(i => new { i.NombreTitular, i.NumeroBase, i.DigitoVerificacion }).FirstOrDefaultAsync(ct).ConfigureAwait(false)
                ?? throw new ReglaException("NIT_INVALIDO", "El NIT elegido no pertenece a la empresa.", StatusCodes.Status400BadRequest);
            var numero = n.DigitoVerificacion is { } dv ? $"NIT {n.NumeroBase}-{dv}" : $"NIT {n.NumeroBase}";
            var titular = Modulos.Plantillas.Formato.NombrePropio(n.NombreTitular);
            // Si el titular es la misma empresa no se repite el nombre: basta el número.
            nit = string.IsNullOrWhiteSpace(titular) || string.Equals(titular, empresa?.EmpresaNombre?.Trim(), StringComparison.OrdinalIgnoreCase) ? numero : $"{titular} ({numero})";
        }

        // Dos bases, como la pantalla (REX, bloqueante 1): la cartera es «a hoy» (lo pendiente, sin mirar el periodo: Inicio y Gestión
        // sin fechas) y lo que ocurre en el tiempo (DP del periodo y la serie que termina en «hasta») usa el periodo. Sin esto, un cierre
        // semanal decía «500 pendientes» en la portada y «Ningún vehículo tiene comparendos pendientes» en las tablas.
        var aHoy = ServicioReportes.SinPeriodo(a.Tenant, a.Nit);
        var kpis = await reportes.KpisAsync(a, ct).ConfigureAwait(false);
        var dinero = await reportes.DineroAsync(a, bandeja, ct).ConfigureAwait(false);
        var operacion = await reportes.OperacionAsync(aHoy, conValores: true, bandeja, ct).ConfigureAwait(false);
        var dp = await reportes.DpAsync(a, consolidado: false, ct).ConfigureAwait(false);
        var hallazgos = await reportes.HallazgosAsync(a, bandeja, ct).ConfigureAwait(false);
        var cartera = await reportes.CarteraAsync(a, bandeja, ct).ConfigureAwait(false);
        var serie = await reportes.SerieInfraccionAsync(a, ct).ConfigureAwait(false);
        var operacionGerente = await reportes.OperacionGerenteAsync(aHoy, ct).ConfigureAwait(false);
        var dpGerente = await reportes.DpGerenteAsync(a, ct).ConfigureAwait(false);
        var vehiculos = await reportes.VehiculosAsync(aHoy, 1, ct).ConfigureAwait(false);

        return new InformeGerencialDatos(
            string.IsNullOrWhiteSpace(empresa?.EmpresaNombre) ? "La empresa" : empresa.EmpresaNombre.Trim(),
            nit, a.Desde, a.Hasta, reloj.Ahora, empresa?.ConjuntoPlantillas ?? ConjuntoPlantillas.Flit,
            kpis, dinero, operacion, dp, hallazgos, cartera, serie, operacionGerente, dpGerente, vehiculos);
    }

    /// <summary>
    /// «informe-gerencial-renting-colombia-sas-2026-11-01-2026-11-30.pdf»: solo minúsculas sin tildes, números y guiones (va en la
    /// cabecera Content-Disposition y como adjunto de correo).
    /// </summary>
    public static string NombreArchivo(string empresa, DateOnly desde, DateOnly hasta)
    {
        // El runtime corre en modo de globalización invariante: Normalize no separa las tildes, así que se cambian a mano.
        var sinTildes = new string(empresa.ToLowerInvariant().Select(ch => ch switch
        {
            'á' or 'à' or 'ä' or 'â' => 'a',
            'é' or 'è' or 'ë' or 'ê' => 'e',
            'í' or 'ì' or 'ï' or 'î' => 'i',
            'ó' or 'ò' or 'ö' or 'ô' => 'o',
            'ú' or 'ù' or 'ü' or 'û' => 'u',
            'ñ' => 'n',
            _ => ch,
        }).ToArray());
        var limpio = NoPermitido().Replace(sinTildes, "-").Trim('-');
        if (limpio.Length > 60)
            limpio = limpio[..60].TrimEnd('-');
        return $"informe-gerencial-{(limpio.Length == 0 ? "empresa" : limpio)}-{desde:yyyy-MM-dd}-{hasta:yyyy-MM-dd}.pdf";
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NoPermitido();
}
