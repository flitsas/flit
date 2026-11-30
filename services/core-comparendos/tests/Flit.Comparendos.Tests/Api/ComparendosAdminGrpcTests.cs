using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Identificadores;
using Flit.Comparendos.Grpc.V1;
using FluentAssertions;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Flit.Comparendos.Tests.Api;

/// <summary>
/// HU #14778 (Feature #14766, Épica #12553, ADR-0094) — Trámites administra los NITs y la agenda de consultas de una empresa por
/// gRPC (<c>ComparendosAdminService</c>) con la misma lógica, errores y auditoría del Admin FLIT de Comparendos.
/// </summary>
public sealed class ComparendosAdminGrpcTests(ApiConProductos api) : IClassFixture<ApiConProductos>
{
    private const string Scope = "platform.comparendos.admin";
    private static readonly Guid Actor = Guid.Parse("0a0b0c0d-1111-4222-8333-444455556666");
    private const string ActorCorreo = "superadmin@flitsas.test";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Metadata Cabeceras(Guid empresa, Guid? actor = null, string? scope = null) => new()
    {
        { "authorization", $"Bearer {api.TokenServicio(scope ?? Scope, sub: "svc-tramites")}" },
        { "x-flit-tenant-id", empresa.ToString() },
        { ComparendosAdminGrpcService.ActorIdMetadata, (actor ?? Actor).ToString() },
        { ComparendosAdminGrpcService.ActorEmailMetadata, ActorCorreo },
    };

    private HttpClient Super => api.Cliente(new UsuarioDePrueba(Guid.NewGuid(), [], SuperAdmin: true));

    private static string NitNuevo() => $"8{Random.Shared.Next(10000000, 99999999)}";

    private static JsonElement Json(string texto) => JsonElement.Parse(texto);

    private static readonly JsonSerializerOptions OpcionesWeb = new(JsonSerializerDefaults.Web);

    private static string Cuerpo(object o) => JsonSerializer.Serialize(o, OpcionesWeb);

    private async Task<(int Estado, JsonElement Cuerpo)> CrearNitAsync(Guid empresa, string numero, string? titular = null, string? tipo = null)
    {
        var r = await api.ClienteGrpcAdmin().CrearNitAsync(new CrearNitRequest { Json = Cuerpo(new { tipoDocumento = tipo, numero, nombreTitular = titular }) }, Cabeceras(empresa), cancellationToken: Ct);
        return (r.Estado, r.Json.Length == 0 ? default : Json(r.Json));
    }

    // ── AC1: NITs con las reglas de la #14767 ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task HU14778_AC1_CrearListarEditarYEliminarNit_ConElMismoContratoDelRest()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        var numero = NitNuevo();
        var cliente = api.ClienteGrpcAdmin();

        var (estado, creado) = await CrearNitAsync(empresa, numero, "Cliente S.A.S.");

        estado.Should().Be(201);
        creado.GetProperty("numeroBase").GetString().Should().Be(numero);
        creado.GetProperty("nombreTitular").GetString().Should().Be("Cliente S.A.S.");
        creado.GetProperty("activo").GetBoolean().Should().BeTrue();
        var id = creado.GetProperty("id").GetGuid();

        var porGrpc = await cliente.ListarNitsAsync(new ListarNitsRequest { Buscar = numero }, Cabeceras(empresa), cancellationToken: Ct);
        var porRest = await api.Cliente(new UsuarioDePrueba(empresa, [Permisos.MonitoreoVer])).GetStringAsync($"/api/v1/comparendos/monitoreo/nits?buscar={numero}", Ct);
        porGrpc.Estado.Should().Be(200);
        porGrpc.Json.Should().Be(porRest, "el gRPC replica 1:1 el cuerpo del REST");
        Json(porGrpc.Json).EnumerateArray().Should().ContainSingle().Which.GetProperty("id").GetGuid().Should().Be(id);

