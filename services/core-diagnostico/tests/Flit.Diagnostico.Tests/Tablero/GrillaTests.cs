using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Modulos.Tablero;
using Flit.Diagnostico.Api.Modulos.Vehiculos;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Domain.Diagnosticos;
using Flit.Diagnostico.Domain.Personas;
using Flit.Diagnostico.Domain.Vehiculos;
using Flit.Diagnostico.Tests.Aislamiento;
using Flit.Diagnostico.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Flit.Diagnostico.Tests.Tablero;

/// <summary>
/// HU #13743 (F04-H1) — <c>GET /diagnosticos/{id}/grilla?desde=</c>: solo lo cambiado desde la versión del cliente, una fila
/// por vehículo con las columnas del alcance agrupadas, avance por vehículo (R-7), fecha y hora del dato reutilizado (D-10),
/// DTO de cliente sin origen, usuario manual, payload ni documentos en claro (R-20; desde HU #14087 la fila lleva el documento
/// declarado y el de cada propietario, solo tipo y enmascarado) y estimado frente a lo consumido con
/// <c>estimado_consultas=AL_FINALIZAR</c> (R-11b). PostgreSQL real (<see cref="ApiDePrueba"/>); los lotes se siembran directo.
/// </summary>
/// <example>
/// <code>
/// dotnet test services/core-diagnostico/tests/Flit.Diagnostico.Tests --no-build --filter FullyQualifiedName~Tablero.GrillaTests
/// </code>
/// </example>
public sealed class GrillaTests
{
    private static readonly string[] Prohibidos = ["Origen", "UsuarioManual", "DocTipo", "DocCifrado", "Cifrado", "Payload"];

    // AC1 (F04-C3) — lote en versión 10, dos celdas cambian a 11 y 12: desde 10 llegan solo esas dos y la versión 12.
    [Fact]
    public async Task Desde_version_devuelve_solo_celdas_cambiadas()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await Tablero.SembrarAsync(empresa, ct, version: 12, vehiculos:
        [
            new("TST101", [new(Fuente.Runt, EstadoCelda.Completado, 4), new(Fuente.SimitVehiculo, EstadoCelda.Completado, 11)]),
            new("TST102", [new(Fuente.Runt, EstadoCelda.Completado, 10), new(Fuente.SimitVehiculo, EstadoCelda.Error, 12)]),
            new("TST103", [new(Fuente.Runt, EstadoCelda.Completado, 7), new(Fuente.SimitVehiculo, EstadoCelda.Completado, 9)]),
        ]);

        var respuesta = await empresa.Cliente().GetAsync(Tablero.RutaGrilla(lote.Id, desde: 10), ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, await respuesta.Content.ReadAsStringAsync(ct));
        var grilla = await Tablero.JsonAsync(respuesta, ct);
        grilla.GetProperty("version").GetInt64().Should().Be(12);
        grilla.GetProperty("desde").GetInt64().Should().Be(10);
        Tablero.CeldasDe(grilla).Select(c => c.GetProperty("id").GetGuid()).Should().BeEquivalentTo(
            [lote.Celda("TST101", Fuente.SimitVehiculo).Id, lote.Celda("TST102", Fuente.SimitVehiculo).Id]);
        grilla.GetProperty("vehiculos").EnumerateArray().Select(v => v.GetProperty("identificador").GetString())
            .Should().Equal(["TST101", "TST102"], "solo los vehículos con celdas cambiadas, en su orden");
        grilla.GetProperty("estado").GetString().Should().Be("EN_PROCESO", "el estado global va siempre");
        grilla.GetProperty("avance").GetProperty("vehiculos").GetInt32().Should().Be(3, "el avance va siempre, con todo el lote");

        var completa = await Tablero.JsonAsync(await empresa.Cliente().GetAsync(Tablero.RutaGrilla(lote.Id, desde: 0), ct), ct);
        Tablero.CeldasDe(completa).Should().HaveCount(6, "con desde=0 llega todo");
        var sinDesde = await Tablero.JsonAsync(await empresa.Cliente().GetAsync(Tablero.RutaGrilla(lote.Id), ct), ct);
        Tablero.CeldasDe(sinDesde).Should().HaveCount(6, "sin desde es desde=0");
        var alDia = await Tablero.JsonAsync(await empresa.Cliente().GetAsync(Tablero.RutaGrilla(lote.Id, desde: 12), ct), ct);
        alDia.GetProperty("vehiculos").GetArrayLength().Should().Be(0, "nada cambió desde la versión actual");
        alDia.GetProperty("version").GetInt64().Should().Be(12);

