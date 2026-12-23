using System.Globalization;
using Flit.Impuestos.Api.Infraestructura.Excel;
using Flit.Impuestos.Api.Modulos.Carga;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Libro;
using Flit.Impuestos.Domain.Liquidaciones;
using Microsoft.EntityFrameworkCore;

namespace Flit.Impuestos.Api.Modulos.Libro;

/// <summary>Cuerpo de <c>POST /gerencial/obligaciones/{id}/pagos</c> (<c>PagoEntrada</c>).</summary>
public sealed record PagoEntradaDto(DateOnly? Fecha, decimal? Monto, string? Referencia);

/// <summary><c>PagoObligacion</c> del contrato; <c>Anulado</c> dice si una fila ANULACION posterior apunta a este pago (D21).</summary>
public sealed record PagoObligacionDto(
    Guid Id, Guid ObligacionId, DateOnly Fecha, decimal Monto, string? Referencia, string Origen, Guid? AnulaId, bool Anulado, string? RegistradoPor,
    DateTimeOffset RegistradoEn);

public sealed record FilaPagoValidaDto(int Fila, string Placa, int Vigencia, DateOnly Fecha, decimal Monto, string? Referencia);

public sealed record FilaPagoRechazadaDto(int Fila, string? Placa, string Motivo);

/// <summary><c>AnalisisImportacionPagos</c> del contrato.</summary>
public sealed record AnalisisImportacionPagosDto(IReadOnlyList<FilaPagoValidaDto> Validas, IReadOnlyList<FilaPagoRechazadaDto> Rechazadas, int Registradas);

/// <summary>
/// Pagos de obligaciones (HU #14959 E8, D1): a mano o por importación de Excel (<c>placa, vigencia, fecha, monto, referencia</c>).
/// Un pago registrado deja la obligación PAGADA con fuente MANUAL o IMPORTACION (prima sobre el portal y el inferido) y guarda la foto
/// previa; anular agrega una fila ANULACION y, si no queda otro pago registrado, restaura esa foto. Solo se agregan filas.
/// </summary>
/// <example>
/// <code>
/// var pago = await servicio.RegistrarAsync(empresa, obligacionId, new PagoEntradaDto(new DateOnly(2026, 4, 15), 900_000m, null), FuentesPago.Manual, "Ana", ct);
/// </code>
/// </example>
public sealed class ServicioPagos(AlmacenCredenciales almacen, TimeProvider reloj)
{
    public const string ObligacionNoEncontrada = "OBLIGACION_NO_ENCONTRADA";
    public const string PagoNoEncontrado = "PAGO_NO_ENCONTRADO";
    public const string MontoInvalido = "PAGO_MONTO_INVALIDO";
    public const string FechaInvalida = "PAGO_FECHA_INVALIDA";
    public const string NoAnulable = "PAGO_NO_ANULABLE";
    public const int MaximoFilas = 20_000;
    public const string PagoDuplicado = "PAGO_DUPLICADO";

    public static readonly string[] Columnas = ["placa", "vigencia", "fecha", "monto", "referencia"];
    private static readonly string[] FormatosFecha = ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy"];

