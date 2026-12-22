using System.Globalization;
using Flit.Consultas.Grpc.V1;
using Flit.Flotas.Api.Modulos.Comun;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Caching.Memory;

namespace Flit.Flotas.Api.Modulos.SoloFlotas;

/// <summary>
/// Organismo de tránsito con su departamento y municipio (catálogo global, sin empresa; sembrado en la migración desde el catálogo de Diagnóstico). Con él, el
/// <c>organismo_transito</c> que informa el RUNT se convierte en el departamento que cobra el impuesto del vehículo.
/// </summary>
public sealed class OrganismoTransito
{
    public string Codigo { get; set; } = string.Empty;

    public string NombreNorm { get; set; } = string.Empty;

    public string DepartamentoCodigo { get; set; } = string.Empty;

    public string DepartamentoNombre { get; set; } = string.Empty;

    public string? Municipio { get; set; }
}

/// <summary>Último resultado de impuesto de una placa por consulta externa. Nunca guarda el documento ni el nombre del propietario.</summary>
public sealed class ConsultaImpuestoExterna : IEntidadDeEmpresa
{
    public Guid TenantId { get; set; }

    public string Placa { get; set; } = string.Empty;

    /// <summary>Misma familia de situaciones que Impuestos: <c>AL_DIA</c>, <c>CON_DEUDA</c>, <c>COACTIVO</c>, <c>SIN_COBERTURA</c>, <c>NO_APLICA</c>, <c>SIN_INFORMACION</c>.</summary>
    public string Situacion { get; set; } = string.Empty;

    public bool ConDeuda { get; set; }

    public decimal? Total { get; set; }

    public DateTimeOffset ConsultadoEn { get; set; }
}

internal sealed class ImpuestoExternoConfiguracion : IEntityTypeConfiguration<OrganismoTransito>, IEntityTypeConfiguration<ConsultaImpuestoExterna>
{
    public void Configure(EntityTypeBuilder<OrganismoTransito> b)
    {
        b.ToTable("organismos_transito");
        b.HasKey(x => x.Codigo);
        b.Property(x => x.Codigo).HasColumnName("codigo").HasMaxLength(20);
        b.Property(x => x.NombreNorm).HasColumnName("nombre_norm").HasMaxLength(200);
        b.Property(x => x.DepartamentoCodigo).HasColumnName("departamento_codigo").HasMaxLength(8);
        b.Property(x => x.DepartamentoNombre).HasColumnName("departamento_nombre").HasMaxLength(100);
        b.Property(x => x.Municipio).HasColumnName("municipio").HasMaxLength(100);
        b.HasIndex(x => x.NombreNorm);
    }

    public void Configure(EntityTypeBuilder<ConsultaImpuestoExterna> b)
    {
        b.ToTable("consulta_impuesto_externa");
        b.HasKey(x => new { x.TenantId, x.Placa });
        b.Property(x => x.TenantId).HasColumnName("tenant_id");
        b.Property(x => x.Placa).HasColumnName("placa").HasMaxLength(12);
        b.Property(x => x.Situacion).HasColumnName("situacion").HasMaxLength(20);
        b.Property(x => x.ConDeuda).HasColumnName("con_deuda");
        b.Property(x => x.Total).HasColumnName("total").HasPrecision(18, 2);
        b.Property(x => x.ConsultadoEn).HasColumnName("consultado_en");
    }
}

/// <summary>Lo que Solo Flotas necesita del RUNT para pedir el impuesto. Vive solo en memoria durante la consulta: no se guarda ni se registra.</summary>
public sealed record DatosRunt(
    string? OrganismoNombre, int? Modelo, string? Servicio, string? Clase, string? Marca, string? Combustible,
    string? DocumentoTipo, string? DocumentoNumero, string? PropietarioNombre,
    string? Departamento, string? Ciudad, string? Direccion, string? Telefono, string? Correo);

public interface IFuenteDatosRunt
{
    bool Disponible { get; }

    /// <summary>Null si el RUNT no respondió o no encontró el vehículo.</summary>
    Task<DatosRunt?> ConsultarAsync(string placa, CancellationToken ct);
}

internal sealed class SinDatosRunt : IFuenteDatosRunt
{
    public bool Disponible => false;

