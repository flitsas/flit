using FluentAssertions;
using Flit.Tramites.Application.UseCases.CargaDocumentos;
using Flit.Tramites.Application.UseCases.CargaDocumentos.Proceso;
using Flit.Tramites.Domain.Repositories;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.CargaDocumentos;

/// <summary>HU #15001 — punto de entrada del análisis: <c>subiendo → en_cola</c>, del dueño y de su compañía.</summary>
public sealed class IniciarLoteCargaDocumentosHandlerTests
{
    private sealed class RepoIniciar(IniciarLoteCargaEstado estado) : ICargaDocumentosProcesoRepository
    {
        public (Guid Lote, Guid Tenant, Guid Principal)? Llamada { get; private set; }

        public Task<IniciarLoteCargaEstado> IniciarAsync(Guid loteId, Guid tenantId, Guid principalKey, DateTimeOffset ahora, CancellationToken ct = default)
        {
            Llamada = (loteId, tenantId, principalKey);
            return Task.FromResult(estado);
        }

        public Task<ArchivoLoteReclamado?> ReclamarSiguienteArchivoAsync(string reclamante, int leaseSegundos, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> GuardarAnalisisAsync(Guid tenantId, Guid loteId, Guid archivoId, ResultadoAnalisisArchivo resultado, DateTimeOffset ahora, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> MarcarErrorAsync(Guid tenantId, Guid loteId, Guid archivoId, string codigo, short intentos, DateTimeOffset ahora, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> ReprogramarAsync(Guid tenantId, Guid loteId, Guid archivoId, short intentos, DateTimeOffset reintentoEn, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<LoteAnalisisCerrado>> CerrarLotesAnalizadosAsync(int max, int retencionHoras, DateTimeOffset ahora, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ProcedureInstanceRef>> ObtenerReferenciasDelLoteAsync(Guid loteId, Guid tenantId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static readonly Guid Usuario = Guid.NewGuid();
    private static readonly Guid Compania = Guid.NewGuid();

    [Fact]
    public async Task Inicia_con_la_compania_y_el_dueno_del_principal()
    {
        var repo = new RepoIniciar(IniciarLoteCargaEstado.Iniciado);
        var lote = Guid.NewGuid();

        var error = await new IniciarLoteCargaDocumentosHandler(repo).HandleAsync(
            CargaDocumentosPrincipal.DeUsuario(Usuario, CargaDocumentosPerfil.Gestor, Compania), lote, TestContext.Current.CancellationToken);

        error.Should().BeNull();
        repo.Llamada.Should().Be((lote, Compania, Usuario));
    }

    [Theory]
    [InlineData(IniciarLoteCargaEstado.LoteNoEncontrado, "lote_no_encontrado")]
    [InlineData(IniciarLoteCargaEstado.SinArchivos, "lote_sin_archivos")]
    [InlineData(IniciarLoteCargaEstado.NoAdmite, "lote_no_admite_archivos")]
    public async Task Traduce_cada_estado_a_su_error_de_negocio(IniciarLoteCargaEstado estado, string codigo)
    {
        var error = await new IniciarLoteCargaDocumentosHandler(new RepoIniciar(estado)).HandleAsync(
            CargaDocumentosPrincipal.DeUsuario(Usuario, CargaDocumentosPerfil.Gestor, Compania), Guid.NewGuid(), TestContext.Current.CancellationToken);

        error!.Codigo.Should().Be(codigo);
    }

    [Fact]
    public async Task Sin_compania_elegida_es_no_encontrado_y_no_toca_la_base()
    {
        var repo = new RepoIniciar(IniciarLoteCargaEstado.Iniciado);

        var error = await new IniciarLoteCargaDocumentosHandler(repo).HandleAsync(
            CargaDocumentosPrincipal.DeUsuario(Usuario, CargaDocumentosPerfil.SuperAdmin, null), Guid.NewGuid(), TestContext.Current.CancellationToken);

        error!.Codigo.Should().Be("lote_no_encontrado");
        repo.Llamada.Should().BeNull();
    }
}
