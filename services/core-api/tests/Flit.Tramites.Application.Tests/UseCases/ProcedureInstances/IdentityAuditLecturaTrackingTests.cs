using System.Text.Json;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Identity;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

/// <summary>
/// HU #14937 (autor, resultado, dedupe) y HU #14938 (acción sugerida) — Feature #14936, Épica #14913:
/// lectura de la trazabilidad de identidad.
/// </summary>
public sealed class IdentityAuditLecturaTrackingTests
{
    private static readonly Guid Usuario = Guid.Parse("019f1111-2222-7333-8444-555566667777");
    private static readonly Guid ValidationId = Guid.NewGuid();
    private static readonly Guid TenantId = Guid.NewGuid();
    private static int _min;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static IdentityValidationAuditEvent Ev(
        string stage, string outcome = "ok", string? detail = null, string? provider = null) => new()
    {
        OccurredAt = DateTimeOffset.Parse("2026-12-10T10:00:00Z").AddMinutes(_min++),
        Stage = stage,
        Outcome = outcome,
        Detail = detail,
        ProviderStatus = provider,
    };

    private static List<IdentityAuditEventDto> Leer(params IdentityValidationAuditEvent[] events)
    {
        var repo = Substitute.For<IProcedureInstanceRepository>();
        repo.GetBiometricByIdAsync(ValidationId, Arg.Any<CancellationToken>())
            .Returns(new ProcedureInstanceBiometricValidation { Id = ValidationId, TenantId = TenantId });
        repo.ListIdentityAuditByValidationAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(events);
        var (res, _) = new GetIdentityAuditByValidationHandler(repo).HandleAsync(TenantId, ValidationId).GetAwaiter().GetResult();
        return res!.Events.ToList();
    }

    private static IReviewerDirectory Directorio(string nombre)
    {
        var d = Substitute.For<IReviewerDirectory>();
        d.ResolveAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(ci => (IReadOnlyDictionary<Guid, ReviewerInfo>)new Dictionary<Guid, ReviewerInfo>
            {
                [Usuario] = new ReviewerInfo(nombre, "x@flit.co", "Super Admin"),
            });
        return d;
    }

    // ── HU #14937: autor ─────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(IdentityValidationAuditStages.Send)]
    [InlineData(IdentityValidationAuditStages.Resend)]
    public void ExtraerUsuario_ahora_cubre_send_y_resend(string stage) =>
        IdentityAuditRevisor.ExtraerUsuario(stage, $"correo_destino=a***@x.co; usuario={Usuario}").Should().Be(Usuario);

    [Fact]
    public async Task SuperAdmin_ve_el_autor_del_reenvio_pero_no_se_filtra_el_guid()
    {
        var res = new IdentityAuditResponse(ValidationId, Leer(
            Ev(IdentityValidationAuditStages.Resend, detail: $"correo_destino=a***@x.co; encolado=False; usuario={Usuario}")));

        var sa = await IdentityAuditRevisor.AplicarAsync(res, Directorio("Ana Gestora"), TestContext.Current.CancellationToken);

        var e = sa.Events.Single();
        e.Autor.Should().Be("Ana Gestora");
        e.Revisor.Should().BeNull("Revisor sigue siendo solo de los eventos manuales");
        JsonSerializer.Serialize(sa).Should().NotContain(Usuario.ToString());
    }

    [Fact]
    public void Quien_no_es_SuperAdmin_recibe_autor_null_en_send_y_resend()
    {
        var eventos = Leer(
            Ev(IdentityValidationAuditStages.Send, detail: $"usuario={Usuario}"),
            Ev(IdentityValidationAuditStages.Resend, detail: $"encolado=False; usuario={Usuario}"));

        var cliente = IdentityAuditParaCliente.Aplicar(eventos);

        cliente.Should().HaveCount(2).And.OnlyContain(e => e.Autor == null);
        JsonSerializer.Serialize(cliente).Should().NotContain(Usuario.ToString());
    }

    [Fact]
    public async Task Historico_sin_usuario_en_el_detalle_deja_autor_null()
    {
        var res = new IdentityAuditResponse(ValidationId, Leer(
            Ev(IdentityValidationAuditStages.Resend, detail: "correo_destino=a***@x.co; encolado=False")));

        var sa = await IdentityAuditRevisor.AplicarAsync(res, Directorio("Ana"), TestContext.Current.CancellationToken);

        sa.Events.Single().Autor.Should().BeNull();
    }

