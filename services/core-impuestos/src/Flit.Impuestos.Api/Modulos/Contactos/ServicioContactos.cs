using Flit.Impuestos.Api.Modulos.Catalogos;
using Flit.Impuestos.Api.Modulos.Configuracion;
using Flit.Impuestos.Api.Modulos.Credenciales;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flit.Impuestos.Api.Modulos.Contactos;

/// <summary>Esquema <c>ContactoLiquidacionEntrada</c> (impuestos.v1.yaml 1.7.0).</summary>
public sealed record ContactoEntrada(
    string? Nombre, bool AplicaTodos, IReadOnlyList<string>? Departamentos, string? Direccion, string? MunicipioCodigo, string? Correo, string? Telefono,
    string? DepartamentoDireccion = null, string? Celular = null);

/// <summary>Esquema <c>ContactoLiquidacion</c>: los datos descifrados, solo para quien administra la configuración.</summary>
public sealed record ContactoDto(
    Guid Id, string Nombre, bool AplicaTodos, IReadOnlyList<string> Departamentos, string? Direccion, string? MunicipioCodigo, string? Correo,
    string? Telefono, DateTimeOffset ActualizadoEn, string? ActualizadoPor, string? DepartamentoDireccion = null, string? Celular = null)
{
    public override string ToString() => $"ContactoDto {{ Id = {Id}, [REDACTADO: PII] }}";
}

public sealed record DepartamentoCobertura(string Codigo, string Nombre);

public sealed record ReferenciaContacto(Guid Id, string Nombre);

public sealed record FilaCobertura(DepartamentoCobertura Departamento, ReferenciaContacto? Contacto, string Fuente);

/// <summary>Esquema <c>CoberturaContactos</c>.</summary>
public sealed record CoberturaDto(int Habilitados, int ConContacto, int UsanGeneral, int SinConfiguracion, IReadOnlyList<FilaCobertura> Departamentos);

/// <summary>
/// Administración de los contactos de liquidación (HU #14959 D2; la usan el REST y el gRPC de D8). Reglas: nombre de 1 a 80; al
/// menos una dirección, un correo, un teléfono o un celular (422 <c>CONTACTO_SIN_DATOS</c>); teléfono fijo de exactamente 7 dígitos
/// (422 <c>TELEFONO_INVALIDO</c>); celular de 1 a 10 dígitos (422 <c>CELULAR_INVALIDO</c>); departamento de la dirección del
/// catálogo DANE (422 <c>VALOR_INVALIDO</c>; con municipio manda su prefijo); departamentos de la lista del proveedor (422
/// <c>DEPARTAMENTO_NO_DISPONIBLE</c>) o «todos» (422 <c>CONTACTO_SIN_DEPARTAMENTOS</c> sin ninguno); un departamento en un solo contacto
/// (409 <c>DEPARTAMENTO_YA_CONFIGURADO</c> con la lista) y un solo contacto general (409 <c>CONTACTO_GENERAL_EXISTE</c>). La unicidad
/// la garantiza la base (<c>ux_contacto_departamento</c>, <c>ux_contacto_todos</c>): un 23505 por una carrera se traduce al mismo 409.
/// Los datos se cifran con <see cref="IProteccionImpuestos.ProtegerPii"/>.
/// </summary>
/// <example>
/// <code>
/// var creado = await servicio.GuardarAsync(empresa, null, new ContactoEntrada("Costa", false, ["13", "08"], null, null, "c@x.co", null), "Ana", ct);
/// </code>
/// </example>
public sealed class ServicioContactos(AlmacenCredenciales almacen, IProteccionImpuestos proteccion, TimeProvider reloj)
{
    public const string DepartamentoYaConfigurado = "DEPARTAMENTO_YA_CONFIGURADO";
    public const string ContactoGeneralExiste = "CONTACTO_GENERAL_EXISTE";
    public const string ContactoSinDatos = "CONTACTO_SIN_DATOS";
    public const string ContactoSinDepartamentos = "CONTACTO_SIN_DEPARTAMENTOS";
    public const string ContactoNoEncontrado = "CONTACTO_NO_ENCONTRADO";
    public const string TelefonoInvalido = "TELEFONO_INVALIDO";
    public const string CelularInvalido = "CELULAR_INVALIDO";
    public const string LiteralYaConfigurado = "Uno o más departamentos ya tienen un contacto configurado.";
    public const string LiteralGeneralExiste = "Ya hay un contacto para todos los departamentos.";
    public const string LiteralSinDatos = "Escribe al menos una dirección, un correo, un teléfono o un celular.";
    public const string LiteralSinDepartamentos = "Elige al menos un departamento o marca «Todos los departamentos».";
    public const string LiteralNoEncontrado = "El contacto no existe.";
    public const string LiteralTelefonoInvalido = "El teléfono debe tener 7 dígitos.";
    public const string LiteralCelularInvalido = "El celular debe tener máximo 10 dígitos.";
    public const int DigitosTelefono = 7;
    public const int MaximoDigitosCelular = 10;

