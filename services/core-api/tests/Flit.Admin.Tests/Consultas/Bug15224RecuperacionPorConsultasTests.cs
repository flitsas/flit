using Flit.Api.Consultas;
using Flit.Consultas.Grpc.V1;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Tramites.Application.Identity;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using FluentAssertions;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Flit.Admin.Tests.Consultas;

/// <summary>
/// Bug #15224 (K-00) — recuperación tras activar el flujo manual con el adaptador REAL <c>KyverumVerifyPorConsultas</c> y el
/// repositorio real (EF InMemory); solo core-consultas (gRPC) es simulado y responde «aprobado».
/// </summary>
[Trait("Bug", "15224")]
public sealed class Bug15224RecuperacionPorConsultasTests
{
    private const string KyvId = "kyv_15224";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FlitDbContext _db =
        new(new DbContextOptionsBuilder<FlitDbContext>().UseInMemoryDatabase($"flit-15224-{Guid.NewGuid()}").Options);
    private readonly CoreConsultasFalso _consultas = new();

    private async Task<ProcedureInstanceBiometricValidation> SembrarTrasActivarManualAsync()
    {
        var v = new ProcedureInstanceBiometricValidation
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            PartyRole = "comprador",
            Name = "Ana",
            DocumentType = "CC",
            DocumentNumber = "1",
            Email = "a@example.test",
            Status = BiometricEstados.EnProceso,
            Provider = BiometricProviders.Kyverum,
            KyverumVerificationId = KyvId,
            TokenHash = Guid.NewGuid().ToString("N"),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
            CreatedAt = DateTimeOffset.UtcNow.AddHours(-1),
        };
        v.ActivarFlujoManual(Guid.NewGuid(), DateTimeOffset.UtcNow, new string('b', 64));
        _db.Add(v);
        await _db.SaveChangesAsync(Ct);
        v.KyverumVerificationIdPrevious.Should().Be(KyvId, "precondición: el id previo se conservó");
        return v;
    }

    private (RecuperarAprobacionKyverumHandler Recuperacion, KyverumWebhookHandler Webhook) Handlers()
    {
        var repo = new ProcedureInstanceRepository(_db);
        var kyverum = new KyverumVerifyPorConsultas(new ValidacionIdentidadService.ValidacionIdentidadServiceClient(_consultas), _db);
        var events = Substitute.For<IIdentityValidationEventPublisher>();
        var audit = Substitute.For<IIdentityValidationAuditLog>();
        var applier = new IdentityValidationResultApplier(events);
        var recuperacion = new RecuperarAprobacionKyverumHandler(repo, kyverum, applier, events, audit);
        var webhook = new KyverumWebhookHandler(
            repo, Substitute.For<IWebhookSecretProtector>(), kyverum, applier, audit,
            NullLogger<KyverumWebhookHandler>.Instance, rondas: null);
        return (recuperacion, webhook);
    }

    [Fact]
    public async Task Bug15224_K00_ActualizarDesdeKyverum_RecuperaLaAprobacion()
    {
        var v = await SembrarTrasActivarManualAsync();

        var (result, error) = await Handlers().Recuperacion.HandleAsync(new RecuperarAprobacionKyverumCommand(v.Id, Guid.NewGuid()), Ct);

        error.Should().BeNull("Kyverum ya aprobó la verificación previa (hoy: kyverum_no_disponible sin llamar a Consultas)");
        result!.Resultado.Should().Be(RecuperarAprobacionKyverumHandler.ResultadoAprobada);
        _consultas.Llamadas.Should().Be(1);
    }

    [Fact]
    public async Task Bug15224_K00_FilaMezcladaSinIdAnterior_ElCasoDePdn_SeRecupera()
    {
        // Como en PDN (FT2-0001526): el «aprobado» cayó sobre la fila ya manual y el id solo quedó en la auditoría.
        var v = await SembrarTrasActivarManualAsync();
        v.Status = BiometricEstados.Aprobado;
        v.ValidatedAt = DateTimeOffset.UtcNow.AddDays(-4);
        v.KyverumVerificationIdPrevious = null;
        _db.IdentityValidationAudits.Add(new IdentityValidationAuditEvent
        {
            Id = Guid.NewGuid(), TenantId = v.TenantId, ValidationId = v.Id, KyverumVerificationId = KyvId,
            Stage = IdentityValidationAuditStages.KyverumCanceladoPorManual, Outcome = "ok",
            OccurredAt = DateTimeOffset.UtcNow.AddDays(-4),
        });
        await _db.SaveChangesAsync(Ct);

        var (result, error) = await Handlers().Recuperacion.HandleAsync(new RecuperarAprobacionKyverumCommand(v.Id, Guid.NewGuid()), Ct);

        error.Should().BeNull("es el botón «Actualizar desde Kyverum» del caso real");
        result!.Resultado.Should().Be(RecuperarAprobacionKyverumHandler.ResultadoAprobada);
        var fila = await _db.Set<ProcedureInstanceBiometricValidation>().AsNoTracking().SingleAsync(x => x.Id == v.Id, Ct);
        fila.Provider.Should().Be(BiometricProviders.Kyverum);
        fila.KyverumVerificationId.Should().Be(KyvId, "con el id restaurado se puede descargar el certificado");
    }

    private sealed class CoreConsultasFalso : CallInvoker
    {
        public int Llamadas { get; private set; }

        public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request)
        {
            Llamadas++;
            object respuesta = new ConsultarEstadoValidacionResponse
            {
                Encontrada = true, Status = "aprobado", Score = 91, RawPayloadSanitized = "{}",
            };
            return new AsyncUnaryCall<TResponse>(
                Task.FromResult((TResponse)respuesta), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { });
        }

        public override TResponse BlockingUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) => throw new NotSupportedException();

        public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) => throw new NotSupportedException();

        public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options) => throw new NotSupportedException();

        public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options) => throw new NotSupportedException();
    }
}