        var editado = await cliente.EditarNitAsync(new EditarNitRequest { NitId = id.ToString(), Json = Cuerpo(new { activo = false, nombreTitular = "Nuevo nombre" }) }, Cabeceras(empresa), cancellationToken: Ct);
        editado.Estado.Should().Be(200);
        Json(editado.Json).GetProperty("activo").GetBoolean().Should().BeFalse();
        var soloInactivos = await cliente.ListarNitsAsync(new ListarNitsRequest { Activo = false }, Cabeceras(empresa), cancellationToken: Ct);
        Json(soloInactivos.Json).EnumerateArray().Select(n => n.GetProperty("id").GetGuid()).Should().Contain(id);

        var baja = await cliente.EliminarNitAsync(new EliminarNitRequest { NitId = id.ToString() }, Cabeceras(empresa), cancellationToken: Ct);
        baja.Estado.Should().Be(204);
        baja.Json.Should().BeEmpty();
        var otraBaja = await cliente.EliminarNitAsync(new EliminarNitRequest { NitId = id.ToString() }, Cabeceras(empresa), cancellationToken: Ct);
        (otraBaja.Estado, Json(otraBaja.Json).GetProperty("code").GetString()).Should().Be((404, "NO_ENCONTRADO"));
        Json((await cliente.ListarNitsAsync(new ListarNitsRequest(), Cabeceras(empresa), cancellationToken: Ct)).Json).GetArrayLength().Should().Be(0);