    public async Task<PagoObligacionDto> RegistrarAsync(Guid empresa, Guid obligacionId, PagoEntradaDto entrada, string origen, string? actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entrada);
        if (entrada.Monto is not { } monto || monto < 0)
            throw new ReglaException(MontoInvalido, "El monto del pago no es válido.", StatusCodes.Status422UnprocessableEntity);
        if (entrada.Fecha is not { } fecha || fecha > Hoy())
            throw new ReglaException(FechaInvalida, "La fecha del pago no es válida.", StatusCodes.Status422UnprocessableEntity);
        await using var db = almacen.ContextoDe(empresa);
        var o = await db.Set<ObligacionFiscal>().SingleOrDefaultAsync(x => x.Id == obligacionId, ct).ConfigureAwait(false)
            ?? throw new ReglaException(ObligacionNoEncontrada, "La vigencia no existe en el libro.", StatusCodes.Status404NotFound);
        var pago = Aplicar(db, o, fecha, monto, Recortar(entrada.Referencia), origen, actor);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Dto(pago);
    }

    /// <summary>
    /// Historial de pagos de una obligación (D21): todas sus filas, incluidas las ANULACION, de la más reciente a la más antigua, con
    /// <c>Anulado</c> en los pagos que alguna anulación revirtió. Una obligación de otra compañía no existe para el contexto de
    /// <paramref name="empresa"/>: 404 <c>OBLIGACION_NO_ENCONTRADA</c>.
    /// </summary>
    public async Task<IReadOnlyList<PagoObligacionDto>> ListarAsync(Guid empresa, Guid obligacionId, CancellationToken ct)
    {
        await using var db = almacen.ContextoDe(empresa);
        if (!await db.Set<ObligacionFiscal>().AsNoTracking().AnyAsync(x => x.Id == obligacionId, ct).ConfigureAwait(false))
            throw new ReglaException(ObligacionNoEncontrada, "La vigencia no existe en el libro.", StatusCodes.Status404NotFound);
        var pagos = await db.Set<PagoObligacion>().AsNoTracking().Where(p => p.ObligacionId == obligacionId)
            .OrderByDescending(p => p.RegistradoEn).ThenByDescending(p => p.Id).ToListAsync(ct).ConfigureAwait(false);
        var anulados = pagos.Where(p => p.AnulaId is not null).Select(p => p.AnulaId!.Value).ToHashSet();
        return [.. pagos.Select(p => Dto(p, anulados.Contains(p.Id)))];
    }

    public async Task<PagoObligacionDto> AnularAsync(Guid empresa, Guid pagoId, string? actor, CancellationToken ct)
    {
        await using var db = almacen.ContextoDe(empresa);
        var pago = await db.Set<PagoObligacion>().SingleOrDefaultAsync(p => p.Id == pagoId, ct).ConfigureAwait(false)
            ?? throw new ReglaException(PagoNoEncontrado, "El pago no existe.", StatusCodes.Status404NotFound);
        var pagos = await db.Set<PagoObligacion>().Where(p => p.ObligacionId == pago.ObligacionId).ToListAsync(ct).ConfigureAwait(false);
        var anulados = pagos.Where(p => p.AnulaId is not null).Select(p => p.AnulaId!.Value).ToHashSet();
        if (!FuentesPago.EsRegistrada(pago.Origen) || anulados.Contains(pago.Id))
            throw new ReglaException(NoAnulable, "Este pago no se puede anular.", StatusCodes.Status409Conflict);
        var o = await db.Set<ObligacionFiscal>().SingleAsync(x => x.Id == pago.ObligacionId, ct).ConfigureAwait(false);
        var ahora = reloj.GetUtcNow();
        var anulacion = new PagoObligacion
        {
            TenantId = empresa, ObligacionId = o.Id, FechaPago = pago.FechaPago, Monto = pago.Monto, Origen = PagoObligacion.OrigenAnulacion,
            AnulaId = pago.Id, RegistradoPor = actor, RegistradoEn = ahora,
        };
        db.Add(anulacion);
        anulados.Add(pago.Id);
        var vigentes = pagos.Where(p => FuentesPago.EsRegistrada(p.Origen) && !anulados.Contains(p.Id)).OrderBy(p => p.RegistradoEn).ToList();
        if (vigentes.Count > 0)
        {
            o.ValorPagado = vigentes.Sum(p => p.Monto);
            o.FechaPago = vigentes.Max(p => p.FechaPago);
            o.PagoFuente = vigentes[^1].Origen;
        }
        else
        {
            // Sin otro pago registrado: vuelve la foto anterior al primer pago registrado.
            var primero = pagos.Where(p => FuentesPago.EsRegistrada(p.Origen)).OrderBy(p => p.RegistradoEn).First();
            o.Estado = primero.EstadoAnterior ?? EstadosObligacion.Abierta;
            o.CierreRegla = primero.ReglaAnterior;
            o.ValorPagado = primero.ValorAnterior;
            o.FechaPago = primero.FechaAnterior;
            o.PagoFuente = primero.FuenteAnterior;
        }

        o.ActualizadoEn = ahora;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return Dto(anulacion);
    }

    /// <summary>Analiza el archivo; con <paramref name="registrar"/> guarda las válidas con origen IMPORTACION.</summary>
    public async Task<AnalisisImportacionPagosDto> ImportarAsync(Guid empresa, ArchivoCarga archivo, bool registrar, string? actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(archivo);
        var tabla = LectorXlsx.Leer(archivo.Contenido, MaximoFilas + 1) ?? throw ErroresCarga.Formato();
        var indice = Columnas.Select(c => IndiceDe(tabla.Encabezados, c)).ToArray();
        await using var db = almacen.ContextoDe(empresa);
        var placas = await db.Set<PlacaCompania>().AsNoTracking().Select(p => new { p.Id, p.Placa }).ToDictionaryAsync(p => p.Placa, p => p.Id, ct).ConfigureAwait(false);
        var obligaciones = await db.Set<ObligacionFiscal>().ToListAsync(ct).ConfigureAwait(false);
        var vistos = await PagosVigentesAsync(db, ct).ConfigureAwait(false);
        var validas = new List<FilaPagoValidaDto>();
        var rechazadas = new List<FilaPagoRechazadaDto>();
        var hoy = Hoy();
        foreach (var fila in tabla.Filas)
        {
            string? Celda(int i) => indice[i] is >= 0 and var c && c < fila.Celdas.Count ? fila.Celdas[c]?.Trim() : null;
            var textoPlaca = Celda(0);
            if (string.IsNullOrEmpty(textoPlaca) || string.IsNullOrEmpty(Celda(1)) || string.IsNullOrEmpty(Celda(2)) || string.IsNullOrEmpty(Celda(3)))
            {
                rechazadas.Add(new(fila.Numero, textoPlaca, "FILA_INCOMPLETA"));
                continue;
            }

            if (!Placa.TryNormalizar(textoPlaca, out var placa) || !placas.TryGetValue(placa, out var placaId))
            {
                rechazadas.Add(new(fila.Numero, textoPlaca, "PLACA_INEXISTENTE"));
                continue;
            }

            if (!int.TryParse(Celda(1), NumberStyles.None, CultureInfo.InvariantCulture, out var vigencia)
                || obligaciones.FirstOrDefault(o => o.PlacaCompaniaId == placaId && o.Vigencia == vigencia) is not { } obligacion)
            {
                rechazadas.Add(new(fila.Numero, placa, "VIGENCIA_SIN_OBLIGACION"));
                continue;
            }

            if (Fecha(Celda(2)) is not { } fecha || fecha > hoy)
            {
                rechazadas.Add(new(fila.Numero, placa, "FECHA_INVALIDA"));
                continue;
            }

            if (!decimal.TryParse(Celda(3), NumberStyles.Number, CultureInfo.InvariantCulture, out var monto) || monto < 0)
            {
                rechazadas.Add(new(fila.Numero, placa, "MONTO_INVALIDO"));
                continue;
            }

            var referencia = Recortar(Celda(4));
            if (!vistos.Add(new ClavePago(obligacion.Id, referencia, fecha, monto)))
            {
                // C9: el mismo pago (obligación, referencia, fecha, monto) ya está registrado o viene repetido en el archivo.
                rechazadas.Add(new(fila.Numero, placa, PagoDuplicado));
                continue;
            }

            validas.Add(new(fila.Numero, placa, vigencia, fecha, monto, referencia));
        }

        var registradas = 0;
        if (registrar)
        {
            foreach (var v in validas)
            {
                var o = obligaciones.Single(x => x.PlacaCompaniaId == placas[v.Placa] && x.Vigencia == v.Vigencia);
                Aplicar(db, o, v.Fecha, v.Monto, v.Referencia, FuentesPago.Importacion, actor);
                registradas++;
            }

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        return new AnalisisImportacionPagosDto(validas, rechazadas, registradas);
    }

    private PagoObligacion Aplicar(ImpuestosDb db, ObligacionFiscal o, DateOnly fecha, decimal monto, string? referencia, string origen, string? actor)
    {
        var ahora = reloj.GetUtcNow();
        var pago = new PagoObligacion
        {
            TenantId = o.TenantId, ObligacionId = o.Id, FechaPago = fecha, Monto = monto, Referencia = referencia, Origen = origen,
            RegistradoPor = actor, RegistradoEn = ahora, EstadoAnterior = o.Estado, ReglaAnterior = o.CierreRegla, ValorAnterior = o.ValorPagado,
            FechaAnterior = o.FechaPago, FuenteAnterior = o.PagoFuente,
        };
        db.Add(pago);
        var previo = FuentesPago.EsRegistrada(o.PagoFuente) ? o.ValorPagado ?? 0m : 0m;
        if (o.Estado != EstadosObligacion.Pagada)
            o.CierreRegla = ReglasCierre.PagoManual;
        o.Estado = EstadosObligacion.Pagada;
        o.ValorPagado = previo + monto;
        o.FechaPago = o.FechaPago is { } f && FuentesPago.EsRegistrada(o.PagoFuente) && f > fecha ? f : fecha;
        o.PagoFuente = origen;
        o.CierreDetectadoEn ??= ahora;
        o.ActualizadoEn = ahora;
        return pago;
    }

    /// <summary>Pagos registrados (manual o importación) que no están anulados, por (obligación, referencia, fecha, monto).</summary>
    private static async Task<HashSet<ClavePago>> PagosVigentesAsync(ImpuestosDb db, CancellationToken ct)
    {
        var pagos = await db.Set<PagoObligacion>().AsNoTracking()
            .Select(p => new { p.Id, p.ObligacionId, p.Referencia, p.FechaPago, p.Monto, p.Origen, p.AnulaId }).ToListAsync(ct).ConfigureAwait(false);
        var anulados = pagos.Where(p => p.AnulaId is not null).Select(p => p.AnulaId!.Value).ToHashSet();
        return [.. pagos.Where(p => FuentesPago.EsRegistrada(p.Origen) && !anulados.Contains(p.Id))
            .Select(p => new ClavePago(p.ObligacionId, p.Referencia, p.FechaPago, p.Monto))];
    }

    private readonly record struct ClavePago(Guid Obligacion, string? Referencia, DateOnly Fecha, decimal Monto);

    private DateOnly Hoy() => DateOnly.FromDateTime(reloj.GetUtcNow().ToOffset(TimeSpan.FromHours(-5)).DateTime);

    private static DateOnly? Fecha(string? texto)
    {
        if (DateOnly.TryParseExact(texto, FormatosFecha, CultureInfo.InvariantCulture, DateTimeStyles.None, out var f))
            return f;
        // Fecha guardada como número de serie de Excel.
        return double.TryParse(texto, NumberStyles.Float, CultureInfo.InvariantCulture, out var serie) && serie is > 1 and < 2_958_465
            ? DateOnly.FromDateTime(DateTime.FromOADate(serie))
            : null;
    }

    private static int IndiceDe(IReadOnlyList<string?> encabezados, string columna)
    {
        for (var i = 0; i < encabezados.Count; i++)
        {
            if (string.Equals(encabezados[i]?.Trim(), columna, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    private static string? Recortar(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim().Length <= 80 ? texto.Trim() : texto.Trim()[..80];

    internal static PagoObligacionDto Dto(PagoObligacion p, bool anulado = false) =>
        new(p.Id, p.ObligacionId, p.FechaPago, p.Monto, p.Referencia, p.Origen, p.AnulaId, anulado, p.RegistradoPor, p.RegistradoEn);
}
