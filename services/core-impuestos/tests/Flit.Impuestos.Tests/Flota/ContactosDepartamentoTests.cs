using System.Text;
using Flit.Impuestos.Api.Modulos.Contactos;
using Flit.Impuestos.Api.Persistence;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain.Liquidaciones;
using Flit.Impuestos.Tests.Api;
using Flit.Impuestos.Tests.Ejecucion;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Flit.Impuestos.Tests.Flota;

/// <summary>
/// HU #14959 (D1, D3; M5 <c>ContactosPorDepartamento</c>) — contactos de liquidación por compañía y departamento, cifrados: el
/// respaldo viejo pasa a un contacto «General» para todos los departamentos y las columnas <c>*_respaldo</c> desaparecen; la base
/// no admite un departamento en dos contactos; al liquidar, el contacto del departamento (o el general) completa solo lo que el
/// RUNT no trae (D7=b) y la ejecución guarda el origen de cada campo y el nombre del contacto.
/// </summary>
/// <example>
/// <code>
/// await SembrarContactoAsync(api, empresa, "Sede Antioquia", ["05"], correo: "flota.antioquia@empresa.test", ct: ct);
/// var item = await LiquidarAsync(api, empresa, "ANT001", ct);
/// </code>
/// </example>
public sealed class ContactosDepartamentoTests
{
    // ------------------------------------------------------------------ D1

    [Fact]
    public async Task D1_el_respaldo_pendiente_pasa_a_un_contacto_general_cifrado_y_las_columnas_ya_no_existen()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await SqlFlota.EjecutarAsync(api,
            "INSERT INTO impuestos.contactos_respaldo_pendientes (tenant_id, direccion, correo, telefono) VALUES (@e, 'CL 1 2 3', 'flota@empresa.test', '6011234567')",
            ct, ("e", empresa));

        await using (var scope = api.App.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<MigradorContactosRespaldo>().MigrarAsync(ct);

        await using var db = api.Contexto(empresa);
        var general = await db.Set<ContactoLiquidacion>().AsNoTracking().SingleAsync(ct);
        general.Nombre.Should().Be("General");
        general.AplicaTodos.Should().BeTrue();
        Encoding.UTF8.GetString(general.CorreoCifrado!).Should().NotContain("flota@empresa.test", "va cifrado");
        var proteccion = api.App.Services.GetRequiredService<IProteccionImpuestos>();
        proteccion.DesprotegerPii(general.CorreoCifrado!).Should().Be("flota@empresa.test");
        proteccion.DesprotegerPii(general.DireccionCifrada!).Should().Be("CL 1 2 3");
        proteccion.DesprotegerPii(general.TelefonoCifrado!).Should().Be("6011234567");
        (await SqlFlota.FilasAsync(api, "SELECT 1 FROM impuestos.contactos_respaldo_pendientes WHERE tenant_id = @e", ct, ("e", empresa))).Should().BeEmpty();
        (await SqlFlota.FilasAsync(api,
            "SELECT column_name FROM information_schema.columns WHERE table_schema = 'impuestos' AND table_name = 'configuracion_empresa' AND column_name LIKE '%respaldo'", ct))
            .Should().BeEmpty();
    }

    [Fact]
    public async Task D1_la_base_rechaza_un_departamento_en_dos_contactos()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await SembrarContactoAsync(api, empresa, "Sede Norte", ["05"], correo: "norte@empresa.test", ct: ct);

        var otra = () => SembrarContactoAsync(api, empresa, "Sede Centro", ["05"], correo: "centro@empresa.test", ct: ct);