    [Fact]
    public async Task El_autor_del_manual_sale_del_revisor()
    {
        var res = new IdentityAuditResponse(ValidationId, Leer(
            Ev(IdentityValidationAuditStages.ManualAprobado, "approved", $"usuario={Usuario}; valid_until=x")));

        var sa = await IdentityAuditRevisor.AplicarAsync(res, Directorio("Ana"), TestContext.Current.CancellationToken);

        sa.Events.Single().Autor.Should().Be("Ana");
        sa.Events.Single().Revisor!.Name.Should().Be("Ana");
    }

    // ── HU #14937: resultado ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void Resultado_por_evento_segun_el_contrato()
    {
        var e = Leer(
            Ev(IdentityValidationAuditStages.Send),
            Ev(IdentityValidationAuditStages.WebhookReceived, "received"),
            Ev(IdentityValidationAuditStages.WebhookReceived, "pendiente", "attempt_key=a; conteo=1/3", "validation.rejected"),
            Ev(IdentityValidationAuditStages.WebhookReceived, "pendiente", "attempt_key=b; conteo=3/3", "validation.rejected"),
            Ev(IdentityValidationAuditStages.WebhookApplied, "rechazado", provider: "validation.rejected"),
            Ev(IdentityValidationAuditStages.WebhookApplied, "en_proceso", provider: "validation.reopened"),
            Ev(IdentityValidationAuditStages.WebhookApplied, "aprobado", provider: "validation.approved"));

        e.Select(x => x.Resultado).Should().Equal(
            null, null, "intento_rechazado", null, "rechazado", "nueva_validacion", "aprobado");
    }

    [Fact]
    public void Manual_aprobado_y_rechazado_dan_resultado_y_el_cliente_lo_conserva_tras_traducir()
    {
        var eventos = Leer(
            Ev(IdentityValidationAuditStages.ManualRechazado, "rechazado", $"usuario={Usuario}; motivo=imagen_borrosa; expira_at=x"),
            Ev(IdentityValidationAuditStages.ManualCapturaRecibida, "received"),
            Ev(IdentityValidationAuditStages.ManualAprobado, "approved", $"usuario={Usuario}"));

        eventos.Select(x => x.Resultado).Should().Equal("rechazado", null, "aprobado");

        var cliente = IdentityAuditParaCliente.Aplicar(eventos);
        cliente.Select(x => (x.Stage, x.Resultado)).Should().Equal(
            ("webhook_applied", "rechazado"), ("webhook_received", null), ("webhook_applied", "aprobado"));
        cliente[0].AccionSugerida.Should().Be("Pide tomar la foto con buena luz y la cámara quieta.");
    }

    [Fact]
    public void Cliente_conserva_resultado_de_Kyverum_aunque_se_oculte_el_estado_del_proveedor()
    {
        var eventos = Leer(Ev(IdentityValidationAuditStages.WebhookApplied, "en_proceso", provider: "validation.reopened"));

        var cliente = IdentityAuditParaCliente.Aplicar(eventos);

        cliente.Single().ProviderStatus.Should().BeNull();
        cliente.Single().Resultado.Should().Be("nueva_validacion");
    }

    // ── HU #14937: dedupe ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void El_mismo_resultado_repetido_en_la_misma_ronda_queda_una_sola_vez()
    {
        var e = Leer(
            Ev(IdentityValidationAuditStages.Send),
            Ev(IdentityValidationAuditStages.WebhookApplied, "aprobado"),
            Ev(IdentityValidationAuditStages.WebhookApplied, "aprobado"),
            Ev(IdentityValidationAuditStages.Reconcile, "aprobado"));

        e.Select(x => x.Stage).Should().Equal("send", "webhook_applied");
    }

    [Fact]
    public void Bug15224_La_aprobacion_que_solo_llego_por_consulta_se_narra()
    {
        var e = Leer(
            Ev(IdentityValidationAuditStages.Send),
            Ev(IdentityValidationAuditStages.Reconcile, "pendiente", "sondeo=1"),
            Ev(IdentityValidationAuditStages.Reconcile, "aprobado", "sondeo=2"));

        e[^1].Resultado.Should().Be("aprobado");
    }

