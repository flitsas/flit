using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances.Tracking;

// Épica #14781 — la trazabilidad de identidad en PDF: mismo origen que la pantalla y nada de tecnología.
public sealed class IdentityTrackingPdfContentTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid ValidationId = Guid.NewGuid();
    private static readonly Guid InstanceId = Guid.NewGuid();
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 14, 0, 0, TimeSpan.Zero);

    private readonly IProcedureInstanceRepository _repo = Substitute.For<IProcedureInstanceRepository>();

    private static IdentityAuditEventDto Evento(string stage, int minuto, string outcome = "ok", string? message = null,
        string? error = null) =>
        new(T0.AddMinutes(minuto), stage, outcome, null, null, null, null, null, error, message);

    private async Task<(TrackingPdfContent? Content, string? Error)> Generar(
        IReadOnlyList<IdentityAuditEventDto> eventos, Guid? tenantDeLaValidacion = null, ReviewerInfo? revisor = null)
    {
        var ct = TestContext.Current.CancellationToken;
        _repo.GetBiometricByIdAsync(ValidationId, Arg.Any<CancellationToken>()).Returns(new ProcedureInstanceBiometricValidation
        {
            Id = ValidationId,
            TenantId = tenantDeLaValidacion ?? TenantId,
            ProcedureInstanceId = InstanceId,
            Name = "Carlos Comprador",
            DocumentNumber = "1010101010",
        });
        _repo.ListIdentityAuditByValidationAsync(ValidationId, Arg.Any<CancellationToken>())
            .Returns(eventos.Select(e => new IdentityValidationAuditEvent
            {
                ValidationId = ValidationId, OccurredAt = e.OccurredAt, Stage = e.Stage, Outcome = e.Outcome, Message = e.Message,
                ErrorType = e.ErrorType, ProviderStatus = e.ProviderStatus, HttpStatus = e.HttpStatus,
            }).ToList());
        _repo.GetByIdAsync(InstanceId, TenantId, Arg.Any<CancellationToken>()).Returns(new ProcedureInstance
        {
            Id = InstanceId, TenantId = TenantId, ReferenceNumber = "FT1-0000999", Plate = "XYZ987",
        });
        _repo.GetTenantNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string> { [TenantId] = "Empresa Uno" });

        return await new GetIdentityTrackingPdfContentHandler(_repo).HandleAsync(
            TenantId, ValidationId,
            (r, _) => Task.FromResult(revisor is null ? r : r with
            {
                Events = r.Events.Select(e => e.Stage.StartsWith("manual_") ? e with { Revisor = revisor } : e).ToList(),
            }),
            new GetIdentityAuditByValidationHandler(_repo), ct);
    }

    [Fact]
    public async Task SinEventos_DevuelveContenidoVacioConRadicadoEIdentificacion()
    {
        var (content, error) = await Generar([]);

        error.Should().BeNull();
        content!.Rows.Should().BeEmpty();
        content.Header.Radicado.Should().Be("FT1-0000999");
        content.Header.Identificacion.Should().Contain("1010101010");
    }

    [Fact]
    public async Task Eventos_SalenEnOrdenAscendente()
    {
        var (content, _) = await Generar([Evento("webhook_applied", 5), Evento("send", 1), Evento("send_response", 2)]);

        content!.Rows.Select(r => r.Fecha).Should().BeInAscendingOrder();
        content.Rows.Select(r => r.Detalle.Split(':')[0]).Should().Equal("Envío de la validación", "Respuesta de la validación", "Resultado aplicado");
        content.Rows.Should().OnlyContain(r => r.Tipo == "evento");
    }

    [Fact]
    public async Task ValidacionDeOtroTenant_NoEncontrada()
    {
        var (content, error) = await Generar([Evento("send", 1)], tenantDeLaValidacion: Guid.NewGuid());

        content.Should().BeNull();
        error.Should().Be(GetIdentityTrackingPdfContentHandler.NoEncontrado);
    }

    [Fact]
    public async Task CodigosDesconocidos_SalenComoEtiquetaGenericaNeutra_NuncaCrudos()
    {
        var e = new IdentityAuditEventDto(
            T0, "etapa_rara_kyverum_v9", "resultado_raro_simulado", null, null, null, null, "estado_raro_migracion", "ErrorRaroManual", null);

        var (content, _) = await Generar([e]);

        var texto = content!.Rows.Single().Detalle;
        texto.Should().Be("Evento de la validación: Resultado no especificado — Error de la validación");
        texto.Should().NotContainAny("rara", "raro", "kyverum", "simulado", "migracion", "Manual");
    }

    [Theory]
    [InlineData("Worker: aún pendiente.", "Consulta de estado: OK — Aún pendiente")]
    [InlineData("Reconciliación on-demand: aún pendiente.", "Consulta de estado: OK — Aún pendiente")]
    [InlineData("Worker: enlace de captura vencido; validación terminalizada como expirada.", "Consulta de estado: OK — Enlace de captura vencido; la validación se cerró como expirada")]
    [InlineData("Respaldo del webhook: sincronizado (estado: en_proceso; intentos 2/3).", "Consulta de estado: OK — Estado sincronizado (intentos 2/3)")]
    [InlineData("Webhook de intento rechazado: NO terminal (Kyverum permite reintentos). Se reconcilia contra el resultado.", "Consulta de estado: OK — Intento rechazado; aún hay reintentos disponibles")]
    [InlineData("Webhook de intento rechazado ya contado (redelivery): no se recuenta.", "Consulta de estado: OK — Intento rechazado ya contado")]
    [InlineData("Create falló (transitorio): se encola para reintento.", "Consulta de estado: OK — El envío falló; se reintentará")]
    [InlineData("Resultado aplicado desde el webhook (firma válida, aprobado).", "Consulta de estado: OK — Resultado aplicado (aprobado)")]
    [InlineData("Reenvío manual de la prevalidación a wi***@flitsas.com.", "Consulta de estado: OK — Reenvío de la prevalidación a wi***@flitsas.com")]
    [InlineData("Mensaje nuevo del worker vía webhook con JSON", "Consulta de estado: OK — Mensaje nuevo del proceso vía notificación con datos")]
    public async Task MensajesRealesDeLaBitacora_SalenNeutros_SinJerga(string mensaje, string esperado)
    {
        var e = new IdentityAuditEventDto(T0, "reconcile", "ok", null, null, null, null, null, null, mensaje);

        var (content, _) = await Generar([e]);

        var detalle = content!.Rows.Single().Detalle;
        detalle.Should().Be(esperado);
        foreach (var p in TrackingPdfSaneo.PalabrasProhibidas)
            detalle.Should().NotContainEquivalentOf(p);
    }

    [Theory]
    [InlineData("Worker:")]
    [InlineData("Worker:   ")]
    public async Task MensajeQueQuedaVacioTrasElSaneo_NoDejaGuionColgante(string mensaje)
    {
        var e = new IdentityAuditEventDto(T0, "reconcile", "ok", null, null, null, null, null, null, mensaje);

        var (content, _) = await Generar([e]);

        var detalle = content!.Rows.Single().Detalle;
        detalle.Should().Be("Consulta de estado: OK");
        detalle.Should().NotEndWith("— ").And.NotEndWith("—");
    }

    [Fact]
    public async Task MensajeVacioTrasElSaneo_CaeAlEstadoDelProveedorSiLoHay()
    {
        var e = new IdentityAuditEventDto(T0, "reconcile", "ok", null, null, null, null, "enviado", null, "Worker:");

        var (content, _) = await Generar([e]);

        content!.Rows.Single().Detalle.Should().Be("Consulta de estado: OK — Estado: Enviado");
    }

    [Fact]
    public async Task ElCodigoHttpSeEscribeComoCodigo()
    {
        var e = new IdentityAuditEventDto(T0, "send_response", "ok", 200, null, null, null, null, null, null);

        var (content, _) = await Generar([e]);

        content!.Rows.Single().Detalle.Should().Be("Respuesta de la validación: OK (código 200)");
    }

    [Fact]
    public async Task EstadoDesconocidoDelProveedor_SaleGenerico()
    {
        var e = new IdentityAuditEventDto(T0, "send", "ok", null, null, null, null, "estado_raro_migracion", null, null);

        var (content, _) = await Generar([e]);

        content!.Rows.Single().Detalle.Should().Be("Envío de la validación: OK — Estado no especificado");
    }

    [Fact]
    public async Task ElPdfNuncaDiceProveedorKyverumNiManual_NiParaElSuperAdmin()
    {
        var revisor = new ReviewerInfo("Rita Revisora", "rita@flit.local", "Super Admin");
        var etapas = new[]
        {
            "send", "send_response", "send_error", "webhook_received", "webhook_applied", "reconcile", "expired",
            "manual_activado", "manual_aprobado", "manual_rechazado", "manual_captura_recibida", "manual_enlace_regenerado",
        };
        var eventos = etapas
            .Select((s, i) => Evento(s, i, outcome: "error", message: "Kyverum respondió; proveedor manual usuario 123e4567-e89b-12d3-a456-426614174000",
                error: i % 2 == 0 ? "KyverumException" : null))
            .ToList();

        var (content, _) = await Generar(eventos, revisor: revisor);

        var texto = string.Join("\n", content!.Rows.SelectMany(r => new[] { r.Tipo, r.Detalle, r.Quien, r.Motivo }));
        texto.Should().NotContainEquivalentOf("kyverum");
        texto.Should().NotContainEquivalentOf("proveedor");
        texto.Should().NotContainEquivalentOf("manual");
        texto.Should().NotContainEquivalentOf("simulad");
        texto.Should().NotContainEquivalentOf("migraci");
        texto.Should().NotContain("123e4567");
    }
}