        var negativa = await empresa.Cliente().GetAsync(Tablero.RutaGrilla(lote.Id, desde: -1), ct);
        negativa.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Tablero.JsonAsync(negativa, ct)).GetProperty("code").GetString().Should().Be("DESDE_INVALIDO");
    }

    // AC5 (F04-C11, R-20; regla acotada por HU #14087) — el DTO de cliente no tiene origen, usuario manual, payload ni documentos
    // en claro (reflexión): de documentos solo el tipo y el enmascarado. La respuesta de una celda llenada a mano con un vehículo
    // con documento de locatario tampoco los lleva.
    [Fact]
    public async Task Dto_de_cliente_no_expone_origen_usuario_manual_ni_documentos_en_claro()
    {
        var propiedades = PropiedadesDe(typeof(GrillaDto)).ToList();
        propiedades.Should().NotBeEmpty();
        var nombres = propiedades.Select(p => p.Name).ToList();
        nombres.Should().NotContain(n => Prohibidos.Any(x => n.Contains(x, StringComparison.OrdinalIgnoreCase)));
        nombres.Where(n => n.Contains("Documento", StringComparison.OrdinalIgnoreCase)).Should()
            .BeEmpty("HU #14582 SP-4: ningún documento viaja en la grilla, ni enmascarado; solo cambio_propietario");
        var json = propiedades.Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name).ToList();
        json.Should().NotContain(n => n.Contains("origen") || n.Contains("usuario_manual") || n.Contains("payload") || n.Contains("cifrado"));
        json.Where(n => n.Contains("doc")).Should().BeEmpty();
        json.Should().Contain("cambio_propietario");

        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await Tablero.SembrarAsync(empresa, ct, manual: true, vehiculos:
            [new("TST111", [new(Fuente.Runt, EstadoCelda.Completado, 1)], ConLocatario: true)]);

        var respuesta = await empresa.Cliente().GetAsync(Tablero.RutaGrilla(lote.Id), ct);

        var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        cuerpo.Should().NotContainAny(["origen", "MANUAL", "usuario_manual", "payload", "99999123", "locatario_doc", "documento_propietario"]);
        cuerpo.Should().NotContain(lote.Celdas.Single().UsuarioManualId!.Value.ToString());
        Tablero.CeldasDe(JsonElement.Parse(cuerpo)).Single().GetProperty("estado").GetString().Should().Be("COMPLETADO");
    }

    // HU #14582 AC10 (SP-1, SP-4; reemplaza HU #14087 AC4) — cada fila trae cambio_propietario tal como está persistido (true, false o
    // null, siempre presente, también en el delta) y ningún documento: ni el declarado ni los propietarios, ni enmascarados.
    [Fact]
    public async Task HU14582_AC10_fila_trae_cambio_propietario_persistido_sin_documentos()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await Tablero.SembrarAsync(empresa, ct, version: 3, vehiculos:
        [
            new("TST161", [new(Fuente.Runt, EstadoCelda.Completado, 2)]),
            new("TST162", [new(Fuente.Runt, EstadoCelda.Pendiente, 2)]),
            new("TST163", [new(Fuente.Runt, EstadoCelda.Pendiente, 3)]),
        ]);
        var protector = api.App.Services.GetRequiredService<IProtectorDocumentoPersona>();
        var v161 = lote.Vehiculos.Single(v => v.IdentificadorNorm == "TST161").Id;
        var v163 = lote.Vehiculos.Single(v => v.IdentificadorNorm == "TST163").Id;
        await using (var db = empresa.Db())
        {
            db.AddRange(
                Persona(protector, v161, RolPersona.Propietario, 2, "CC", "1012345678", OrigenDocumento.Proveedor),
                Persona(protector, v161, RolPersona.Propietario, 1, "NIT", "900123456-7", OrigenDocumento.Proveedor),
                Persona(protector, v161, RolPersona.Locatario, 1, "CC", "5566778899", OrigenDocumento.DeclaradoCliente));
            await db.SaveChangesAsync(ct);
        }

        await using (var conexion = new NpgsqlConnection(api.BaseDeDatos))
        {
            await conexion.OpenAsync(ct);
            foreach (var (vehiculo, cambio) in new[] { (v161, "true"), (v163, "false") })
            {
                await using var comando = new NpgsqlCommand(
                    "UPDATE diagnostico.vehiculos SET propietario_declarado_doc_tipo = 'CE', propietario_declarado_doc_cifrado = @cifrado, " +
                    $"cambio_propietario = {cambio} WHERE id = @id", conexion);
                comando.Parameters.AddWithValue("cifrado", protector.Proteger("77441122"));
                comando.Parameters.AddWithValue("id", vehiculo);
                await comando.ExecuteNonQueryAsync(ct);
            }
        }

        var respuesta = await empresa.Cliente().GetAsync(Tablero.RutaGrilla(lote.Id), ct);

        var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, cuerpo);
        cuerpo.Should().NotContainAny(["1012345678", "900123456", "5566778899", "77441122", "****", "DECLARADO_CLIENTE", "PROVEEDOR",
            "documento_declarado", "\"propietarios\"", "documento_enmascarado"]);
        var filas = JsonElement.Parse(cuerpo).GetProperty("vehiculos").EnumerateArray()
            .ToDictionary(f => f.GetProperty("identificador").GetString()!);
        filas["TST161"].GetProperty("cambio_propietario").ValueKind.Should().Be(JsonValueKind.True);
        filas["TST162"].GetProperty("cambio_propietario").ValueKind.Should().Be(JsonValueKind.Null, "sin declarado: null, siempre presente");
        filas["TST163"].GetProperty("cambio_propietario").ValueKind.Should().Be(JsonValueKind.False);

        var incremental = await Tablero.JsonAsync(await empresa.Cliente().GetAsync(Tablero.RutaGrilla(lote.Id, desde: 2), ct), ct);
        var cambiada = incremental.GetProperty("vehiculos").EnumerateArray().Single();
        cambiada.GetProperty("identificador").GetString().Should().Be("TST163", "solo viaja la fila con celdas cambiadas");
        cambiada.GetProperty("cambio_propietario").ValueKind.Should().Be(JsonValueKind.False, "el delta lleva el valor persistido");
    }

    // AC5 (F04-C10, D-10) — la celda reutilizada trae la fecha y hora del dato original.
    [Fact]
    public async Task Celda_reutilizada_trae_fecha_y_hora_del_dato()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var original = await Tablero.SembrarAsync(empresa, ct, vehiculos: [new("TST121", [new(Fuente.Runt, EstadoCelda.Completado, 1)])]);
        var lote = await Tablero.SembrarAsync(empresa, ct, vehiculos: [new("TST121", [new(Fuente.Runt, EstadoCelda.Completado, 1)])]);
        var obtenidoEn = new DateTimeOffset(2026, 10, 21, 8, 15, 30, TimeSpan.Zero);
        await using (var db = empresa.Db())
        {
            var origen = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == original.Celdas.Single().Id, ct);
            origen.DatoObtenidoEn = obtenidoEn;
            var reutilizada = await db.Set<CeldaConsulta>().SingleAsync(c => c.Id == lote.Celdas.Single().Id, ct);
            reutilizada.ReutilizadaDeId = origen.Id;
            reutilizada.DatoObtenidoEn = obtenidoEn;
            await db.SaveChangesAsync(ct);
        }

        var grilla = await Tablero.JsonAsync(await empresa.Cliente().GetAsync(Tablero.RutaGrilla(lote.Id), ct), ct);

        var celda = Tablero.CeldasDe(grilla).Single();
        celda.GetProperty("reutilizada").GetBoolean().Should().BeTrue();
        celda.GetProperty("dato_obtenido_en").GetDateTimeOffset().Should().Be(obtenidoEn);
        var propia = Tablero.CeldasDe(await Tablero.JsonAsync(await empresa.Cliente().GetAsync(Tablero.RutaGrilla(original.Id), ct), ct)).Single();
        propia.GetProperty("reutilizada").GetBoolean().Should().BeFalse();
    }

    // AC2 (F04-C1, F04-C8) — una fila por vehículo, columnas del alcance agrupadas y el primer vehículo terminado sin esperar al lote.
    [Fact]
    public async Task Vehiculo_terminado_sin_esperar_al_lote()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await Tablero.SembrarAsync(empresa, ct, version: 5, alcance: [Fuente.Runt, Fuente.SimitVehiculo, Fuente.RuntLocatario], vehiculos:
        [
            new("TST131", [new(Fuente.Runt, EstadoCelda.Completado, 2), new(Fuente.SimitVehiculo, EstadoCelda.Completado, 4), new(Fuente.RuntLocatario, EstadoCelda.Na, 2)]),
            new("TST132", [new(Fuente.Runt, EstadoCelda.Completado, 3), new(Fuente.SimitVehiculo, EstadoCelda.Pendiente, 3), new(Fuente.RuntLocatario, EstadoCelda.Na, 3)]),
        ]);

        var respuesta = await empresa.Cliente().GetAsync(Tablero.RutaGrilla(lote.Id, desde: 0), ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, await respuesta.Content.ReadAsStringAsync(ct));
        var grilla = await Tablero.JsonAsync(respuesta, ct);
        var filas = grilla.GetProperty("vehiculos").EnumerateArray().ToList();
        filas.Select(f => f.GetProperty("identificador").GetString()).Should().Equal("TST131", "TST132");
        filas.Select(f => f.GetProperty("terminado").GetBoolean()).Should().Equal(true, false);
        filas[0].GetProperty("celdas").EnumerateArray().Select(c => c.GetProperty("fuente").GetString())
            .Should().Equal(["RUNT", "SIMIT_VEHICULO", "RUNT_LOCATARIO"], "en el orden del alcance");
        filas[0].GetProperty("celdas")[2].GetProperty("motivo_na").GetString().Should().Be("SIN_DOCUMENTO_LOCATARIO");
        var columnas = grilla.GetProperty("columnas");
        Cadenas(columnas, "por_vehiculo").Should().Equal("RUNT", "SIMIT_VEHICULO");
        Cadenas(columnas, "por_propietario").Should().BeEmpty();
        Cadenas(columnas, "por_locatario").Should().Equal("RUNT_LOCATARIO");
        grilla.GetProperty("avance").GetProperty("vehiculos").GetInt32().Should().Be(2);
        grilla.GetProperty("avance").GetProperty("terminados").GetInt32().Should().Be(1);
        grilla.GetProperty("estado").GetString().Should().Be("EN_PROCESO");
        grilla.GetProperty("id").GetGuid().Should().Be(lote.Id);
    }

    // AC8 (F04-C13) — AL_FINALIZAR y lote terminado: estimado por fuente frente a lo consumido, sin contar las reutilizadas.
    [Fact]
    public async Task Al_finalizar_muestra_estimado_vs_consumido()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await Tablero.SembrarAsync(empresa, ct, estado: EstadoDiagnostico.Completado, estimado: "AL_FINALIZAR",
            alcance: [Fuente.Runt, Fuente.RuntLocatario], vehiculos:
            [
                new("TST141", [new(Fuente.Runt, EstadoCelda.Completado, 2), new(Fuente.RuntLocatario, EstadoCelda.Completado, 3)], ConLocatario: true),
                new("TST142", [new(Fuente.Runt, EstadoCelda.Completado, 2), new(Fuente.RuntLocatario, EstadoCelda.Na, 2)]),
            ]);
        var runt141 = lote.Celda("TST141", Fuente.Runt);
        await Tablero.IntentoAsync(empresa, runt141, desdeCache: false, ct);
        await Tablero.IntentoAsync(empresa, runt141, desdeCache: false, ct);
        await Tablero.IntentoAsync(empresa, lote.Celda("TST142", Fuente.Runt), desdeCache: true, ct);
        await Tablero.IntentoAsync(empresa, lote.Celda("TST141", Fuente.RuntLocatario), desdeCache: false, ct);

        var respuesta = await empresa.Cliente().GetAsync(Tablero.RutaGrilla(lote.Id), ct);

        respuesta.StatusCode.Should().Be(HttpStatusCode.OK, await respuesta.Content.ReadAsStringAsync(ct));
        var estimado = (await Tablero.JsonAsync(respuesta, ct)).GetProperty("estimado_consultas").EnumerateArray()
            .Select(e => $"{e.GetProperty("fuente").GetString()} {e.GetProperty("estimadas").GetInt32()} {e.GetProperty("consumidas").GetInt32()}");
        estimado.Should().Equal(["RUNT 2 2", "RUNT_LOCATARIO 0 1"],
            "la reutilizada (desde_cache) no consume; HU #14582: sin personas registradas el locatario estimado es 0 (el declarado ya no cuenta)");
    }

    // AC8 — sin AL_FINALIZAR, o con el lote abierto, la respuesta no trae estimado.
    [Fact]
    public async Task No_mostrar_omite_estimado()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var celdas = new CeldaSembrada[] { new(Fuente.Runt, EstadoCelda.Completado, 1) };
        var noMostrar = await Tablero.SembrarAsync(empresa, ct, estado: EstadoDiagnostico.Completado, estimado: "NO_MOSTRAR", vehiculos: [new("TST151", celdas)]);
        var antes = await Tablero.SembrarAsync(empresa, ct, estado: EstadoDiagnostico.Completado, estimado: "ANTES_DE_LANZAR", vehiculos: [new("TST152", celdas)]);
        var abierto = await Tablero.SembrarAsync(empresa, ct, estado: EstadoDiagnostico.EnProceso, estimado: "AL_FINALIZAR",
            vehiculos: [new("TST153", [new(Fuente.Runt, EstadoCelda.Pendiente, 1)])]);

        foreach (var lote in new[] { noMostrar, antes, abierto })
        {
            var respuesta = await empresa.Cliente().GetAsync(Tablero.RutaGrilla(lote.Id), ct);
            respuesta.StatusCode.Should().Be(HttpStatusCode.OK);
            (await Tablero.JsonAsync(respuesta, ct)).TryGetProperty("estimado_consultas", out _).Should().BeFalse(lote.Cabecera.Configuracion);
        }
    }

    // La acción «reprocesar» se publica en la sesión solo con diagnostico.consultas.reprocesar (el endpoint es de #13746).
    [Fact]
    public async Task Sesion_publica_reprocesar_solo_con_el_permiso()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await ApiDePrueba.SinBaseAsync();
        var ruta = Flit.Diagnostico.Api.Program.Prefijo + "/sesion";

        var conPermiso = await Tablero.JsonAsync(await api.Cliente(api.Token(permisos: [Permisos.DiagnosticosVer, Permisos.ConsultasReprocesar])).GetAsync(ruta, ct), ct);
        var sinPermiso = await Tablero.JsonAsync(await api.Cliente(api.Token(permisos: [Permisos.DiagnosticosVer])).GetAsync(ruta, ct), ct);

        conPermiso.GetProperty("capacidades").GetProperty("reprocesarConsultas").GetBoolean().Should().BeTrue();
        sinPermiso.GetProperty("capacidades").GetProperty("reprocesarConsultas").GetBoolean().Should().BeFalse();
        Permisos.Todos.Should().Contain(Permisos.ConsultasReprocesar);
    }

    /// <summary>Persona del vehículo con el documento cifrado por el protector real de la API (números ficticios).</summary>
    internal static PersonaVehiculo Persona(
        IProtectorDocumentoPersona protector, Guid vehiculo, RolPersona rol, int orden, string tipo, string numero, OrigenDocumento origen) => new()
        {
            VehiculoId = vehiculo,
            Rol = rol,
            Orden = orden,
            DocTipo = tipo,
            DocCifrado = protector.Proteger(numero),
            Origen = origen,
            CreadoEn = DateTimeOffset.UtcNow,
        };

    // HU #14563 AC26 (R-20, D6) — la compañía solo gana la marca: ajustado_por_flit y ajustado_en en el dictamen, dictamen_ajustado
    // en la fila. Ni autor, ni motivo, ni versión anterior, ni la marca «ajuste» por alertamiento.
    [Fact]
    public void R20_dictamen_y_fila_de_compania_solo_suman_la_marca_de_ajuste()
    {
        static List<string> Json(Type tipo) =>
            [.. PropiedadesDe(tipo).Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name)];

        var dictamen = Json(typeof(global::Flit.Diagnostico.Api.Modulos.Dictamen.DictamenCompaniaDto));
        dictamen.Should().Contain(["ajustado_por_flit", "ajustado_en"]);
        dictamen.Should().NotContain(n => n.Contains("motivo") || n.Contains("usuario") || n.Contains("override") || n == "ajuste"
            || n.Contains("desde_version") || n.Contains("eliminados"));
        var fila = typeof(FilaVehiculoDto).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name).ToList();
        fila.Should().Contain("dictamen_ajustado");
        fila.Should().NotContain(n => n.Contains("motivo") || n.Contains("override"));
    }

    // HU #14810 SP-4 (R-20 ampliada) — la grilla, el saneamiento de la compañía y el del backoffice traen la reconsulta como records
    // tipados (nunca el jsonb crudo como string, JsonElement, JsonNode u object) y ninguno de sus tipos tiene parcial, trabajo ni
    // intentos: payload_parcial, trabajo_id e intentos_auto no se pueden materializar en la respuesta.
    [Fact]
    public void R20_reconsulta_tipada_sin_parcial_trabajo_ni_intentos_en_grilla_y_saneamiento()
    {
        var raices = new[]
        {
            typeof(GrillaDto), typeof(global::Flit.Diagnostico.Api.Modulos.Saneamiento.SaneamientoClienteDto),
            typeof(global::Flit.Diagnostico.Api.Modulos.Backoffice.SaneamientoBackofficeDto),
        };
        string[] internos = ["parcial", "trabajo"];
        foreach (var raiz in raices)
        {
            var propiedades = PropiedadesDe(raiz).ToList();
            var reconsulta = propiedades.Where(p => (p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name) == "reconsulta").ToList();
            reconsulta.Should().NotBeEmpty($"{raiz.Name} trae el bloque reconsulta");
            foreach (var p in reconsulta)
            {
                var tipo = Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType;
                new[] { typeof(string), typeof(JsonElement), typeof(object), typeof(System.Text.Json.Nodes.JsonNode) }
                    .Should().NotContain(tipo, "la reconsulta viaja tipada, nunca el jsonb crudo");
                tipo.Assembly.Should().BeSameAs(typeof(GrillaDto).Assembly);
            }

            var nombres = propiedades.Select(p => (p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name).ToLowerInvariant()).ToList();
            nombres.Should().NotContain(n => internos.Any(x => n.Contains(x, StringComparison.Ordinal)), raiz.Name);
            nombres.Should().NotContain(n => n.Contains("payload", StringComparison.Ordinal) || n.Contains("cifrad", StringComparison.Ordinal), raiz.Name);
            if (raiz != typeof(GrillaDto))
                nombres.Should().NotContain(n => n.Contains("intentos", StringComparison.Ordinal), $"{raiz.Name}: sin intentos_auto");
        }

        PropiedadesDe(typeof(global::Flit.Diagnostico.Api.Modulos.Saneamiento.SaneamientoFilaDto))
            .Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name)
            .Should().NotContain(n => n.Contains("intentos", StringComparison.Ordinal), "la reconsulta de la fila no trae intentos_auto");
    }

    // La columna Secretaría lee el organismo que el RUNT ya guardó en el vehículo. Sin RUNT, la clave no viaja.
    [Fact]
    public async Task Fila_trae_la_secretaria_que_dejo_el_runt()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var ct = TestContext.Current.CancellationToken;
        var empresa = DosEmpresas.En(api).A;
        var lote = await Tablero.SembrarAsync(empresa, ct, vehiculos:
        [
            new("TST171", [new(Fuente.Runt, EstadoCelda.Completado, 1)]),
            new("TST172", [new(Fuente.Runt, EstadoCelda.Pendiente, 1)]),
        ]);
        var idConRunt = lote.Vehiculos.Single(x => x.IdentificadorNorm == "TST171").Id;
        await using (var db = empresa.Db())
        {
            var conRunt = await db.Set<VehiculoDiagnostico>().SingleAsync(v => v.Id == idConRunt, ct);
            conRunt.OrganismoNombre = "  Secretaría de Tránsito de Prueba  ";
            await db.SaveChangesAsync(ct);
        }

        var grilla = await Tablero.JsonAsync(await empresa.Cliente().GetAsync(Tablero.RutaGrilla(lote.Id), ct), ct);
        var filas = grilla.GetProperty("vehiculos").EnumerateArray().ToDictionary(v => v.GetProperty("identificador").GetString()!);
        filas["TST171"].GetProperty("secretaria").GetString().Should().Be("Secretaría de Tránsito de Prueba");
        filas["TST172"].TryGetProperty("secretaria", out _).Should().BeFalse();
    }

    private static IEnumerable<string?> Cadenas(JsonElement objeto, string propiedad) =>
        objeto.GetProperty(propiedad).EnumerateArray().Select(e => e.GetString());

    /// <summary>Propiedades del DTO y de todos los tipos del servicio que cuelgan de él (listas incluidas).</summary>
    private static IEnumerable<PropertyInfo> PropiedadesDe(Type raiz)
    {
        var vistos = new HashSet<Type>();
        var pendientes = new Queue<Type>([raiz]);
        while (pendientes.Count > 0)
        {
            var tipo = pendientes.Dequeue();
            if (!vistos.Add(tipo))
                continue;
            foreach (var propiedad in tipo.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                yield return propiedad;
                var t = Nullable.GetUnderlyingType(propiedad.PropertyType) ?? propiedad.PropertyType;
                foreach (var candidato in t.IsGenericType ? t.GetGenericArguments() : [t])
                {
                    if (candidato.Assembly == typeof(GrillaDto).Assembly)
                        pendientes.Enqueue(candidato);
                }
            }
        }
    }
}
