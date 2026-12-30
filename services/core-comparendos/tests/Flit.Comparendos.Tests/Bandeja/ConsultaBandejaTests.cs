using System.Collections.Concurrent;
using System.Data.Common;
using System.Net.Http.Json;
using System.Text.Json;
using Flit.Comparendos.Api.Persistence;
using Flit.Comparendos.Api.Persistence.Modelo;
using Flit.Comparendos.Api.Plataforma;
using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Tests.Api;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Flit.Comparendos.Tests.Api.ComparendosDePrueba;

namespace Flit.Comparendos.Tests.Bandeja;

/// <summary>La API que además guarda lo que le pregunta a la base.</summary>
public sealed class ApiConConsultas : ApiConFuente
{
    public ConcurrentQueue<string> Consultas { get; } = new();

    protected override void Reemplazar(IServiceCollection services)
    {
        base.Reemplazar(services);
        services.ConfigureDbContext<ComparendosDb>(o => o.AddInterceptors(new Escucha(Consultas)));
    }

    private sealed class Escucha(ConcurrentQueue<string> consultas) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            consultas.Enqueue(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}

/// <summary>Las filas de la bandeja y del Excel: con qué derecho de petición y qué carta sale cada comparendo, y cómo se le piden a la base.</summary>
public sealed class ConsultaBandejaTests(ApiConConsultas api) : IClassFixture<ApiConConsultas>
{
    private const string Base = "/api/v1/comparendos/comparendos";
    private static readonly DateOnly Hoy = new(2026, 10, 10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <remarks>
    /// Numerar los derechos de petición por comparendo (lo que hace EF con <c>FirstOrDefault()</c> de un objeto) recorre los de todas las
    /// empresas, y Postgres puede repetirlo por cada fila: con 40 filas y 20.000 en otra empresa tardaba 710 ms.
    /// </remarks>
    [Theory]
    [InlineData("?tamano=50")]
    [InlineData("?sinRespuestaFueraDePlazo=true")]
    [InlineData("?buscar=FORMA")]
    [InlineData("/excel?sinRespuestaFueraDePlazo=true")]
    public async Task LasFilas_NoNumeranLosDerechosDePeticionDeTodasLasEmpresas(string pedido)
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (cliente, _) = await ListaAsync("FORMA", new Caso(ConDp: true, ConCarta: true));
        api.Consultas.Clear();

        (await cliente.GetAsync($"{Base}{pedido}", Ct)).EnsureSuccessStatusCode();

        // La de las filas trae el comparendo y la respuesta de su derecho de petición; sin ella no se estaría mirando nada.
        api.Consultas.Should().Contain(s => s.Contains("nombre_infractor", StringComparison.Ordinal) && s.Contains("respuesta_origen", StringComparison.Ordinal));
        api.Consultas.Should().NotContain(s => s.Contains("ROW_NUMBER", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CadaComparendoSaleUnaVez_ConSuDerechoDePeticionYSuCarta_SiLosTiene()
    {
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (cliente, empresa) = await ListaAsync("FILA",
            new Caso(ConDp: false, ConCarta: false),
            new Caso(ConDp: true, ConCarta: true),
            new Caso(ConDp: true, ConCarta: false),
            // Dejó de aparecer antes de radicar: sin plazo, y eso solo se sabe por la fecha de la carta.
            new Caso(ConDp: true, ConCarta: true, SalioAntes: true),
            new Caso(ConDp: true, ConCarta: false, SalioAntes: true),
            new Caso(ConDp: true, ConCarta: false, DeOtraEmpresa: true));

        var r = await cliente.GetFromJsonAsync<JsonElement>($"{Base}?activos=todos&orden=numero&tamano=50", Ct);

        r.GetProperty("total").GetInt32().Should().Be(6);
        r.GetProperty("items").EnumerateArray().Select(f => (f.GetProperty("numero").GetString(), f.GetProperty("dpRadicado").GetString(), f.GetProperty("dpEstado").GetString(),
            f.GetProperty("plazoRespuesta") is { ValueKind: JsonValueKind.Object } p ? p.GetProperty("diasVencidos").GetInt32() : (int?)null)).Should().Equal(
            ("FILA-1", null, null, null),
            ("FILA-2", $"DP-{empresa:N}-2", "Enviado", 3),
            ("FILA-3", $"DP-{empresa:N}-3", "Enviado", 3),
            ("FILA-4", $"DP-{empresa:N}-4", "Enviado", null),
            ("FILA-5", $"DP-{empresa:N}-5", "Enviado", 3),
            ("FILA-6", null, null, null));
    }

    private sealed record Caso(bool ConDp, bool ConCarta, bool SalioAntes = false, bool DeOtraEmpresa = false);

    /// <summary>Una empresa con un comparendo por caso; los derechos de petición se enviaron y vencieron hace tres días.</summary>
    private async Task<(HttpClient Cliente, Guid Empresa)> ListaAsync(string prefijo, params Caso[] casos)
    {
        api.Reloj.Hoy(Hoy);
        var empresa = await EmpresaAsync(api, dp: true);
        await api.EnDbAsync(async db =>
        {
            var (organismo, recibida, n) = (await db.OrganismosTransito.Select(o => o.Id).FirstAsync(Ct), Hoy.AddDays(-20), 0);
            foreach (var caso in casos)
            {
                n++;
                var (id, radicado) = (Guid.NewGuid(), $"DP-{empresa:N}-{n}");
                db.Comparendos.Add(new Comparendo
                {
                    Id = id, TenantId = empresa, Numero = $"{prefijo}-{n}", NumeroNormalizado = $"{prefijo}{n}", TieneDp = caso.ConDp, CreadoEn = api.Reloj.Ahora, UltimoEventoEn = api.Reloj.Ahora,
                    Activo = !caso.SalioAntes, MotivoInactivacion = caso.SalioAntes ? MotivoInactivacion.DesaparecidoFuente : null, InactivadoEn = caso.SalioAntes ? api.Reloj.Ahora.AddDays(-25) : null,
                });
                if (!caso.ConDp)
                    continue;
                CartaDp? carta = null;
                if (caso.ConCarta)
                {
                    carta = new CartaDp { Id = Guid.NewGuid(), TenantId = empresa, Radicado = radicado, Total = 1, Estado = EstadoCartaDp.Enviada, FechaRadicacion = recibida, PropietarioDocumento = "900123456", OrganismoTransitoId = organismo, CreadoEn = api.Reloj.Ahora };
                    db.CartasDp.Add(carta);
                }

                db.DerechosPeticion.Add(new DerechoPeticion
                {
                    Id = Guid.NewGuid(), TenantId = caso.DeOtraEmpresa ? Guid.NewGuid() : empresa, ComparendoId = id, CartaId = carta?.Id, TipologiaId = Guid.NewGuid(), PlantillaVersionId = Guid.NewGuid(), Radicado = radicado,
                    OrganismoTransitoId = organismo, DocumentoArchivoId = Guid.NewGuid(), EstadoLegalAlRadicar = "EnTiempo", Estado = EstadoDp.Enviado, FechaRadicacion = recibida, FechaLimiteRespuestaOt = Hoy.AddDays(-3),
                    EnviadoPor = Guid.NewGuid(), CreadoEn = api.Reloj.Ahora,
                });
            }

            return await db.SaveChangesAsync(Ct);
        });
        return (api.Cliente(new UsuarioDePrueba(empresa, [Permisos.BandejaVer, Permisos.BandejaExportar])), empresa);
    }
}
