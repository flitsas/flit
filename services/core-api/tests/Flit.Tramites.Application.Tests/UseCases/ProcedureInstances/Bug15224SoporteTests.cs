using System.Text.Json;
using Flit.Tramites.Application.UseCases.ProcedureInstances;
using Flit.Tramites.Application.UseCases.ProcedureInstances.Tracking;
using Flit.Tramites.Domain.Entities;
using Flit.Tramites.Domain.Repositories;
using FluentAssertions;
using NSubstitute;
using Xunit;

namespace Flit.Tramites.Application.Tests.UseCases.ProcedureInstances;

// Bug #15224 — vista de soporte «FLIT y Verify»: diagnóstico, pasos agrupados y solo para Super Admin.
public sealed class Bug15224SoporteTests
{
    // 09:00 hora Colombia.
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 14, 0, 0, TimeSpan.Zero);
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid ValidationId = Guid.NewGuid();

    private static IdentityValidationAuditEvent Ev(
        string stage, int segundo, string outcome = "ok", string? message = null, string? detail = null,
        string? provider = null, int? http = null) =>
        new()
        {
            ValidationId = ValidationId, TenantId = TenantId, OccurredAt = T0.AddSeconds(segundo), Stage = stage,
            Outcome = outcome, Message = message, Detail = detail, ProviderStatus = provider, HttpStatus = http,
        };

    private static ProcedureInstanceBiometricValidation Validacion(string status = BiometricEstados.EnProceso) =>
        new() { Id = ValidationId, TenantId = TenantId, Status = status, Provider = BiometricProviders.Kyverum };

    private static IdentitySoporteDto Soporte(string status, params IdentityValidationAuditEvent[] eventos) =>
        IdentitySoporteMapper.Crear(Validacion(status), eventos);

    [Fact]
    public void Las_consultas_de_imagenes_del_mismo_dia_salen_en_una_sola_fila()
    {
        var s = Soporte(BiometricEstados.Aprobado,
            Ev(IdentityValidationAuditStages.ManualImagenesConsultadas, 0),
            Ev(IdentityValidationAuditStages.ManualImagenesConsultadas, 1),
            Ev(IdentityValidationAuditStages.ManualImagenesConsultadas, 60));

        s.Pasos.Should().ContainSingle().Which.Veces.Should().Be(3);
    }

    [Fact]
    public void Aprobada_gana_aunque_haya_fallas()
    {
        var s = Soporte(BiometricEstados.Aprobado, Ev("send_error", 0, "error", http: 502));

        s.Diagnostico.Titulo.Should().Be("Identidad aprobada");
        s.Diagnostico.Tono.Should().Be("ok");
        s.Diagnostico.Acciones.Should().BeEmpty();
    }

    [Theory]
    [InlineData(503, "Verify o la conexión", "Verify no respondió; FLIT lo vuelve a intentar.")]
    [InlineData(502, "Por confirmar", "No se pudo crear la validación en Verify; no se reintenta.")]
    public void Error_de_envio_es_de_FLIT_hacia_Verify_y_es_una_falla(int http, string responsable, string texto)
    {
        var s = Soporte(BiometricEstados.ErrorEnvio,
            Ev("send", 0, message: "Enviando validación a Kyverum (create)."), Ev("send_error", 1, "error", http: http));

        s.Diagnostico.Titulo.Should().Be("No se creó la validación");
        s.Diagnostico.Responsable.Should().Be(responsable);
        var paso = s.Pasos[0];
        paso.Quien.Should().Be("FLIT envió a Verify");
        paso.Estado.Should().Be("fallo");
        paso.Descripcion.Should().Be(texto);
        paso.DetalleTecnico.Should().Be($"send_error · error · HTTP {http}");
    }

    [Fact]
    public void Error_de_envio_queda_superado_si_despues_Verify_creo_la_validacion()
    {
        var s = Soporte(BiometricEstados.EnProceso, Ev("send_error", 0, "error", http: 503), Ev("send_response", 60));

        s.Diagnostico.Titulo.Should().Be("Esperando a la persona");
    }

    [Theory]
    [InlineData("pendiente", "Webhook de intento rechazado contado (1/3).")]
    [InlineData("received", null)]
    public void Validation_expired_no_es_un_intento_aunque_diga_contado(string outcome, string? message)
    {
        var s = Soporte(BiometricEstados.Expirado,
            Ev("webhook_received", 0, outcome, message, "conteo=1/3", "validation.expired"));

        s.Pasos.Single().Descripcion.Should().Be("Verify avisó que el enlace venció o se canceló.");
        s.Diagnostico.Titulo.Should().Be("El enlace venció o se canceló");
        s.Diagnostico.Responsable.Should().Be("Sin determinar con estos datos");
        s.Diagnostico.Acciones.Should().Equal("enviar_enlace", "activar_manual");
    }

    [Fact]
    public void Consultas_repetidas_se_unen_y_salen_de_la_mas_reciente_a_la_mas_antigua()
    {
        var s = Soporte(BiometricEstados.EnProceso,
            Ev("send_response", 0),
            Ev("reconcile", 60, "pendiente"),
            Ev("reconcile", 120, "pendiente"),
            Ev("reconcile", 180, "pendiente"));

        s.Pasos.Should().HaveCount(2);
        s.Pasos[0].Veces.Should().Be(3);
        s.Pasos[0].Desde.Should().Be(T0.AddSeconds(60));
        s.Pasos[0].Hasta.Should().Be(T0.AddSeconds(180));
        s.Pasos[0].Descripcion.Should().Be("FLIT consultó: la persona aún no termina.");
        s.Pasos[1].Quien.Should().Be("Verify respondió");
    }

    [Fact]
    public void No_une_dias_distintos_en_Colombia_ni_reenvios_ni_intentos_distintos()
    {
        // 23:59 y 00:01 hora Colombia.
        var antes = 15 * 3600 - 60;
        var s = Soporte(BiometricEstados.EnProceso,
            Ev("reconcile", antes, "pendiente"),
            Ev("reconcile", antes + 120, "pendiente"),
            Ev("resend", antes + 200),
            Ev("resend", antes + 201),
            Ev("webhook_received", antes + 300, "pendiente", "contado (1/3)", "conteo=1/3"),
            Ev("webhook_received", antes + 301, "pendiente", "contado (2/3)", "conteo=2/3"));

        s.Pasos.Should().HaveCount(6).And.OnlyContain(p => p.Veces == 1);
        s.Pasos[0].Descripcion.Should().Be("La persona falló un intento (2 de 3).");
    }

    [Fact]
    public void La_llegada_del_aviso_se_une_al_paso_siguiente_si_hay_hasta_cinco_segundos()
    {
        var s = Soporte(BiometricEstados.EnProceso,
            Ev("webhook_received", 0, "received"),
            Ev("webhook_applied", 3, "aprobado"),
            Ev("webhook_received", 100, "received"),
            Ev("webhook_applied", 110, "en_proceso", provider: "validation.reopened"));

        s.Pasos.Select(p => p.Descripcion).Should().Equal(
            "La persona pidió reintentar: intentos en cero.",
            "Llegó un aviso de Verify.",
            "Verify aprobó la identidad.");
    }

    [Theory]
    [InlineData(500, "No se guardó el resultado", "FLIT")]
    [InlineData(503, "No hay respuesta de Verify", "Verify o la conexión")]
    public void Errores_de_consulta(int http, string titulo, string responsable)
    {
        var s = Soporte(BiometricEstados.EnProceso,
            Ev("reconcile", 0, "error", http: http), Ev("reconcile", 60, "error", http: http));

        s.Diagnostico.Titulo.Should().Be(titulo);
        s.Diagnostico.Responsable.Should().Be(responsable);
    }

    [Fact]
    public void Aviso_no_verificable_se_supera_con_una_consulta_exitosa()
    {
        var falla = Ev("webhook_not_verifiable", 0, "secret_missing");

        Soporte(BiometricEstados.EnProceso, falla).Diagnostico.Titulo.Should().Be("FLIT no puede comprobar avisos");
        Soporte(BiometricEstados.EnProceso, falla, Ev("reconcile", 60, "pendiente"))
            .Diagnostico.Titulo.Should().Be("Esperando a la persona");
    }

    [Fact]
    public void Pide_otra_oportunidad_y_con_rondas_agotadas_el_rechazo_es_final()
    {
        var pide = Soporte(BiometricEstados.Rechazado,
            Ev("webhook_received", 0, provider: "validation.review_requested"));
        pide.Diagnostico.Titulo.Should().Be("Pide otra oportunidad");
        pide.Diagnostico.Acciones.Should().Equal("enviar_enlace", "activar_manual");

        var final = Soporte(BiometricEstados.Rechazado, Ev("ronda_agotada", 0, "rechazado"));
        final.Diagnostico.Titulo.Should().Be("Intentos agotados");
        final.Diagnostico.Acciones.Should().BeEmpty();
    }

    [Fact]
    public void Enlace_vencido_es_de_la_persona()
    {
        var s = Soporte(BiometricEstados.Expirado,
            Ev("expired", 0, "expirado", "Worker: enlace de captura vencido; validación terminalizada como expirada."));

        s.Diagnostico.Titulo.Should().Be("No usó el enlace a tiempo");
        s.Diagnostico.Acciones.Should().Equal("enviar_enlace");
        s.Pasos.Single().Descripcion.Should().Be("El enlace venció.");
    }

    [Fact]
    public void Los_textos_no_muestran_ids_ni_jerga()
    {
        var usuario = Guid.NewGuid();
        var etapas = typeof(IdentityValidationAuditStages).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToList();
        var eventos = etapas
            .Select((stage, i) => Ev(stage, i * 60, "ok", $"Worker: Kyverum webhook bus usuario {usuario}", $"usuario={usuario}"))
            .Append(Ev("etapa_nueva", 10_000))
            .ToArray();

        var s = Soporte(BiometricEstados.EnProceso, eventos);

        var textos = s.Pasos.Select(p => p.Descripcion).Append(s.Diagnostico.Titulo).Append(s.Diagnostico.Explicacion);
        foreach (var t in textos)
        {
            t.Should().NotContain(usuario.ToString());
            t.ToLowerInvariant().Should().NotContainAny("kyverum", "worker", "webhook", " bus ", "token");
        }
        s.Pasos[0].Descripcion.Should().Be(IdentitySoporteMapper.SinDescripcion);
        s.Pasos[0].DetalleTecnico.Should().Be("etapa_nueva · ok");
    }

    private static IProcedureInstanceRepository Repo(params IdentityValidationAuditEvent[] eventos)
    {
        var repo = Substitute.For<IProcedureInstanceRepository>();
        repo.GetBiometricByIdAsync(ValidationId, Arg.Any<CancellationToken>()).Returns(Validacion());
        repo.ListIdentityAuditByValidationAsync(ValidationId, Arg.Any<CancellationToken>()).Returns(eventos.ToList());
        return repo;
    }

    [Fact]
    public async Task La_respuesta_normal_no_lleva_soporte_ni_en_el_JSON()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new GetIdentityAuditByValidationHandler(Repo(Ev("send", 0)));
        var opciones = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var (normal, _) = await handler.HandleAsync(TenantId, ValidationId, ct);
        var (soporte, _) = await handler.HandleConSoporteAsync(TenantId, ValidationId, ct);

        normal!.Soporte.Should().BeNull();
        JsonSerializer.Serialize(normal, opciones).Should().NotContain("soporte");
        JsonSerializer.Serialize(soporte, opciones).Should().Contain("\"soporte\":{\"diagnostico\":{\"titulo\"");
    }

    [Fact]
    public async Task El_PDF_de_soporte_usa_los_mismos_textos_y_el_normal_no_cambia()
    {
        var ct = TestContext.Current.CancellationToken;
        var repo = Repo(Ev("send_error", 0, "error", http: 502));
        var audit = new GetIdentityAuditByValidationHandler(repo);
        var pdf = new GetIdentityTrackingPdfContentHandler(repo);

        var (soporte, _) = await pdf.HandleConSoporteAsync(TenantId, ValidationId, (r, _) => Task.FromResult(r), audit, ct);
        var (normal, _) = await pdf.HandleAsync(TenantId, ValidationId, (r, _) => Task.FromResult(r), audit, ct);

        soporte!.TextoSinSaneo.Should().BeTrue();
        soporte.Aviso!.Titulo.Should().Be("No se creó la validación");
        soporte.Rows.Single().Detalle.Should().StartWith(
            "FLIT envió a Verify · Falló: No se pudo crear la validación en Verify; no se reintenta.");
        normal!.Aviso.Should().BeNull();
        normal.TextoSinSaneo.Should().BeFalse();
        normal.Rows.Single().Detalle.Should().StartWith("Error de envío");
    }
}