    [Fact]
    public void Dos_rechazos_en_rondas_distintas_se_conservan()
    {
        var e = Leer(
            Ev(IdentityValidationAuditStages.Send),
            Ev(IdentityValidationAuditStages.WebhookApplied, "rechazado"),
            Ev(IdentityValidationAuditStages.Resend),
            Ev(IdentityValidationAuditStages.WebhookApplied, "rechazado"));

        e.Count(x => x.Resultado == "rechazado").Should().Be(2);
    }

    // ── HU #14938: acción sugerida y motivo ──────────────────────────────────────────────────────

    [Theory]
    [InlineData("imagen_borrosa", "Pide tomar la foto con buena luz y la cámara quieta.")]
    [InlineData("rostro_no_coincide", "Confirma que quien hace la validación sea el titular del documento y reenvía el enlace.")]
    [InlineData("documento_ilegible_o_incompleto", "Pide fotografiar el documento completo, sin reflejos ni bordes cortados.")]
    [InlineData("documento_no_corresponde", "Verifica que la persona use su propio documento, el mismo del trámite.")]
    [InlineData("firma_ilegible_o_no_corresponde", "Pide firmar de nuevo con trazo claro, igual a la firma del documento.")]
    [InlineData("captura_fuera_de_encuadre", "Pide alejar la cámara y encuadrar el rostro completo.")]
    public void Rechazo_manual_trae_la_accion_de_su_motivo(string codigo, string accion)
    {
        var e = Leer(Ev(IdentityValidationAuditStages.ManualRechazado, "rechazado", $"usuario={Usuario}; motivo={codigo}; expira_at=x"))
            .Single();

        e.AccionSugerida.Should().Be(accion);
        e.RejectionReasonLabel.Should().Be(ManualRejectionReasons.LabelFor(codigo));
        ManualRejectionReasons.Todos.Single(r => r.Code == codigo).Action.Should().Be(accion);
    }

    [Fact]
    public void Rechazo_de_Kyverum_trae_la_accion_generica_y_el_motivo_del_detalle()
    {
        var e = Leer(Ev(IdentityValidationAuditStages.WebhookApplied, "rechazado",
            "attempt_key=a; motivo=La verificación del documento no fue exitosa.")).Single();

        e.AccionSugerida.Should().Be("Revisa el motivo con la persona y envía un enlace nuevo.");
        e.RejectionReasonLabel.Should().Be("La verificación del documento no fue exitosa.");
    }

    [Fact]
    public void Rechazo_sin_motivo_deja_label_null_y_mantiene_la_accion_generica()
    {
        var e = Leer(Ev(IdentityValidationAuditStages.WebhookApplied, "rechazado", "attempt_key=a")).Single();

        e.RejectionReasonLabel.Should().BeNull();
        e.AccionSugerida.Should().Be(ManualRejectionReasons.AccionGenerica);
    }

    [Fact]
    public void Con_rondas_agotadas_el_rechazo_no_pide_otro_enlace()
    {
        var e = Leer(
            Ev(IdentityValidationAuditStages.WebhookApplied, "rechazado", "attempt_key=a; motivo=No se pudo verificar."),
            Ev(IdentityValidationAuditStages.RoundExhausted, "rechazado", "ronda=2; motivo=limite_rondas_alcanzado"));

        e.Single(x => x.Resultado == "rechazado").AccionSugerida.Should().Be(ManualRejectionReasons.AccionSinRondas);
    }

    [Fact]
    public void Intento_rechazado_toma_el_motivo_del_reconcile_que_lo_enriquecio()
    {
        var e = Leer(
            Ev(IdentityValidationAuditStages.WebhookReceived, "pendiente", "attempt_key=a; conteo=1/3", "validation.rejected"),
            Ev(IdentityValidationAuditStages.Reconcile, "en_proceso", "validado_at=x; motivo=coincidencia facial insuficiente"));

        e[0].Resultado.Should().Be("intento_rechazado");
        e[0].RejectionReasonLabel.Should().Be("coincidencia facial insuficiente");
        e[0].AccionSugerida.Should().NotBeNull();
        e[1].AccionSugerida.Should().BeNull("solo los eventos con resultado de rechazo llevan acción");
    }

