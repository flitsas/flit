using System.Globalization;
using System.Text.Json;
using Flit.Tramites.Application.UseCases.Consultations;

namespace Flit.Infrastructure.Consultations.Brain;

/// <summary>
/// Contrato SIMIT de Brain (<c>person_simit</c> / <c>vehicle_simit</c>) → <see cref="ConsultationResult"/>, con las mismas
/// reglas que <see cref="VerifikSimitResultMapper"/>: un comparendo está pendiente si su <c>status</c> es «Pendiente» o su
/// <c>portfolioStatus</c> es «Pendiente de pago»; «Pendiente Curso» no cuenta. Los checks salen de
/// <see cref="FinesCheckFactory"/>, así que el gate de radicación no distingue si la consulta pasó por Brain.
/// Nunca lanza; robusto ante nulos.
/// </summary>
internal static class BrainSimitResultMapper
{
    private const string EstadoPendiente = "Pendiente";
    private const string CarteraPendiente = "Pendiente de pago";

    public static ConsultationResult Map(string provider, JsonElement? data)
    {
        var d = data is { ValueKind: JsonValueKind.Object } o ? o : (JsonElement?)null;
        var checks = new List<ConsultationCheck>
        {
            d is null ? FinesCheckFactory.SinDatos(provider, FinesCheckFactory.KeyMultas, FinesCheckFactory.LabelMultas) : Multas(provider, d.Value),
            d is null ? FinesCheckFactory.SinDatos(provider, FinesCheckFactory.KeyAcuerdos, FinesCheckFactory.LabelAcuerdos) : Acuerdos(provider, d.Value),
        };
        return new ConsultationResult(provider, FinesCheckFactory.ComputeOverall(checks), checks, []);
    }

    private static ConsultationCheck Multas(string provider, JsonElement data)
    {
        var pendientes = Items(data, "fines").Where(EsPendiente).ToList();
        var total = pendientes.Sum(f => Number(f, "amountToPay") ?? 0);
        return FinesCheckFactory.Multas(provider, pendientes.Count, total, pendientes.Select(ToFineDetail).ToList());
    }

    private static ConsultationCheck Acuerdos(string provider, JsonElement data)
    {
        var acuerdos = Items(data, "paymentAgreements").ToList();
        return FinesCheckFactory.Acuerdos(provider, acuerdos.Count, acuerdos.Sum(a => Number(a, "pendingAmount") ?? 0));
    }

    private static bool EsPendiente(JsonElement f) =>
        string.Equals(Text(f, "status"), EstadoPendiente, StringComparison.OrdinalIgnoreCase)
        || string.Equals(Text(f, "portfolioStatus"), CarteraPendiente, StringComparison.OrdinalIgnoreCase);

    /// <summary>Solo datos del comparendo, nunca los del infractor (PII / Habeas Data), igual que con Verifik.</summary>
    private static FineDetail ToFineDetail(JsonElement f)
    {
        var estado = Text(f, "status");
        return new FineDetail(
            Text(f, "ticketNumber"),
            Fecha(Text(f, "ticketDate")),
            Number(f, "amountToPay") ?? Number(f, "amount"),
            Text(f, "transitAuthority"),
            string.IsNullOrWhiteSpace(estado) ? Text(f, "portfolioStatus") : estado,
            Infracciones(f));
    }

    private static string? Infracciones(JsonElement f)
    {
        var textos = Items(f, "infractions")
            .Select(i => Text(i, "description") is { Length: > 0 } d && !string.IsNullOrWhiteSpace(d) ? d : Text(i, "code"))
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .ToList();
        return textos.Count == 0 ? null : string.Join("; ", textos);
    }

    /// <summary>Brain entrega fechas ISO; FLIT muestra «dd/MM/yyyy», como venía de Verifik.</summary>
    private static string? Fecha(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        return DateTime.TryParse(valor, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var f)
            ? f.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : valor;
    }

    private static JsonElement[] Items(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array ? [.. arr.EnumerateArray()] : [];

    private static string? Text(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null
            ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText()
            : null;

    private static decimal? Number(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var n)) return n;
        return v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var s) ? s : null;
    }
}