    public Task<DatosRunt?> ConsultarAsync(string placa, CancellationToken ct) => Task.FromResult<DatosRunt?>(null);
}

/// <summary>Adaptador de <c>RuntIntempoService.ConsultarPorPlaca</c> que conserva solo lo del impuesto.</summary>
internal sealed partial class FuenteDatosRuntIntempo(RuntIntempoService.RuntIntempoServiceClient cliente, ILogger<FuenteDatosRuntIntempo> log, IMemoryCache? cache = null) : IFuenteDatosRunt
{
    public bool Disponible => true;

    public async Task<DatosRunt?> ConsultarAsync(string placa, CancellationToken ct)
    {
        try
        {
            if (cache is not null && cache.TryGetValue(("runt:intempo:raw", placa), out ConsultarVehiculoIntempoResponse? enSesion) && enSesion is not null)
                return enSesion.Resultado == ResultadoRuntIntempo.Encontrado ? Mapear(enSesion.Vehiculo) : null;
            var r = await cliente.ConsultarPorPlacaAsync(new ConsultarPorPlacaRequest { Placa = placa }, cancellationToken: ct).ConfigureAwait(false);
            if (cache is not null && r.Resultado == ResultadoRuntIntempo.Encontrado)
                cache.Set(("runt:intempo:raw", placa), r, Verificacion.FuenteRuntIntempo.VigenciaSesionRunt);
            return r.Resultado == ResultadoRuntIntempo.Encontrado ? Mapear(r.Vehiculo) : null;
        }
        catch (RpcException ex) when (!ct.IsCancellationRequested)
        {
            Fallo(log, ex.StatusCode);
            return null;
        }
    }

    internal static DatosRunt? Mapear(VehiculoIntempo? v)
    {
        if (v is null)
            return null;
        var g = v.InformacionGeneral;
        var propietario = v.PropietariosActuales.Select(p => (P: p, Doc: Documento(p))).FirstOrDefault(x => x.Doc is not null);
        var dir = propietario.P?.Direcciones.FirstOrDefault();
        return new DatosRunt(
            Texto(g?.OrganismoTransito), Entero(g?.Modelo), Texto(g?.TipoServicio), Texto(g?.ClaseVehiculo), Texto(g?.Marca), Texto(g?.TipoCombustible),
            propietario.Doc?.Tipo, propietario.Doc?.Numero, Texto(propietario.P?.NombreCompleto),
            Texto(dir?.Departamento), Texto(dir?.Ciudad), Texto(dir?.Direccion), Texto(dir?.Telefono), dir is { HasEmail: true } ? Texto(dir.Email) : null);
    }

    /// <summary>Tipo y número del propietario como los espera la fuente de impuesto: tipo canónico y, para NIT, sin dígito de verificación.</summary>
    internal static (string Tipo, string Numero)? Documento(PropietarioActualIntempo p)
    {
        var numero = Texto(p.NoDocumento);
        var tipoCrudo = Texto(p.IdTipoDocumento) ?? Texto(p.TipoDocumento);
        if (numero is null || tipoCrudo is null)
            return null;
        var tipo = TipoDocumento(tipoCrudo);
        var limpio = string.Concat(numero.Where(c => !char.IsWhiteSpace(c)));
        if (tipo == "NIT")
        {
            var guion = limpio.IndexOf('-', StringComparison.Ordinal);
            limpio = new string([.. (guion >= 0 ? limpio[..guion] : limpio).Where(char.IsAsciiDigit)]);
        }

        return limpio.Length == 0 ? null : (tipo, limpio);
    }

    internal static string TipoDocumento(string crudo) => Sin(crudo) switch
    {
        "C" or "CC" or "CEDULA CIUDADANIA" => "CC",
        "N" or "NIT" => "NIT",
        "E" or "CE" or "CEDULA EXTRANJERIA" => "CE",
        "P" or "PA" or "PAS" or "PASAPORTE" => "PAS",
        "T" or "TI" or "TARJETA IDENTIDAD" => "TI",
        var otro => otro,
    };

    private static string Sin(string t) => string.Join(' ', NombreOrganismo.Normalizar(t).Split(' ').Where(p => p != "DE"));

