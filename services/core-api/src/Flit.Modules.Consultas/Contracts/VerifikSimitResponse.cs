using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Flit.Tramites.Application.UseCases.Consultations;

/// <summary>
/// DTOs para la respuesta SIMIT de Verifik (§3.5 por documento / §3.6 por placa).
/// Ambos endpoints comparten estructura. El envoltorio real es value.value.data
/// (doble anidamiento — quirk documentado del proveedor).
/// Todos los campos numéricos de multas vienen como number (no string).
/// </summary>
public sealed class VerifikSimitResponse
{
    [JsonPropertyName("value")]
    public VerifikSimitValueOuter? Value { get; set; }

    // La API viva de Verifik entrega el envoltorio PLANO { data, signature, id } (verificado contra
    // HTTP 200 real por documento), no el doble anidado value.value.data que documentaba §3.5. El
    // mapper acepta ambos (data del top como fallback) para no romper ni con el doc ni con la realidad.
    [JsonPropertyName("data")]
    public VerifikSimitData? Data { get; set; }
}

public sealed class VerifikSimitValueOuter
{
    [JsonPropertyName("value")]
    public VerifikSimitValueInner? Value { get; set; }
}

public sealed class VerifikSimitValueInner
{
    [JsonPropertyName("data")]
    public VerifikSimitData? Data { get; set; }
}

public sealed class VerifikSimitData
{
    [JsonPropertyName("multas")]
    public List<VerifikSimitMulta>? Multas { get; set; }

    [JsonPropertyName("cursos")]
    public List<VerifikSimitCurso>? Cursos { get; set; }

    // Frente 7 (épica #15065): el paquete trae también «comparendos» y «resoluciones». Nadie las había visto con datos
    // (en todas las muestras llegan vacías), así que se leen como JSON crudo y las lee core-consultas con tolerancia:
    // una forma inesperada nunca debe tumbar la consulta de Trámites ni la de multas.
    [JsonPropertyName("comparendos")]
    public JsonElement? Comparendos { get; set; }

    [JsonPropertyName("resoluciones")]
    public JsonElement? Resoluciones { get; set; }

    [JsonPropertyName("acuerdosPago")]
    public List<VerifikSimitAcuerdoPago>? AcuerdosPago { get; set; }

    [JsonPropertyName("totalMultasPagar")]
    public decimal? TotalMultasPagar { get; set; }

    [JsonPropertyName("cantMultasPagar")]
    public int? CantMultasPagar { get; set; }

    [JsonPropertyName("totalAcuerdosPagar")]
    public decimal? TotalAcuerdosPagar { get; set; }

    [JsonPropertyName("cantAcuerdosPagar")]
    public int? CantAcuerdosPagar { get; set; }
}

public sealed class VerifikSimitMulta
{
    [JsonPropertyName("infractor")]
    public VerifikSimitInfractor? Infractor { get; set; }

    [JsonPropertyName("valor")]
    public decimal? Valor { get; set; }

    [JsonPropertyName("placa")]
    public string? Placa { get; set; }

    [JsonPropertyName("infracciones")]
    public List<VerifikSimitInfraccion>? Infracciones { get; set; }

    [JsonPropertyName("valorPagar")]
    public decimal? ValorPagar { get; set; }

    [JsonPropertyName("departamento")]
    public string? Departamento { get; set; }

    [JsonPropertyName("organismoTransito")]
    public string? OrganismoTransito { get; set; }

    [JsonPropertyName("fechaComparendo")]
    public string? FechaComparendo { get; set; }

    [JsonPropertyName("fechaResolucion")]
    public string? FechaResolucion { get; set; }

    [JsonPropertyName("numeroComparendo")]
    public string? NumeroComparendo { get; set; }

    // HU #14756: datos de la resolución que sigue al comparendo. Solo los lee core-consultas (producto Comparendos);
    // el chequeo de multas de Trámites los ignora. Tolerantes: Verifik los manda como texto o como número.
    [JsonPropertyName("numeroResolucion")]
    [JsonConverter(typeof(RuntTolerantStringConverter))]
    public string? NumeroResolucion { get; set; }

    [JsonPropertyName("idResolucion")]
    [JsonConverter(typeof(RuntTolerantStringConverter))]
    public string? IdResolucion { get; set; }

    [JsonPropertyName("idTipoResolucion")]
    [JsonConverter(typeof(RuntTolerantStringConverter))]
    public string? IdTipoResolucion { get; set; }

    [JsonPropertyName("estadoComparendo")]
    public string? EstadoComparendo { get; set; }

    // Estado de CARTERA (cobro). En la respuesta viva el comparendo escalado a resolución llega con
    // estadoComparendo=null pero estadoCartera="Pendiente de pago": es el indicador real de deuda.
    [JsonPropertyName("estadoCartera")]
    public string? EstadoCartera { get; set; }

    // Frente 2 (HU #15033): datos que la fuente ya manda y se perdían. Solo los lee core-consultas (producto
    // Comparendos); el chequeo de multas de Trámites los ignora. Todos texto tolerante: Verifik alterna texto, número
    // y booleano, y un tipo inesperado nunca debe tumbar la consulta (null en lugar de JsonException).
    [JsonPropertyName("nroCoactivo")]
    [JsonConverter(typeof(VerifikTextoTolerante))]
    public string? NroCoactivo { get; set; }

    [JsonPropertyName("fechaCoactivo")]
    [JsonConverter(typeof(VerifikTextoTolerante))]
    public string? FechaCoactivo { get; set; }

    [JsonPropertyName("idEstadoCartera")]
    [JsonConverter(typeof(VerifikTextoTolerante))]
    public string? IdEstadoCartera { get; set; }

