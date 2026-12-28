using Flit.Comparendos.Domain.Modelo;
using Flit.Comparendos.Domain.Operacion;
using Flit.Comparendos.Domain.Plazos;
using FluentAssertions;
using Xunit;

namespace Flit.Comparendos.Tests.Dominio;

/// <summary>Frente 4: las 12 reglas del siguiente paso, una por una, su prioridad y la concordancia de «días».</summary>
public sealed class CalculadorSiguientePasoTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 15);

    /// <summary>Un comparendo en orden: activo, con conductor avisado, sin DP y sin plazos urgentes (cae en la regla 12).</summary>
    private static HechosSiguientePaso Tranquilo() => new(
        Activo: true, Pagado: false, FechaPago: null, EnCobroCoactivo: false,
        Situacion: new SituacionLegal(EstadoLegal.EnTiempo, 8, Descuento.Veinticinco, new DateOnly(2026, 12, 30), 10, false),
        TieneConductor: true, ConductorConCorreo: true, NotificadoFisicamente: false,
        EstadoNotificacion: EstadoNotificacionConductor.Aviso1, EstadoCambio: EstadoCambioContraventor.SinSolicitar,
        Dp: null, CorreoConfirmable: false);

    private static SituacionLegal Cincuenta(int habiles) =>
        new(EstadoLegal.EnTiempo, 8, Descuento.Cincuenta, Hoy.AddDays(habiles), habiles, false);

    private static HechosDp DpEnviadoVencido() => new(EstadoDp.Enviado, null, true, Hoy.AddDays(-1));

    private static PasoSugerido Calcular(HechosSiguientePaso h) => CalculadorSiguientePaso.Calcular(h, Hoy);

    [Fact]
    public void R1_Pagado_dice_la_fecha_y_no_tiene_boton()
    {
        var p = Calcular(Tranquilo() with { Pagado = true, FechaPago = new DateOnly(2026, 12, 5) });
        p.Should().Be(new PasoSugerido(SiguientePaso.SinAccionesCerrado, "Sin acciones: pagado el 5 dic", SeccionPaso.Ninguna, UrgenciaPaso.AlDia, null, new DateOnly(2026, 12, 5)));
    }

    [Fact]
    public void R1_Pagado_sin_fecha_conocida_no_inventa_una()
    {
        var p = Calcular(Tranquilo() with { Pagado = true });
        p.Texto.Should().Be("Sin acciones: pagado");
        p.Fecha.Should().BeNull();
    }

    public static TheoryData<string> AccionesQueLeGananAlPlazoVencido => new() { "sinConductor", "sinAviso", "rechazo" };

    [Theory]
    [MemberData(nameof(AccionesQueLeGananAlPlazoVencido))]
    public void Plazo_vencido_se_avisa_junto_a_la_accion_que_tiene_mas_prioridad(string caso)
    {
        var (h, esperado) = caso switch
        {
            "sinConductor" => (Tranquilo() with { TieneConductor = false }, SiguientePaso.AsignarConductor),
            "sinAviso" => (Tranquilo() with { EstadoNotificacion = EstadoNotificacionConductor.SinNotificar }, SiguientePaso.EnviarAviso),
            _ => (Tranquilo() with { EstadoCambio = EstadoCambioContraventor.RechazadoOt }, SiguientePaso.RevisarRechazoCambio),
        };
        var p = Calcular(h with { Dp = DpEnviadoVencido() });
        p.Codigo.Should().Be(esperado);
        p.Ademas.Should().Be("El organismo no ha respondido en el plazo");
        p.Should().Be(Calcular(h) with { Ademas = p.Ademas }, "la acción principal no cambia");
    }

    [Fact]
    public void Plazo_vencido_no_se_repite_ni_sale_donde_no_aplica()
    {
        var vencido = Tranquilo() with { Dp = DpEnviadoVencido() };
        Calcular(vencido).Ademas.Should().BeNull("ya es el paso principal");
        Calcular(vencido with { Pagado = true }).Ademas.Should().BeNull();
        Calcular(vencido with { Activo = false }).Ademas.Should().BeNull();
        Calcular(vencido with { CorreoConfirmable = true }).Ademas.Should().BeNull("el organismo sí respondió, por correo");
        var sinConductor = Tranquilo() with { TieneConductor = false };
        Calcular(sinConductor with { Dp = new HechosDp(EstadoDp.Enviado, null, true, Hoy) }).Ademas.Should().BeNull("hoy es el último día del plazo");
        Calcular(sinConductor with { Dp = new HechosDp(EstadoDp.Respondido, SentidoRespuestaOt.Desfavorable, false, Hoy.AddDays(-1)) }).Ademas.Should().BeNull();
    }

    [Fact]
    public void R1_Inactivo()
    {
        var p = Calcular(Tranquilo() with { Activo = false });
        p.Codigo.Should().Be(SiguientePaso.SinAccionesCerrado);
        p.Texto.Should().Be("Sin acciones: inactivo");
        p.Seccion.Should().Be(SeccionPaso.Ninguna);
    }

    [Fact]
    public void R2_Correo_del_organismo_confirmable_con_un_DP_que_admite_respuesta()
    {
        var p = Calcular(Tranquilo() with { CorreoConfirmable = true, Dp = new HechosDp(EstadoDp.Enviado, null, true, Hoy.AddDays(5)) });
        p.Should().Be(new PasoSugerido(SiguientePaso.RevisarRespuestaCorreo, "El organismo respondió por correo: revise y confirme", SeccionPaso.Dp, UrgenciaPaso.Revisar));
    }

    [Fact]
    public void R2_No_aplica_si_el_DP_no_admite_respuesta_o_no_hay_DP()
    {
        Calcular(Tranquilo() with { CorreoConfirmable = true, Dp = new HechosDp(EstadoDp.Respondido, SentidoRespuestaOt.Favorable, false, null) })
            .Codigo.Should().Be(SiguientePaso.SinPendientes);
        Calcular(Tranquilo() with { CorreoConfirmable = true }).Codigo.Should().Be(SiguientePaso.SinPendientes);
    }

    [Fact]
    public void R3_Envio_fallido_es_urgente()
    {
        var p = Calcular(Tranquilo() with { Dp = new HechosDp(EstadoDp.EnvioFallido, null, false, null) });
        p.Should().Be(new PasoSugerido(SiguientePaso.ReintentarEnvioDp, "El DP no se pudo enviar: reintente el envío", SeccionPaso.Dp, UrgenciaPaso.Urgente));
    }

    [Fact]
    public void R4_Favorable_por_confirmar()
    {
        var p = Calcular(Tranquilo() with { Dp = new HechosDp(EstadoDp.Respondido, SentidoRespuestaOt.FavorablePorConfirmar, false, null) });
        p.Should().Be(new PasoSugerido(SiguientePaso.ConfirmarFavorable, "Ya no figura en la fuente: confirme el resultado", SeccionPaso.Dp, UrgenciaPaso.Revisar));
    }

    [Fact]
    public void R5_Cambio_de_contraventor_rechazado()
    {
        var p = Calcular(Tranquilo() with { EstadoCambio = EstadoCambioContraventor.RechazadoOt });
        p.Should().Be(new PasoSugerido(SiguientePaso.RevisarRechazoCambio, "El organismo rechazó el cambio de contraventor", SeccionPaso.Contraventor, UrgenciaPaso.Pronto));
    }

    [Fact]
    public void R6_Ultimos_dias_del_50_sin_conductor()
    {
        var p = Calcular(Tranquilo() with { Situacion = Cincuenta(2), TieneConductor = false, ConductorConCorreo = false });
        p.Should().Be(new PasoSugerido(SiguientePaso.AsignarConductorDescuento, "Quedan 2 días del 50 %: asigne el conductor", SeccionPaso.Contraventor, UrgenciaPaso.Pronto, 2));
    }

    [Fact]
    public void R7_Ultimos_dias_del_50_con_conductor_y_sin_solicitar_el_cambio()
    {
        var p = Calcular(Tranquilo() with { Situacion = Cincuenta(3) });
        p.Should().Be(new PasoSugerido(SiguientePaso.SolicitarCambioDescuento, "Quedan 3 días del 50 %: solicite el cambio de contraventor", SeccionPaso.Contraventor, UrgenciaPaso.Pronto, 3));
    }

    [Fact]
    public void R6_y_R7_concuerdan_en_singular_y_plural_y_dicen_hoy_el_ultimo_dia()
    {
        Calcular(Tranquilo() with { Situacion = Cincuenta(1), TieneConductor = false }).Texto.Should().Be("Queda 1 día del 50 %: asigne el conductor");
        Calcular(Tranquilo() with { Situacion = Cincuenta(1) }).Texto.Should().Be("Queda 1 día del 50 %: solicite el cambio de contraventor");
        Calcular(Tranquilo() with { Situacion = Cincuenta(2) }).Texto.Should().Be("Quedan 2 días del 50 %: solicite el cambio de contraventor");
        Calcular(Tranquilo() with { Situacion = Cincuenta(0) }).Texto.Should().Be("Hoy es el último día del 50 %: solicite el cambio de contraventor");
    }

    [Fact]
    public void R6_y_R7_no_aplican_con_mas_de_3_dias_ni_en_el_25()
    {
        Calcular(Tranquilo() with { Situacion = Cincuenta(4) }).Codigo.Should().Be(SiguientePaso.SinPendientes);
        var veinticinco = new SituacionLegal(EstadoLegal.EnTiempo, 8, Descuento.Veinticinco, Hoy.AddDays(2), 2, false);
        Calcular(Tranquilo() with { Situacion = veinticinco }).Codigo.Should().Be(SiguientePaso.SinPendientes);
    }

    [Fact]
    public void R7_no_aplica_si_el_cambio_ya_se_pidio_o_el_organismo_lo_acepto()
    {
        foreach (var e in new[] { EstadoCambioContraventor.Solicitado, EstadoCambioContraventor.AceptadoOt, EstadoCambioContraventor.NoAplica })
            Calcular(Tranquilo() with { Situacion = Cincuenta(2), EstadoCambio = e }).Codigo.Should().Be(SiguientePaso.SinPendientes, e.ToString());
    }

    [Fact]
    public void R8_Activo_sin_conductor()
    {
        var p = Calcular(Tranquilo() with { TieneConductor = false, ConductorConCorreo = false });
        p.Should().Be(new PasoSugerido(SiguientePaso.AsignarConductor, "Falta el conductor responsable", SeccionPaso.Contraventor, UrgenciaPaso.Revisar));
    }

    [Fact]
    public void R9_Conductor_con_correo_sin_aviso()
    {
        var p = Calcular(Tranquilo() with { EstadoNotificacion = EstadoNotificacionConductor.SinNotificar });
        p.Should().Be(new PasoSugerido(SiguientePaso.EnviarAviso, "Avise al conductor", SeccionPaso.Aviso, UrgenciaPaso.Revisar));
    }

    [Fact]
    public void R9_No_aplica_sin_correo_o_si_ya_se_notifico_en_fisico()
    {
        Calcular(Tranquilo() with { EstadoNotificacion = EstadoNotificacionConductor.SinNotificar, ConductorConCorreo = false }).Codigo.Should().Be(SiguientePaso.SinPendientes);
        Calcular(Tranquilo() with { EstadoNotificacion = EstadoNotificacionConductor.SinNotificar, NotificadoFisicamente = true }).Codigo.Should().Be(SiguientePaso.SinPendientes);
    }

    [Fact]
    public void R10_DP_enviado_y_vencido_el_plazo_del_organismo()
    {
        var p = Calcular(Tranquilo() with { Dp = DpEnviadoVencido() });
        p.Should().Be(new PasoSugerido(SiguientePaso.OrganismoSinResponder, "El organismo no ha respondido en el plazo", SeccionPaso.Dp, UrgenciaPaso.Revisar));
    }

    [Fact]
    public void R10_No_aplica_el_ultimo_dia_del_plazo_ni_con_respuesta()
    {
        Calcular(Tranquilo() with { Dp = new HechosDp(EstadoDp.Enviado, null, true, Hoy) }).Codigo.Should().Be(SiguientePaso.SinPendientes);
        Calcular(Tranquilo() with { Dp = new HechosDp(EstadoDp.Respondido, SentidoRespuestaOt.Desfavorable, false, Hoy.AddDays(-9)) }).Codigo.Should().Be(SiguientePaso.SinPendientes);
    }

    [Fact]
    public void R10_Sin_respuesta_de_fondo_sigue_esperando_y_lo_dice_con_sus_palabras()
    {
        var sinFondo = DpEnviadoVencido() with { RespuestaSentido = SentidoRespuestaOt.SinFondo };
        const string texto = "El organismo no ha resuelto de fondo en el plazo";

        Calcular(Tranquilo() with { Dp = sinFondo }).Should().Be(new PasoSugerido(SiguientePaso.OrganismoSinResponder, texto, SeccionPaso.Dp, UrgenciaPaso.Revisar));
        Calcular(Tranquilo() with { Dp = sinFondo, TieneConductor = false }).Ademas.Should().Be(texto);
        Calcular(Tranquilo() with { Dp = sinFondo with { FechaLimiteRespuestaOt = Hoy } }).Codigo.Should().Be(SiguientePaso.SinPendientes, "el último día todavía es del organismo");
    }

    [Theory]
    [InlineData(EstadoDp.Enviado, null, true)]
    [InlineData(EstadoDp.Enviado, SentidoRespuestaOt.SinFondo, true)]
    [InlineData(EstadoDp.Respondido, SentidoRespuestaOt.Favorable, false)]
    [InlineData(EstadoDp.Respondido, SentidoRespuestaOt.FavorablePorConfirmar, false)]
    [InlineData(EstadoDp.PorRadicar, null, false)]
    [InlineData(EstadoDp.EnvioFallido, null, false)]
    public void Espera_respuesta_lo_que_el_organismo_tiene_y_no_ha_resuelto(EstadoDp estado, SentidoRespuestaOt? sentido, bool espera) =>
        CalculadorSiguientePaso.EsperaRespuesta(estado, sentido).Should().Be(espera);

    [Fact]
    public void R11_Cobro_coactivo()
    {
        var p = Calcular(Tranquilo() with { EnCobroCoactivo = true });
        p.Should().Be(new PasoSugerido(SiguientePaso.CobroCoactivo, "Está en cobro coactivo", SeccionPaso.Pago, UrgenciaPaso.Pronto));
    }

    [Fact]
    public void R12_Sin_pendientes()
    {
        Calcular(Tranquilo()).Should().Be(new PasoSugerido(SiguientePaso.SinPendientes, "Sin acciones pendientes", SeccionPaso.Ninguna, UrgenciaPaso.AlDia));
    }

    /// <summary>
    /// Prioridad: con todas las situaciones a la vez gana la 1; al ir apagando la ganadora, gana la siguiente, en el orden
    /// exacto del contrato. Si dos reglas se invierten en el calculador, este recorrido cambia y la prueba falla.
    /// </summary>
    [Fact]
    public void Prioridad_gana_la_primera_regla_que_aplica_en_el_orden_del_contrato()
    {
        var todo = new HechosSiguientePaso(
            Activo: false, Pagado: true, FechaPago: Hoy, EnCobroCoactivo: true, Situacion: Cincuenta(1),
            TieneConductor: false, ConductorConCorreo: false, NotificadoFisicamente: false,
            EstadoNotificacion: EstadoNotificacionConductor.SinNotificar, EstadoCambio: EstadoCambioContraventor.RechazadoOt,
            Dp: new HechosDp(EstadoDp.EnvioFallido, SentidoRespuestaOt.FavorablePorConfirmar, false, Hoy.AddDays(-3)), CorreoConfirmable: true);
        // R2 pide un DP que admita respuesta y R3 uno fallido: no coexisten en la vida real. Para comparar R2 con R3 y R4 se
        // prueban por parejas más abajo; aquí se recorre la cadena donde sí coexisten.
        Calcular(todo).Codigo.Should().Be(SiguientePaso.SinAccionesCerrado);
        Calcular(todo = todo with { Pagado = false }).Codigo.Should().Be(SiguientePaso.SinAccionesCerrado, "inactivo también cierra");
        Calcular(todo = todo with { Activo = true }).Codigo.Should().Be(SiguientePaso.ReintentarEnvioDp);
        Calcular(todo = todo with { Dp = todo.Dp! with { Estado = EstadoDp.Respondido } }).Codigo.Should().Be(SiguientePaso.ConfirmarFavorable);
        Calcular(todo = todo with { Dp = todo.Dp! with { RespuestaSentido = null } }).Codigo.Should().Be(SiguientePaso.RevisarRechazoCambio);
        Calcular(todo = todo with { EstadoCambio = EstadoCambioContraventor.SinSolicitar }).Codigo.Should().Be(SiguientePaso.AsignarConductorDescuento);
        Calcular(todo = todo with { Situacion = Cincuenta(9) }).Codigo.Should().Be(SiguientePaso.AsignarConductor);
        Calcular(todo = todo with { TieneConductor = true, ConductorConCorreo = true }).Codigo.Should().Be(SiguientePaso.EnviarAviso);
        Calcular(todo = todo with { EstadoNotificacion = EstadoNotificacionConductor.Aviso2, Dp = DpEnviadoVencido(), CorreoConfirmable = false }).Codigo.Should().Be(SiguientePaso.OrganismoSinResponder);
        Calcular(todo = todo with { Dp = null }).Codigo.Should().Be(SiguientePaso.CobroCoactivo);
        Calcular(todo with { EnCobroCoactivo = false }).Codigo.Should().Be(SiguientePaso.SinPendientes);
    }

    [Fact]
    public void Prioridad_R2_gana_sobre_R3_R4_R5_y_R3_sobre_R4()
    {
        var fallido = new HechosDp(EstadoDp.EnvioFallido, SentidoRespuestaOt.FavorablePorConfirmar, true, null);
        var base_ = Tranquilo() with { EstadoCambio = EstadoCambioContraventor.RechazadoOt, Dp = fallido };
        Calcular(base_ with { CorreoConfirmable = true }).Codigo.Should().Be(SiguientePaso.RevisarRespuestaCorreo);
        Calcular(base_).Codigo.Should().Be(SiguientePaso.ReintentarEnvioDp);
    }

    [Fact]
    public void Prioridad_R5_gana_sobre_R6_y_R7_y_estas_sobre_R8_y_R9()
    {
        var h = Tranquilo() with { Situacion = Cincuenta(1), EstadoNotificacion = EstadoNotificacionConductor.SinNotificar, EstadoCambio = EstadoCambioContraventor.RechazadoOt };
        Calcular(h).Codigo.Should().Be(SiguientePaso.RevisarRechazoCambio);
        Calcular(h with { EstadoCambio = EstadoCambioContraventor.SinSolicitar }).Codigo.Should().Be(SiguientePaso.SolicitarCambioDescuento);
        Calcular(h with { EstadoCambio = EstadoCambioContraventor.SinSolicitar, Situacion = Cincuenta(9) }).Codigo.Should().Be(SiguientePaso.EnviarAviso);
    }

    [Fact]
    public void Nunca_aconseja_en_lo_legal_ningun_texto_recomienda_alegar_pagar_ni_generar_un_DP()
    {
        var prohibidas = new[] { "alegar", "conviene", "pagar", "genere", "generar", "tipolog", "sólido" };
        var casos = new[]
        {
            Tranquilo() with { Pagado = true }, Tranquilo() with { Activo = false }, Tranquilo() with { CorreoConfirmable = true, Dp = DpEnviadoVencido() },
            Tranquilo() with { Dp = new HechosDp(EstadoDp.EnvioFallido, null, false, null) },
            Tranquilo() with { Dp = new HechosDp(EstadoDp.Respondido, SentidoRespuestaOt.FavorablePorConfirmar, false, null) },
            Tranquilo() with { EstadoCambio = EstadoCambioContraventor.RechazadoOt }, Tranquilo() with { Situacion = Cincuenta(2), TieneConductor = false },
            Tranquilo() with { Situacion = Cincuenta(2) }, Tranquilo() with { TieneConductor = false },
            Tranquilo() with { EstadoNotificacion = EstadoNotificacionConductor.SinNotificar }, Tranquilo() with { Dp = DpEnviadoVencido() },
            Tranquilo() with { EnCobroCoactivo = true }, Tranquilo(),
        };
        foreach (var h in casos)
            Calcular(h).Texto.ToLowerInvariant().Should().NotContainAny(prohibidas);
    }
}