    public async Task<IReadOnlyList<ContactoDto>> ListarAsync(Guid empresa, CancellationToken ct)
    {
        await using var db = almacen.ContextoDe(empresa);
        var contactos = await db.Set<ContactoLiquidacion>().AsNoTracking().OrderByDescending(c => c.AplicaTodos).ThenBy(c => c.Nombre)
            .ToListAsync(ct).ConfigureAwait(false);
        var departamentos = await DepartamentosAsync(db, ct).ConfigureAwait(false);
        return [.. contactos.Select(c => Dto(c, departamentos))];
    }

    public async Task<ContactoDto> GuardarAsync(Guid empresa, Guid? id, ContactoEntrada entrada, string? actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entrada);
        await using var db = almacen.ContextoDe(empresa);
        var nombre = entrada.Nombre?.Trim() ?? string.Empty;
        if (nombre.Length is 0 or > ContactoLiquidacion.LargoNombre)
            throw new ReglaException(ManejadorReglas.CodigoValorInvalido, ManejadorReglas.LiteralValorInvalido) { Campo = "nombre" };
        var direccion = Texto(entrada.Direccion, 200);
        var correo = Texto(entrada.Correo, 254);
        var telefono = Texto(entrada.Telefono, 20);
        var celular = Texto(entrada.Celular, 20);
        var municipio = Texto(entrada.MunicipioCodigo, 5);
        var departamentoDireccion = Texto(entrada.DepartamentoDireccion, 10);
        if (direccion is null && correo is null && telefono is null && celular is null)
            throw new ReglaException(ContactoSinDatos, LiteralSinDatos);
        if (correo is not null && !ServicioConfiguracion.EsCorreo(correo))
            throw ErroresConfiguracion.CorreoInvalidoEn("correo");
        if (telefono is not null && !EsTelefono(telefono))
            throw new ReglaException(TelefonoInvalido, LiteralTelefonoInvalido) { Campo = "telefono" };
        if (celular is not null && !EsCelular(celular))
            throw new ReglaException(CelularInvalido, LiteralCelularInvalido) { Campo = "celular" };
        if (departamentoDireccion is not null && !DepartamentosDane.Existe(departamentoDireccion))
            throw new ReglaException(ManejadorReglas.CodigoValorInvalido, ManejadorReglas.LiteralValorInvalido) { Campo = "departamentoDireccion" };
        if (municipio is not null && (municipio.Length != 5 || !municipio.All(char.IsAsciiDigit)))
            throw new ReglaException(ManejadorReglas.CodigoValorInvalido, ManejadorReglas.LiteralValorInvalido) { Campo = "municipioCodigo" };
        var pedidos = (entrada.Departamentos ?? []).Select(d => d?.Trim() ?? string.Empty).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (!entrada.AplicaTodos && pedidos.Count == 0)
            throw new ReglaException(ContactoSinDepartamentos, LiteralSinDepartamentos) { Campo = "departamentos" };
        var disponibles = (await SincronizacionFuentes.CacheAsync(db, ct).ConfigureAwait(false)).Select(f => f.DepartamentoCodigo).ToHashSet(StringComparer.Ordinal);
        if (pedidos.Any(d => !disponibles.Contains(d)))
            throw ErroresConfiguracion.DepartamentoNoDisponibleEn("departamentos");