    [JsonPropertyName("estadoPago")]
    [JsonConverter(typeof(VerifikTextoTolerante))]
    public string? EstadoPago { get; set; }

    [JsonPropertyName("referenciaPago")]
    [JsonConverter(typeof(VerifikTextoTolerante))]
    public string? ReferenciaPago { get; set; }

    /// <summary>Liquidación impresa: booleano en la respuesta viva («impreso»: false); se acepta también S/N.</summary>
    [JsonPropertyName("impreso")]
    [JsonConverter(typeof(VerifikTextoTolerante))]
    public string? Impreso { get; set; }

    [JsonPropertyName("poseeCurso")]
    [JsonConverter(typeof(VerifikTextoTolerante))]
    public string? PoseeCurso { get; set; }

    /// <summary>DP 2.0: detectado por cámara; booleano en la respuesta viva («comparendoElectronico»: false).</summary>
    [JsonPropertyName("comparendoElectronico")]
    [JsonConverter(typeof(VerifikTextoTolerante))]
    public string? ComparendoElectronico { get; set; }

    [JsonPropertyName("fechaNotificacion")]
    [JsonConverter(typeof(VerifikTextoTolerante))]
    public string? FechaNotificacion { get; set; }

    /// <summary>Intereses en pesos («577387.1454518614» en la respuesta viva, texto o número; punto decimal invariante).</summary>
    [JsonPropertyName("valorIntereses")]
    [JsonConverter(typeof(VerifikDecimalTolerante))]
    public decimal? ValorIntereses { get; set; }
}

/// <summary>
/// Decimal tolerante para Verifik: número JSON o texto con punto decimal invariante («577387.14»). Cualquier otra cosa
/// es null (se salta sin error): un valor raro no debe tumbar la consulta, ni la de Trámites.
/// </summary>
public sealed class VerifikDecimalTolerante : JsonConverter<decimal?>
{
    public override bool HandleNull => true;

    public override decimal? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                return reader.TryGetDecimal(out var n) ? n : null;
            case JsonTokenType.String:
                return decimal.TryParse(reader.GetString(), System.Globalization.NumberStyles.AllowDecimalPoint | System.Globalization.NumberStyles.AllowLeadingSign,
                    System.Globalization.CultureInfo.InvariantCulture, out var t) ? t : null;
            case JsonTokenType.Null:
                return null;
            default:
                reader.Skip();
                return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, decimal? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is { } v)
            writer.WriteNumberValue(v);
        else
            writer.WriteNullValue();
    }
}

/// <summary>
/// Texto tolerante para campos de Verifik que cambian de tipo: texto tal cual, número y booleano como su texto
/// («123», «true»/«false»), null o cualquier objeto/arreglo como null (se salta sin error).
/// </summary>
public sealed class VerifikTextoTolerante : JsonConverter<string?>
{
    public override bool HandleNull => true;

    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.Number:
                return reader.HasValueSequence
                    ? Encoding.UTF8.GetString(reader.ValueSequence.ToArray())
                    : Encoding.UTF8.GetString(reader.ValueSpan);
            case JsonTokenType.True:
                return "true";
            case JsonTokenType.False:
                return "false";
            case JsonTokenType.Null:
                return null;
            default:
                reader.Skip();
                return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is null)
            writer.WriteNullValue();
        else
            writer.WriteStringValue(value);
    }
}

public sealed class VerifikSimitInfractor
{
    [JsonPropertyName("tipoDocumento")]
    public string? TipoDocumento { get; set; }

    [JsonPropertyName("numeroDocumento")]
    public string? NumeroDocumento { get; set; }

    [JsonPropertyName("nombre")]
    public string? Nombre { get; set; }

    [JsonPropertyName("apellido")]
    public string? Apellido { get; set; }

    [JsonPropertyName("idTipoDocumento")]
    public int? IdTipoDocumento { get; set; }
}

public sealed class VerifikSimitInfraccion
{
    [JsonPropertyName("codigoInfraccion")]
    public string? CodigoInfraccion { get; set; }

    [JsonPropertyName("descripcionInfraccion")]
    public string? DescripcionInfraccion { get; set; }

    [JsonPropertyName("valorInfraccion")]
    public decimal? ValorInfraccion { get; set; }
}

public sealed class VerifikSimitCurso
{
    [JsonPropertyName("numeroMulta")]
    public string? NumeroMulta { get; set; }

    [JsonPropertyName("fechaCurso")]
    public string? FechaCurso { get; set; }

    [JsonPropertyName("numeroCurso")]
    public string? NumeroCurso { get; set; }

    [JsonPropertyName("ciudadRealizacion")]
    public string? CiudadRealizacion { get; set; }

    [JsonPropertyName("centroInstruccion")]
    public string? CentroInstruccion { get; set; }

    [JsonPropertyName("estado")]
    public string? Estado { get; set; }

    [JsonPropertyName("certificado")]
    public string? Certificado { get; set; }
}

public sealed class VerifikSimitAcuerdoPago
{
    [JsonPropertyName("resolucion")]
    public string? Resolucion { get; set; }

    [JsonPropertyName("fechaResolucion")]
    public string? FechaResolucion { get; set; }

    [JsonPropertyName("estado")]
    public string? Estado { get; set; }

    [JsonPropertyName("valorAcuerdo")]
    public decimal? ValorAcuerdo { get; set; }

    [JsonPropertyName("pendiente")]
    public decimal? Pendiente { get; set; }

    [JsonPropertyName("totalPagar")]
    public decimal? TotalPagar { get; set; }

    [JsonPropertyName("secretaria")]
    public string? Secretaria { get; set; }

    [JsonPropertyName("departamento")]
    public string? Departamento { get; set; }
}