    [Fact]
    public void Eventos_sin_rechazo_no_llevan_accion_ni_motivo()
    {
        var e = Leer(
            Ev(IdentityValidationAuditStages.WebhookApplied, "aprobado", "motivo=x"),
            Ev(IdentityValidationAuditStages.Send));

        e.Should().OnlyContain(x => x.AccionSugerida == null && x.RejectionReasonLabel == null);
    }

    [Fact]
    public void El_catalogo_conserva_code_y_label_y_el_correo_sigue_usando_la_etiqueta()
    {
        var json = JsonSerializer.Serialize(ManualRejectionReasons.Todos, Web);

        json.Should().Contain("\"code\":\"imagen_borrosa\"").And.Contain("\"label\":\"Imagen borrosa\"").And.Contain("\"action\":");
        ManualRejectionReasons.Todos.Should().HaveCount(6);
        ManualRejectionReasons.LabelFor("imagen_borrosa").Should().Be("Imagen borrosa");
    }

    // ── ronda_rechazada (Kyverum cierra la ronda en rechazo final) ───────────────────────────────

    [Fact]
    public void Ronda_rechazada_sola_es_el_rechazo_terminal_con_accion_generica_y_el_cliente_lo_conserva()
    {
        var e = Leer(
            Ev(IdentityValidationAuditStages.Send),
            Ev(IdentityValidationAuditStages.Reconcile, "pendiente", "validado_at=x; sondeo=1/10"),
            Ev(IdentityValidationAuditStages.RoundRejected, "rechazado", "ronda=1; intentos=3/3", "rechazado"),
            Ev(IdentityValidationAuditStages.RoundReissued, "ok", "ronda=2"),
            Ev(IdentityValidationAuditStages.Resend));

        var r = e.Single(x => x.Stage == "ronda_rechazada");
        r.Resultado.Should().Be("rechazado");
        r.RejectionReasonLabel.Should().BeNull();
        r.AccionSugerida.Should().Be(ManualRejectionReasons.AccionEnlaceYaEnviado);

        IdentityAuditParaCliente.Aplicar(e).Single(x => x.Stage == "ronda_rechazada").Resultado.Should().Be("rechazado");
    }

    [Fact]
    public void Ronda_rechazada_toma_el_motivo_del_evento_previo_de_su_ronda()
    {
        var e = Leer(
            Ev(IdentityValidationAuditStages.Send),
            Ev(IdentityValidationAuditStages.Reconcile, "en_proceso", "validado_at=x; motivo=coincidencia facial insuficiente"),
            Ev(IdentityValidationAuditStages.RoundRejected, "rechazado", "ronda=1; intentos=3/3"));

        e.Last().Resultado.Should().Be("rechazado");
        e.Last().RejectionReasonLabel.Should().Be("coincidencia facial insuficiente");
    }

    [Fact]
    public void Ronda_rechazada_no_duplica_el_rechazo_que_el_webhook_ya_narro_en_la_misma_ronda()
    {
        var e = Leer(
            Ev(IdentityValidationAuditStages.Send),
            Ev(IdentityValidationAuditStages.WebhookApplied, "rechazado", "motivo=documento ilegible", "validation.rejected"),
            Ev(IdentityValidationAuditStages.RoundRejected, "rechazado", "ronda=1; intentos=3/3"),
            Ev(IdentityValidationAuditStages.RoundReissued, "ok", "ronda=2"),
            Ev(IdentityValidationAuditStages.Resend),
            Ev(IdentityValidationAuditStages.RoundRejected, "rechazado", "ronda=2; intentos=3/3"));

        e.Count(x => x.Resultado == "rechazado").Should().Be(2, "uno por ronda");
        e.Single(x => x.Stage == "webhook_applied").Resultado.Should().Be("rechazado");
        e.Where(x => x.Stage == "ronda_rechazada").Select(x => x.Resultado).Should().Equal(null, "rechazado");
        e.Single(x => x.Stage == "webhook_applied").AccionSugerida.Should().Be(ManualRejectionReasons.AccionEnlaceYaEnviado);
    }