        var ocupados = await db.Set<ContactoLiquidacionDepartamento>().AsNoTracking()
            .Where(d => pedidos.Contains(d.DepartamentoCodigo) && d.ContactoId != id).Select(d => d.DepartamentoCodigo)
            .ToListAsync(ct).ConfigureAwait(false);
        if (ocupados.Count > 0)
            throw YaConfigurado(ocupados);
        if (entrada.AplicaTodos && await db.Set<ContactoLiquidacion>().AnyAsync(c => c.AplicaTodos && c.Id != id, ct).ConfigureAwait(false))
            throw ReglaException.Conflicto(ContactoGeneralExiste, LiteralGeneralExiste);

        var ahora = reloj.GetUtcNow();
        var existentes = new HashSet<string>(StringComparer.Ordinal);
        ContactoLiquidacion fila;
        if (id is { } existente)
        {
            fila = await db.Set<ContactoLiquidacion>().SingleOrDefaultAsync(c => c.Id == existente, ct).ConfigureAwait(false) ?? throw NoEncontrado();
            var actuales = await db.Set<ContactoLiquidacionDepartamento>().Where(d => d.ContactoId == existente).ToListAsync(ct).ConfigureAwait(false);
            db.RemoveRange(actuales.Where(d => !pedidos.Contains(d.DepartamentoCodigo)));
            existentes.UnionWith(actuales.Select(d => d.DepartamentoCodigo));
        }
        else
        {
            fila = new ContactoLiquidacion { TenantId = empresa, CreadoEn = ahora };
            db.Add(fila);
        }