        (await otra.Should().ThrowAsync<DbUpdateException>()).Which.InnerException.Should().BeOfType<PostgresException>()
            .Which.ConstraintName.Should().Be("ux_contacto_departamento");
    }

    // ------------------------------------------------------------------ D3

    [Fact]
    public async Task D3_el_contacto_del_departamento_completa_el_correo_que_el_runt_no_trae()
    {
        var ct = TestContext.Current.CancellationToken;
        var runt = new RuntDePrueba { Responder = _ => new Flit.Impuestos.Api.Modulos.Ejecucion.ConsultaRunt.Encontrado(RuntDePrueba.Antioquia() with { Correo = null }) };
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        await SembrarContactoAsync(api, empresa, "General", [], aplicaTodos: true, correo: "general@empresa.test", ct: ct);
        await SembrarContactoAsync(api, empresa, "Sede Antioquia", ["05"], correo: "flota.antioquia@empresa.test", ct: ct);

        var item = await LiquidarAsync(api, empresa, "ANT001", ct);

        item.OrigenCorreo.Should().Be("CONFIGURACION");
        item.ContactoNombre.Should().Be("Sede Antioquia");
        item.OrigenTelefono.Should().Be("RUNT");
        item.OrigenDireccion.Should().Be("RUNT");
    }

    [Fact]
    public async Task D3_el_runt_con_el_campo_gana_y_sin_contacto_propio_aplica_el_general()
    {
        var ct = TestContext.Current.CancellationToken;
        var runt = new RuntDePrueba { Responder = _ => new Flit.Impuestos.Api.Modulos.Ejecucion.ConsultaRunt.Encontrado(RuntDePrueba.Antioquia() with { Direccion = null }) };
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);
        await SembrarContactoAsync(api, empresa, "General", [], aplicaTodos: true, correo: "general@empresa.test", direccion: "KR 7 8 9", ct: ct);

        var item = await LiquidarAsync(api, empresa, "ANT001", ct);

        item.OrigenCorreo.Should().Be("RUNT", "el RUNT trae el correo");
        item.OrigenDireccion.Should().Be("CONFIGURACION");
        item.ContactoNombre.Should().Be("General");
        item.ContactoId.Should().NotBeNull();
        using var r = await api.Cliente(api.Token(empresa: empresa, permisos: [Permisos.LiquidacionesVer]))
            .GetAsync("/api/v1/impuestos/liquidaciones/placas/ANT001/ejecuciones", ct);
        var texto = await r.Content.ReadAsStringAsync(ct);
        using var json = System.Text.Json.JsonDocument.Parse(texto);
        var contacto = json.RootElement.GetProperty("items")[0].GetProperty("contacto");
        contacto.GetProperty("nombre").GetString().Should().Be("General");
        contacto.GetProperty("origenDireccion").GetString().Should().Be("CONFIGURACION");
        contacto.GetProperty("origenCorreo").GetString().Should().Be("RUNT");
    }

    [Fact]
    public async Task D3_sin_contacto_ni_dato_el_origen_es_ninguno()
    {
        var ct = TestContext.Current.CancellationToken;
        var runt = new RuntDePrueba { Responder = _ => new Flit.Impuestos.Api.Modulos.Ejecucion.ConsultaRunt.Encontrado(RuntDePrueba.Antioquia() with { Telefono = null }) };
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), runt);
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        await EntornoEjecucion.SembrarEmpresaAsync(api, empresa, ct);

        var item = await LiquidarAsync(api, empresa, "ANT001", ct);

        item.OrigenTelefono.Should().BeNull("sin contacto ni dato del RUNT: «Ninguno»");
        item.ContactoNombre.Should().BeNull();
    }

    [Fact]
    public async Task D3_resolucion_por_departamento_general_o_ninguno()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var api = await EntornoEjecucion.ConApiAsync(EntornoEjecucion.ProveedorQueAcepta(), new RuntDePrueba());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = Guid.NewGuid();
        var sinContactos = Guid.NewGuid();
        await SembrarContactoAsync(api, empresa, "General", [], aplicaTodos: true, telefono: "6010000", ct: ct);
        await SembrarContactoAsync(api, empresa, "Sede Antioquia", ["05"], correo: "a@empresa.test", ct: ct);
        var proteccion = api.App.Services.GetRequiredService<IProteccionImpuestos>();

        await using var db = api.Contexto(empresa);
        (await ResolucionContacto.ResolverAsync(db, proteccion, "05", ct))!.Nombre.Should().Be("Sede Antioquia");
        (await ResolucionContacto.ResolverAsync(db, proteccion, "13", ct))!.Nombre.Should().Be("General");
        (await ResolucionContacto.ResolverAsync(db, proteccion, null, ct))!.Nombre.Should().Be("General");
        await using var otra = api.Contexto(sinContactos);
        (await ResolucionContacto.ResolverAsync(otra, proteccion, "05", ct)).Should().BeNull("nunca el contacto de otra compañía");
    }

    internal static async Task<Guid> SembrarContactoAsync(
        ApiDePrueba api, Guid empresa, string nombre, string[] departamentos, bool aplicaTodos = false, string? correo = null,
        string? direccion = null, string? telefono = null, string? celular = null, string? departamentoDireccion = null, CancellationToken ct = default)
    {
        var proteccion = api.App.Services.GetRequiredService<IProteccionImpuestos>();
        await using var db = api.Contexto(empresa);
        var contacto = new ContactoLiquidacion
        {
            TenantId = empresa,
            Nombre = nombre,
            AplicaTodos = aplicaTodos,
            CorreoCifrado = correo is null ? null : proteccion.ProtegerPii(correo),
            DireccionCifrada = direccion is null ? null : proteccion.ProtegerPii(direccion),
            TelefonoCifrado = telefono is null ? null : proteccion.ProtegerPii(telefono),
            CelularCifrado = celular is null ? null : proteccion.ProtegerPii(celular),
            DepartamentoDireccion = departamentoDireccion,
            CreadoEn = DateTimeOffset.UtcNow,
            ActualizadoEn = DateTimeOffset.UtcNow,
        };
        db.Add(contacto);
        foreach (var d in departamentos)
            db.Add(new ContactoLiquidacionDepartamento { ContactoId = contacto.Id, TenantId = empresa, DepartamentoCodigo = d });
        await db.SaveChangesAsync(ct);
        return contacto.Id;
    }

    private static async Task<LiquidacionItem> LiquidarAsync(ApiDePrueba api, Guid empresa, string placa, CancellationToken ct)
    {
        var (_, items) = await EntornoEjecucion.SembrarLoteAsync(api, empresa, [placa], ct);
        await EntornoEjecucion.DespacharAsync(api, empresa, ct);
        await EntornoEjecucion.ProcesarColaAsync(api, ct);
        var item = await EntornoEjecucion.ItemAsync(api, empresa, items[0], ct);
        item.Estado.Should().Be(EstadoItem.Enviado, "la placa de Antioquia se envía");
        return item;
    }
}