        var reactivado = await CrearNitAsync(empresa, numero);
        reactivado.Estado.Should().Be(201);
        reactivado.Cuerpo.GetProperty("id").GetGuid().Should().Be(id, "dar de alta uno dado de baja reactiva la misma fila");
    }

    [Fact]
    public async Task HU14778_AC1_Validaciones_DeLaHu14767_ConSusCodigos()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);
        var otra = await ComparendosDePrueba.EmpresaAsync(api);
        var numero = NitNuevo();
        (await CrearNitAsync(empresa, numero)).Estado.Should().Be(201);

        var duplicado = await CrearNitAsync(empresa, numero);
        (duplicado.Estado, duplicado.Cuerpo.GetProperty("code").GetString()).Should().Be((409, "YA_MONITOREADO"));

        // DV siempre distinto del correcto (antes «-0» acertaba ~1 de cada 11 veces y el test fallaba al azar).
        var baseConDvMalo = NitNuevo();
        var dv = await CrearNitAsync(empresa, $"{baseConDvMalo}-{(Nit.DigitoVerificacion(baseConDvMalo) + 1) % 10}");
        (dv.Estado, dv.Cuerpo.GetProperty("code").GetString()).Should().Be((422, "DV_INVALIDO"));

        var invalido = await CrearNitAsync(empresa, "abc");
        (invalido.Estado, invalido.Cuerpo.GetProperty("code").GetString()).Should().Be((422, "NIT_INVALIDO"));

        var tipo = await CrearNitAsync(empresa, "123", tipo: "XX");
        (tipo.Estado, tipo.Cuerpo.GetProperty("code").GetString()).Should().Be((422, "TIPO_DOCUMENTO_INVALIDO"));

        // El NIT de una empresa no se toca desde otra.
        var id = (await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.Where(n => n.TenantId == empresa && n.NumeroBase == numero).Select(n => n.Id).SingleAsync(Ct)));
        var ajeno = await api.ClienteGrpcAdmin().EditarNitAsync(new EditarNitRequest { NitId = id.ToString(), Json = Cuerpo(new { activo = false }) }, Cabeceras(otra), cancellationToken: Ct);
        ajeno.Estado.Should().Be(404);

        var roto = await api.ClienteGrpcAdmin().CrearNitAsync(new CrearNitRequest { Json = "{no es json" }, Cabeceras(empresa), cancellationToken: Ct);
        (roto.Estado, Json(roto.Json).GetProperty("code").GetString()).Should().Be((400, "CUERPO_INVALIDO"));

        api.Productos.Apagadas[otra] = true;
        try
        {
            var sinProducto = await CrearNitAsync(otra, NitNuevo());
            (sinProducto.Estado, sinProducto.Cuerpo.GetProperty("code").GetString()).Should().Be((422, "PRODUCTO_NO_HABILITADO"));
        }
        finally
        {
            api.Productos.Apagadas.TryRemove(otra, out _);
        }
    }

    [Fact]
    public async Task HU14778_AC1_EmpresaSinRegistrar_SeRegistraAlCrearElPrimerNit_ConLosDatosDeLaPlataforma()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        api.Empresas.Agregar(empresa, "Gestora Nueva S.A.S.", "900555123");
        (await api.EnDbAsync(db => db.ConfiguracionesEmpresa.AnyAsync(c => c.TenantId == empresa, Ct))).Should().BeFalse();

        (await CrearNitAsync(empresa, NitNuevo())).Estado.Should().Be(201);
        (await CrearNitAsync(empresa, NitNuevo())).Estado.Should().Be(201, "el registro es idempotente");

        var config = await api.EnDbAsync(db => db.ConfiguracionesEmpresa.SingleAsync(c => c.TenantId == empresa, Ct));
        (config.EmpresaNombre, config.EmpresaNit).Should().Be(("Gestora Nueva S.A.S.", "900555123"));
        (await api.EnDbAsync(db => db.AuditoriasConfiguracion.CountAsync(a => a.TenantId == empresa && a.Entidad == "configuracion_empresa" && a.Accion == "CREAR", Ct))).Should().Be(1);
    }

    // ── AC2: agenda ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task HU14778_AC2_Agenda_SinDefaults_ValidaYSeActiva()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        var cliente = api.ClienteGrpcAdmin();

        var vacia = await cliente.ObtenerConsultasAsync(new ObtenerConsultasRequest(), Cabeceras(empresa), cancellationToken: Ct);
        vacia.Estado.Should().Be(200);
        var vista = Json(vacia.Json);
        vista.GetProperty("estado").GetString().Should().Be("Borrador");
        vista.GetProperty("canales").EnumerateArray().Should().HaveCount(4).And.OnlyContain(c => !c.GetProperty("configurado").GetBoolean() && !c.GetProperty("encendido").GetBoolean() && c.GetProperty("horas").GetArrayLength() == 0,
            "no hay defaults: cada canal nace sin proveedor, apagado y sin horas");
        vista.GetProperty("proveedores").EnumerateArray().Select(p => p.GetProperty("clave").GetString()).Should().Contain("prueba", "la lista de proveedores sale en la misma lectura");
        (await api.EnDbAsync(db => db.ConfiguracionesEmpresa.AnyAsync(c => c.TenantId == empresa, Ct))).Should().BeFalse("leer no registra la empresa");

        async Task<(int Estado, string? Codigo)> Guardar(string canal, object cuerpo)
        {
            var r = await cliente.GuardarCanalConsultaAsync(new GuardarCanalConsultaRequest { Canal = canal, Json = Cuerpo(cuerpo) }, Cabeceras(empresa), cancellationToken: Ct);
            return (r.Estado, r.Json.Length == 0 ? null : Json(r.Json).GetProperty("code").GetString());
        }

        (await Guardar("Inventado", new { encendido = true, proveedor = "prueba", modo = "HorasFijas", horas = new[] { "07:00" } })).Should().Be((422, "CANAL_INVALIDO"));
        (await Guardar("SimitNit", new { encendido = true, proveedor = "", modo = "HorasFijas", horas = new[] { "07:00" } })).Should().Be((422, "PROVEEDOR_REQUERIDO"));
        (await Guardar("SimitNit", new { encendido = true, proveedor = "prueba", modo = "HorasFijas", horas = new[] { "25:99" } })).Should().Be((422, "HORA_INVALIDA"));
        (await Guardar("SimitNit", new { encendido = true, proveedor = "prueba", modo = "HorasFijas", horas = Array.Empty<string>() })).Should().Be((422, "AGENDA_INVALIDA"));
        (await Guardar("SimitNit", new { encendido = true, proveedor = "sin_contrato", modo = "HorasFijas", horas = new[] { "07:00" } })).Should().Be((422, "PROVEEDOR_NO_CONECTADO"));
        (await Guardar("SimitPlaca", new { encendido = true, proveedor = "otra", modo = "HorasFijas", horas = new[] { "07:00" } })).Should().Be((422, "PROVEEDOR_NO_ATIENDE"));

        var sinCanales = await cliente.ActivarConsultasAsync(new ActivarConsultasRequest(), Cabeceras(empresa), cancellationToken: Ct);
        (sinCanales.Estado, Json(sinCanales.Json).GetProperty("code").GetString()).Should().Be((422, "SIN_CANALES"));

        (await Guardar("SimitNit", new { encendido = true, proveedor = "prueba", modo = "HorasFijas", horas = new[] { "07:00", "13:30" }, soloDiasHabiles = true })).Should().Be((204, null));
        (await api.EnDbAsync(db => db.ConfiguracionesEmpresa.AnyAsync(c => c.TenantId == empresa, Ct))).Should().BeTrue("al guardar se registra la empresa");

        var activada = await cliente.ActivarConsultasAsync(new ActivarConsultasRequest(), Cabeceras(empresa), cancellationToken: Ct);
        activada.Estado.Should().Be(204);
        var activa = Json((await cliente.ObtenerConsultasAsync(new ObtenerConsultasRequest(), Cabeceras(empresa), cancellationToken: Ct)).Json);
        activa.GetProperty("estado").GetString().Should().Be("Activa");
        var canal = activa.GetProperty("canales").EnumerateArray().Single(c => c.GetProperty("canal").GetString() == "SimitNit");
        (canal.GetProperty("proveedor").GetString(), canal.GetProperty("soloDiasHabiles").GetBoolean()).Should().Be(("prueba", true));
        canal.GetProperty("horas").EnumerateArray().Select(h => h.GetString()).Should().Equal("07:00", "13:30");

        var pausada = await cliente.PausarConsultasAsync(new PausarConsultasRequest(), Cabeceras(empresa), cancellationToken: Ct);
        pausada.Estado.Should().Be(204);
        Json((await cliente.ObtenerConsultasAsync(new ObtenerConsultasRequest(), Cabeceras(empresa), cancellationToken: Ct)).Json).GetProperty("estado").GetString().Should().Be("Pausada");

        var sinConfig = await cliente.PausarConsultasAsync(new PausarConsultasRequest(), Cabeceras(Guid.NewGuid()), cancellationToken: Ct);
        sinConfig.Estado.Should().Be(404);
    }

    [Fact]
    public async Task HU14778_AC2_ObtenerConsultas_EsIgualAlRest()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = await ComparendosDePrueba.EmpresaAsync(api);

        var porGrpc = await api.ClienteGrpcAdmin().ObtenerConsultasAsync(new ObtenerConsultasRequest(), Cabeceras(empresa), cancellationToken: Ct);
        var porRest = await Super.GetStringAsync($"/api/v1/comparendos/admin/empresas/{empresa}/consultas", Ct);

        porGrpc.Json.Should().Be(porRest);
    }

    // ── AC4: auditoría con el usuario de Trámites ────────────────────────────────────────────────────────────

    [Fact]
    public async Task HU14778_AC4_LaAuditoria_RegistraAlUsuarioDeTramites_NoAlServicio()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        var numero = NitNuevo();
        var (_, creado) = await CrearNitAsync(empresa, numero);
        var id = creado.GetProperty("id").GetGuid();
        await api.ClienteGrpcAdmin().EditarNitAsync(new EditarNitRequest { NitId = id.ToString(), Json = Cuerpo(new { activo = false }) }, Cabeceras(empresa), cancellationToken: Ct);
        await api.ClienteGrpcAdmin().GuardarCanalConsultaAsync(new GuardarCanalConsultaRequest { Canal = "SimitNit", Json = Cuerpo(new { encendido = true, proveedor = "prueba", modo = "HorasFijas", horas = new[] { "07:00" } }) }, Cabeceras(empresa), cancellationToken: Ct);
        await api.ClienteGrpcAdmin().EliminarNitAsync(new EliminarNitRequest { NitId = id.ToString() }, Cabeceras(empresa), cancellationToken: Ct);
        await api.ClienteGrpcAdmin().ListarNitsAsync(new ListarNitsRequest(), Cabeceras(empresa), cancellationToken: Ct);

        var filas = await api.EnDbAsync(db => db.AuditoriasConfiguracion.AsNoTracking().Where(a => a.TenantId == empresa).ToListAsync(Ct));

        filas.Select(a => (a.Entidad, a.Accion)).Should().Contain([
            ("identificacion_monitoreada", "CREAR"), ("identificacion_monitoreada", "DESACTIVAR"), ("identificacion_monitoreada", "ELIMINAR"),
            ("configuracion_consulta_canal", "GUARDAR"), ("lectura_superadmin", "LEER")]);
        filas.Should().OnlyContain(a => a.UsuarioId == Actor && a.UsuarioNombre == ActorCorreo, "todo queda a nombre de la persona de Trámites, ni el servicio ni un id vacío");
        var nit = await api.EnDbAsync(db => db.IdentificacionesMonitoreadas.SingleAsync(n => n.Id == id, Ct));
        (nit.CreadoPor, nit.ActualizadoPor).Should().Be((Actor, Actor));
    }

    // ── AC5: seguridad ───────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task HU14778_AC5_SinTokenScopeActorOConTokenDeUsuario_SeRechaza()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();

        async Task<StatusCode> Codigo(Metadata cabeceras)
        {
            var ex = await FluentActions.Awaiting(() => api.ClienteGrpcAdmin().ListarNitsAsync(new ListarNitsRequest(), cabeceras, cancellationToken: Ct).ResponseAsync).Should().ThrowAsync<RpcException>();
            return ex.Which.StatusCode;
        }

        (await Codigo(new Metadata { { "x-flit-tenant-id", empresa.ToString() } })).Should().Be(StatusCode.Unauthenticated, "sin token");
        (await Codigo(Cabeceras(empresa, scope: "platform.comparendos.metricas"))).Should().Be(StatusCode.PermissionDenied, "el scope de leer métricas no escribe configuración");
        (await Codigo(Cabeceras(empresa, scope: "platform.consultas"))).Should().Be(StatusCode.PermissionDenied, "scope de otro servicio");
        var tokenUsuario = new Metadata
        {
            { "authorization", $"Bearer {api.Token(new UsuarioDePrueba(empresa, [], SuperAdmin: true))}" }, { "x-flit-tenant-id", empresa.ToString() },
            { ComparendosAdminGrpcService.ActorIdMetadata, Actor.ToString() },
        };
        (await Codigo(tokenUsuario)).Should().Be(StatusCode.Unauthenticated, "un token de usuario nunca sirve, ni siquiera el de un SuperAdmin");
        var sinEmpresa = new Metadata { { "authorization", $"Bearer {api.TokenServicio(Scope)}" }, { ComparendosAdminGrpcService.ActorIdMetadata, Actor.ToString() } };
        (await Codigo(sinEmpresa)).Should().Be(StatusCode.InvalidArgument, "sin la empresa");
        var sinActor = new Metadata { { "authorization", $"Bearer {api.TokenServicio(Scope)}" }, { "x-flit-tenant-id", empresa.ToString() } };
        (await Codigo(sinActor)).Should().Be(StatusCode.InvalidArgument, "sin quién hace el cambio no hay auditoría válida");

        var metricasConScopeAdmin = await FluentActions.Awaiting(() => api.ClienteGrpc().ListarMetricasPorNitAsync(new ListarMetricasPorNitRequest(), Cabeceras(empresa), cancellationToken: Ct).ResponseAsync).Should().ThrowAsync<RpcException>();
        metricasConScopeAdmin.Which.StatusCode.Should().Be(StatusCode.PermissionDenied, "los scopes no se mezclan en el otro sentido");
    }

    [Fact]
    public async Task HU14778_AC5_ElIdDelNitDebeSerUuid()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);

        var ex = await FluentActions.Awaiting(() => api.ClienteGrpcAdmin().EliminarNitAsync(new EliminarNitRequest { NitId = "no-es-uuid" }, Cabeceras(Guid.NewGuid()), cancellationToken: Ct).ResponseAsync).Should().ThrowAsync<RpcException>();

        ex.Which.StatusCode.Should().Be(StatusCode.InvalidArgument);
    }
}