        fila.Nombre = nombre;
        fila.AplicaTodos = entrada.AplicaTodos;
        fila.DireccionCifrada = direccion is null ? null : proteccion.ProtegerPii(direccion);
        fila.MunicipioCodigo = municipio;
        fila.DepartamentoDireccion = municipio?[..2] ?? departamentoDireccion;
        fila.CorreoCifrado = correo is null ? null : proteccion.ProtegerPii(correo);
        fila.TelefonoCifrado = telefono is null ? null : proteccion.ProtegerPii(telefono);
        fila.CelularCifrado = celular is null ? null : proteccion.ProtegerPii(celular);
        fila.ActualizadoEn = ahora;
        fila.ActualizadoPor = actor is { Length: > 200 } largo ? largo[..200] : actor;
        foreach (var d in pedidos.Where(p => !existentes.Contains(p)))
            db.Add(new ContactoLiquidacionDepartamento { ContactoId = fila.Id, TenantId = empresa, DepartamentoCodigo = d });
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            // Carrera: otro guardado tomó el departamento o el general entre la verificación y el INSERT.
            throw pg.ConstraintName == "ux_contacto_todos"
                ? ReglaException.Conflicto(ContactoGeneralExiste, LiteralGeneralExiste)
                : YaConfigurado(pedidos);
        }

        return Dto(fila, pedidos.ToDictionary(d => (fila.Id, d), _ => true));
    }

    public async Task EliminarAsync(Guid empresa, Guid id, CancellationToken ct)
    {
        await using var db = almacen.ContextoDe(empresa);
        var borrados = await db.Set<ContactoLiquidacion>().Where(c => c.Id == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        if (borrados == 0)
            throw NoEncontrado();
    }

    public async Task<CoberturaDto> CoberturaAsync(Guid empresa, CancellationToken ct)
    {
        await using var db = almacen.ContextoDe(empresa);
        var fuentes = (await SincronizacionFuentes.CacheAsync(db, ct).ConfigureAwait(false)).Where(f => f.Activa).ToList();
        var contactos = await db.Set<ContactoLiquidacion>().AsNoTracking().Select(c => new { c.Id, c.Nombre, c.AplicaTodos }).ToListAsync(ct).ConfigureAwait(false);
        var porDepartamento = await db.Set<ContactoLiquidacionDepartamento>().AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        var general = contactos.FirstOrDefault(c => c.AplicaTodos);
        var filas = fuentes.Select(f =>
        {
            var propio = porDepartamento.FirstOrDefault(d => d.DepartamentoCodigo == f.DepartamentoCodigo) is { } d
                ? contactos.FirstOrDefault(c => c.Id == d.ContactoId) : null;
            var departamento = new DepartamentoCobertura(f.DepartamentoCodigo, f.Nombre);
            return propio is not null
                ? new FilaCobertura(departamento, new ReferenciaContacto(propio.Id, propio.Nombre), "PROPIO")
                : general is not null
                    ? new FilaCobertura(departamento, new ReferenciaContacto(general.Id, general.Nombre), "GENERAL")
                    : new FilaCobertura(departamento, null, "SIN_CONFIGURACION");
        }).ToList();
        return new CoberturaDto(
            filas.Count, filas.Count(f => f.Fuente != "SIN_CONFIGURACION"), filas.Count(f => f.Fuente == "GENERAL"),
            filas.Count(f => f.Fuente == "SIN_CONFIGURACION"), filas);
    }

    public static ReglaException NoEncontrado() => new(ContactoNoEncontrado, LiteralNoEncontrado, StatusCodes.Status404NotFound);

    private static ReglaException YaConfigurado(IEnumerable<string> departamentos) =>
        new(DepartamentoYaConfigurado, LiteralYaConfigurado, StatusCodes.Status409Conflict)
        {
            Departamentos = [.. departamentos.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
        };

    private static async Task<Dictionary<(Guid, string), bool>> DepartamentosAsync(ImpuestosDb db, CancellationToken ct) =>
        (await db.Set<ContactoLiquidacionDepartamento>().AsNoTracking().ToListAsync(ct).ConfigureAwait(false))
            .ToDictionary(d => (d.ContactoId, d.DepartamentoCodigo), _ => true);

    private ContactoDto Dto(ContactoLiquidacion c, Dictionary<(Guid, string), bool> departamentos)
    {
        var claro = ResolucionContacto.Descifrar(c, proteccion);
        return new ContactoDto(
            c.Id, c.Nombre, c.AplicaTodos, [.. departamentos.Keys.Where(k => k.Item1 == c.Id).Select(k => k.Item2).Order(StringComparer.Ordinal)],
            claro.Direccion, c.MunicipioCodigo, claro.Correo, claro.Telefono, c.ActualizadoEn, c.ActualizadoPor, c.DepartamentoDireccion, claro.Celular);
    }

    private static string? Texto(string? valor, int largo)
    {
        if (string.IsNullOrWhiteSpace(valor))
            return null;
        var texto = valor.Trim();
        return texto.Length <= largo ? texto : texto[..largo];
    }

    /// <summary>Teléfono fijo: exactamente 7 dígitos, sin otros caracteres (ya sin espacios en los extremos).</summary>
    private static bool EsTelefono(string telefono) => telefono.Length == DigitosTelefono && telefono.All(char.IsAsciiDigit);

    /// <summary>Celular: de 1 a 10 dígitos, sin otros caracteres (ya sin espacios en los extremos).</summary>
    private static bool EsCelular(string celular) => celular.Length is >= 1 and <= MaximoDigitosCelular && celular.All(char.IsAsciiDigit);
}