    private static string? Texto(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private static int? Entero(string? v) =>
        decimal.TryParse(Texto(v), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) && n is > 0 and < 10000 ? (int)n : null;

    [LoggerMessage(EventId = 138031, Level = LogLevel.Warning, Message = "core-consultas respondió {Codigo} a la lectura RUNT de Solo Flotas")]
    private static partial void Fallo(ILogger logger, StatusCode codigo);
}

/// <summary>Nombres de organismos comparables: mayúsculas, sin tildes y con espacios simples (igual que el catálogo de Diagnóstico).</summary>
public static class NombreOrganismo
{
    private const string ConTilde = "ÁÀÄÂÉÈËÊÍÌÏÎÓÒÖÔÚÙÜÛÑáàäâéèëêíìïîóòöôúùüûñ";
    private const string SinTilde = "AAAAEEEEIIIIOOOOUUUUNAAAAEEEEIIIIOOOOUUUUN";

    public static string Normalizar(string? nombre)
    {
        if (string.IsNullOrWhiteSpace(nombre))
            return string.Empty;
        var sb = new System.Text.StringBuilder(nombre.Length);
        foreach (var c in nombre)
        {
            var i = ConTilde.IndexOf(c, StringComparison.Ordinal);
            sb.Append(i >= 0 ? SinTilde[i] : char.ToUpperInvariant(c));
        }

        return string.Join(' ', sb.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>El departamento del organismo; null si el nombre no está o corresponde a departamentos distintos (ambiguo).</summary>
    public static OrganismoTransito? Derivar(ILookup<string, OrganismoTransito> catalogo, string? organismo)
    {
        var nombre = Normalizar(organismo);
        if (nombre.Length == 0)
            return null;
        var coincidencias = catalogo[nombre].ToList();
        return coincidencias.Select(o => o.DepartamentoCodigo).Distinct(StringComparer.Ordinal).Count() == 1 ? coincidencias.OrderBy(o => o.Codigo, StringComparer.Ordinal).First() : null;
    }

    public static bool EsServicioPublico(string? servicio) => Normalizar(servicio).Split(' ').Contains("PUBLICO", StringComparer.Ordinal);
}

public sealed record SolicitudImpuesto(
    string Placa, string DepartamentoCodigo, string DepartamentoNombre, string Municipio, string OrganismoNombre, int Modelo, DatosRunt Runt);

/// <summary>Resultado del impuesto por consulta externa. <see cref="Error"/>: no se pudo saber (no se guarda).</summary>
public sealed record ImpuestoExterno(bool Error, string Situacion = "", bool ConDeuda = false, decimal? Total = null);

public interface IFuenteImpuestoExterno
{
    bool Disponible { get; }

    Task<ImpuestoExterno> ConsultarAsync(SolicitudImpuesto solicitud, CancellationToken ct);

    /// <summary>Códigos DIVIPOLA de los departamentos con fuente de impuesto; null si no se pudo saber.</summary>
    Task<IReadOnlySet<string>?> DepartamentosSoportadosAsync(CancellationToken ct);
}

internal sealed class SinImpuestoExterno : IFuenteImpuestoExterno
{
    public bool Disponible => false;

    public Task<ImpuestoExterno> ConsultarAsync(SolicitudImpuesto solicitud, CancellationToken ct) => Task.FromResult(new ImpuestoExterno(true));

    public Task<IReadOnlySet<string>?> DepartamentosSoportadosAsync(CancellationToken ct) => Task.FromResult<IReadOnlySet<string>?>(null);
}

/// <summary>Adaptador de <c>ConsultasService.ConsultarImpuestoVehicular</c>, con la caché de core-consultas (sin forzar actualización).</summary>
internal sealed partial class FuenteImpuestoConsultas(ConsultasService.ConsultasServiceClient cliente, IMemoryCache cache, ILogger<FuenteImpuestoConsultas> log) : IFuenteImpuestoExterno
{
    public const string ClaveNoSoportado = "impuesto_departamento_no_soportado";

    public bool Disponible => true;

    public async Task<IReadOnlySet<string>?> DepartamentosSoportadosAsync(CancellationToken ct)
    {
        if (cache.TryGetValue("flotas:impuesto:departamentos", out IReadOnlySet<string>? guardado))
            return guardado;
        try
        {
            var r = await cliente.ListarDepartamentosImpuestoAsync(new ListarDepartamentosImpuestoRequest(), cancellationToken: ct).ConfigureAwait(false);
            IReadOnlySet<string> codigos = r.DepartamentoCodigos.ToHashSet(StringComparer.Ordinal);
            cache.Set("flotas:impuesto:departamentos", codigos, TimeSpan.FromHours(1));
            return codigos;
        }
        catch (RpcException ex) when (!ct.IsCancellationRequested)
        {
            Fallo(log, ex.StatusCode);
            return null;
        }
    }

    public async Task<ImpuestoExterno> ConsultarAsync(SolicitudImpuesto s, CancellationToken ct)
    {
        var d = s.Runt;
        var pedido = new ConsultarImpuestoVehicularRequest
        {
            Opciones = new OpcionesConsulta { ForzarActualizacion = false, Referencia = "flotas.solo-flotas" },
            Placa = new Flit.Platform.Grpc.V1.Placa { Valor = s.Placa },
            DepartamentoCodigo = s.DepartamentoCodigo,
            Documento = new Flit.Platform.Grpc.V1.DocumentoIdentidad { Tipo = d.DocumentoTipo ?? string.Empty, Numero = d.DocumentoNumero ?? string.Empty },
            OrganismoNombre = s.OrganismoNombre,
            Municipio = s.Municipio,
            DepartamentoNombre = s.DepartamentoNombre,
            Modelo = s.Modelo,
        };
        if (d.PropietarioNombre is not null) pedido.PropietarioNombre = d.PropietarioNombre;
        if (d.Telefono is not null) pedido.PropietarioTelefono = d.Telefono;
        if (d.Correo is not null) pedido.PropietarioCorreo = d.Correo;
        if (d.Departamento is not null) pedido.PropietarioDepartamento = d.Departamento;
        if (d.Ciudad is not null) pedido.PropietarioCiudad = d.Ciudad;
        if (d.Direccion is not null) pedido.PropietarioDireccion = d.Direccion;
        if (d.Clase is not null) pedido.VehiculoClase = d.Clase;
        if (d.Marca is not null) pedido.VehiculoMarca = d.Marca;
        if (d.Servicio is not null) pedido.VehiculoServicio = d.Servicio;
        if (d.Combustible is not null) pedido.VehiculoCombustible = d.Combustible;
        try
        {
            return Mapear(await cliente.ConsultarImpuestoVehicularAsync(pedido, cancellationToken: ct).ConfigureAwait(false));
        }
        catch (RpcException ex) when (!ct.IsCancellationRequested)
        {
            Fallo(log, ex.StatusCode);
            return new ImpuestoExterno(true);
        }
    }

    /// <summary>De la respuesta a la situación. Un error del proveedor nunca se vuelve «al día»; «sin deuda» exige que el dato no sea parcial.</summary>
    internal static ImpuestoExterno Mapear(ConsultarImpuestoVehicularResponse r)
    {
        var caido = r.Resultado?.Chequeos.FirstOrDefault(c => c.Estado == EstadoChequeo.Error);
        if (caido is not null)
            return caido.Clave == ClaveNoSoportado ? new ImpuestoExterno(false, "SIN_COBERTURA") : new ImpuestoExterno(true);
        var total = r.MontoInformado && r.MontoTotal >= 0 ? r.MontoTotal : (decimal?)null;
        if (r.TieneDeuda)
        {
            var coactivo = r.Vigencias.Where(v => !v.Pagada).SelectMany(v => v.ProcesosFiscales)
                .Any(p => (p.Descripcion ?? string.Empty).Contains("coactivo", StringComparison.OrdinalIgnoreCase) || (p.Estado ?? string.Empty).Contains("coactivo", StringComparison.OrdinalIgnoreCase));
            return new ImpuestoExterno(false, coactivo ? "COACTIVO" : "CON_DEUDA", true, total);
        }

        return r.DatoParcial ? new ImpuestoExterno(false, "SIN_INFORMACION") : new ImpuestoExterno(false, "AL_DIA");
    }

    [LoggerMessage(EventId = 138032, Level = LogLevel.Warning, Message = "core-consultas respondió {Codigo} a la consulta de impuesto de Solo Flotas")]
    private static partial void Fallo(ILogger logger, StatusCode codigo);
}