    [Fact]
    public void El_webhook_que_se_anota_despues_del_reenvio_no_es_otro_rechazo()
    {
        var e = Leer(
            Ev(IdentityValidationAuditStages.Send),
            Ev(IdentityValidationAuditStages.WebhookReceived, "pendiente", "conteo=3/3; motivo=documento no aceptado", "validation.rejected"),
            Ev(IdentityValidationAuditStages.RoundRejected, "rechazado", "ronda=1; intentos=3/3", "validation.rejected"),
            Ev(IdentityValidationAuditStages.RoundReissued, "ok", "ronda=2"),
            Ev(IdentityValidationAuditStages.Resend),
            Ev(IdentityValidationAuditStages.WebhookApplied, "rechazado", "attempt_key=x", "validation.rejected"));

        e.Count(x => x.Resultado == "rechazado").Should().Be(1);
        var rechazo = e.Single(x => x.Resultado == "rechazado");
        rechazo.Stage.Should().Be("ronda_rechazada");
        rechazo.RejectionReasonLabel.Should().Be("documento no aceptado");
        rechazo.AccionSugerida.Should().Be(ManualRejectionReasons.AccionEnlaceYaEnviado);
        e.Single(x => x.Stage == "webhook_applied").Resultado.Should().BeNull();
        e.Select(x => x.Stage).Should().ContainInOrder("ronda_rechazada", "ronda_reemitida", "resend", "webhook_applied");
    }

    [Fact]
    public void El_intento_avisado_despues_de_abrir_la_ronda_no_es_un_intento_del_enlace_nuevo()
    {
        var e = Leer(
            Ev(IdentityValidationAuditStages.Send),
            Ev(IdentityValidationAuditStages.RoundRejected, "rechazado", "ronda=1; intentos=1/3"),
            Ev(IdentityValidationAuditStages.RoundReissued, "ok", "ronda=2"),
            Ev(IdentityValidationAuditStages.Resend),
            Ev(IdentityValidationAuditStages.WebhookReceived, "pendiente",
                "conteo=1/3; motivo=El documento presentado no es un documento de identidad aceptado",
                "validation.rejected"));

        e.Should().NotContain(x => x.Resultado == "intento_rechazado");
        var rechazo = e.Single(x => x.Resultado == "rechazado");
        rechazo.Stage.Should().Be("ronda_rechazada");
        rechazo.RejectionReasonLabel.Should().Be("El documento presentado no es un documento de identidad aceptado");
        rechazo.AccionSugerida.Should().Be(ManualRejectionReasons.AccionEnlaceYaEnviado);
    }

    [Fact]
    public void Un_intento_posterior_con_otro_motivo_sigue_siendo_del_enlace_nuevo()
    {
        var cierre = Ev(IdentityValidationAuditStages.RoundRejected, "rechazado", "ronda=1; intentos=1/3");
        var reemite = Ev(IdentityValidationAuditStages.RoundReissued, "ok", "ronda=2");
        var reenvio = Ev(IdentityValidationAuditStages.Resend);
        var intento = Ev(IdentityValidationAuditStages.WebhookReceived, "pendiente",
            "conteo=1/3; motivo=Foto borrosa", "validation.rejected");
        intento.OccurredAt = reemite.OccurredAt.AddMinutes(10);

        var e = Leer(
            Ev(IdentityValidationAuditStages.Send),
            cierre,
            reemite,
            reenvio,
            intento);

        e.Single(x => x.Stage == "webhook_received").Resultado.Should().Be("intento_rechazado");
        e.Single(x => x.Resultado == "rechazado").RejectionReasonLabel.Should().BeNull();
    }

    [Fact]
    public void Ronda_reemitida_abre_ronda_y_el_resend_que_la_sigue_no_abre_otra()
    {
        var e = Leer(
            Ev(IdentityValidationAuditStages.Send),
            Ev(IdentityValidationAuditStages.RoundRejected, "rechazado"),
            Ev(IdentityValidationAuditStages.RoundReissued, "ok", "ronda=2"),
            Ev(IdentityValidationAuditStages.Resend),
            Ev(IdentityValidationAuditStages.WebhookApplied, "aprobado"),
            Ev(IdentityValidationAuditStages.WebhookApplied, "aprobado"));

        e.Count(x => x.Resultado == "aprobado").Should().Be(1);
        e.Count(x => x.Resultado == "rechazado").Should().Be(1);
    }
}
