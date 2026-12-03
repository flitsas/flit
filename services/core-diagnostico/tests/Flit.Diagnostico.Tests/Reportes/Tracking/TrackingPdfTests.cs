using System.Net;
using System.Text.Json;
using Flit.Diagnostico.Api;
using Flit.Diagnostico.Api.Modulos.Backoffice;
using Flit.Diagnostico.Api.Modulos.Comun;
using Flit.Diagnostico.Api.Modulos.Consultas;
using Flit.Diagnostico.Api.Persistence.Configuraciones;
using Flit.Diagnostico.Api.Modulos.Diagnosticos;
using Flit.Diagnostico.Api.Modulos.Dictamen;
using Flit.Diagnostico.Api.Modulos.Reportes.Tracking;
using Flit.Diagnostico.Api.Modulos.Saneamiento;
using Flit.Diagnostico.Api.Modulos.Tablero;
using Flit.Diagnostico.Api.Plataforma;
using Flit.Diagnostico.Domain.Configuracion;
using Flit.Diagnostico.Domain.Consultas;
using Flit.Diagnostico.Domain.Dictamen;
using Flit.Diagnostico.Domain.Diagnosticos;
using Flit.Diagnostico.Domain.Saneamiento;
using Flit.Diagnostico.Tests.Aislamiento;
using Flit.Diagnostico.Tests.Api;
using Flit.Diagnostico.Tests.Saneamiento;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using EventoEntidad = Flit.Diagnostico.Api.Modulos.Saneamiento.EventoSaneamiento;

namespace Flit.Diagnostico.Tests.Reportes.Tracking;

/// <summary>
/// Feature B (Oleada 5) — PDF del saneamiento (compañía y back-office), de las versiones del dictamen y de la auditoría de consulta
/// (compañía): alcance y permisos iguales a cada pantalla (+ reportes.descargar en la compañía), H-1, H-2, tope, contenido por lista
/// blanca y sin datos que la pantalla no muestra; PDF real con pdftotext. Con base efímera <c>flit_dgn_*</c>.
/// </summary>
public sealed class TrackingPdfTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 14, 0, 0, TimeSpan.Zero);

    /// <summary>Las del kit (<see cref="PdfSaneo.PalabrasProhibidas"/>) más las propias de Diagnóstico.</summary>
    private static readonly string[] Prohibidas = [.. PdfSaneo.PalabrasProhibidas, "api ", "ambiente"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── Saneamiento, compañía ─────────────────────────────────────────────

    [Fact]
    public async Task Saneamiento_compania_200_vista_reducida_sin_evidencia_ni_eventos_internos()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var empresa = DosEmpresas.En(api).A;
        var yo = Guid.NewGuid();
        var (lote, s) = await GestionDePrueba.SaneamientoAsync(empresa, "TPD101", EstadoSaneamiento.NoProcede, Ct, solicitante: yo);
        var renglon = await GestionDePrueba.RenglonAsync(empresa, s.Id, FuenteSaneamiento.SimitVehiculo, ResultadoRenglonSaneamiento.NoProcede, Ct);
        await using (var db = empresa.Db())
        {
            await db.Set<RenglonSaneamiento>().Where(r => r.Id == renglon.Id).ExecuteUpdateAsync(u => u
                .SetProperty(r => r.EvidenciaNombre, "comprobante-1023456789.pdf").SetProperty(r => r.EvidenciaTamano, 1234L)
                .SetProperty(r => r.EvidenciaSubidaEn, T0).SetProperty(r => r.EvidenciaReferencia, "almacen/evidencia-1")
                .SetProperty(r => r.EvidenciaSha256, new string('a', 64)).SetProperty(r => r.EvidenciaSubidaPor, Guid.NewGuid()).SetProperty(r => r.Nota, "Pagado en ventanilla"), Ct);
            db.AddRange(
                Evento(empresa.Id, s.Id, TipoEventoSaneamiento.Tomado, 1, flit: true),
                Evento(empresa.Id, s.Id, TipoEventoSaneamiento.RenglonActualizado, 2, flit: true, fuente: FuenteSaneamiento.SimitVehiculo, renglon: renglon.Id),
                Evento(empresa.Id, s.Id, TipoEventoSaneamiento.CerradoNoProcede, 3, flit: true, motivo: "No procede por pago externo."));
            await db.SaveChangesAsync(Ct);
        }

        var r = await api.Cliente(TokenCompania(api, empresa.Id, yo)).GetAsync(RutaSaneamiento(lote.Id, lote.Vehiculos[0].Id), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        r.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        Nombre(r).Should().Be($"saneamiento-{lote.Vehiculos[0].Id:N}"[..20] + ".pdf").And.NotContain("TPD101");
        r.Headers.CacheControl!.NoStore.Should().BeTrue();
        var texto = Texto(await r.Content.ReadAsByteArrayAsync(Ct));
        Assert.SkipWhen(texto is null, "pdftotext no está instalado en esta máquina");
        texto.Should().Contain("Saneamiento del vehículo").And.Contain("TPD101").And.Contain("Se solicitó el saneamiento").And.Contain("Tú")
            .And.Contain("FLIT empezó el saneamiento").And.Contain("FLIT cerró el saneamiento: no procede").And.Contain("No procede por pago")
            .And.Contain("Con evidencia").And.Contain("Pagado en ventanilla").And.Contain("Saneamiento no procede");
        texto.Should().NotContain("comprobante").And.NotContain("1023456789").And.NotContain("Se actualizó el concepto");
        texto!.IndexOf("Se solicitó", StringComparison.Ordinal).Should().BeLessThan(texto.IndexOf("FLIT empezó", StringComparison.Ordinal));
        SinProhibidas(texto);
    }

    [Fact]
    public async Task Saneamiento_compania_alcance_y_permisos_como_la_pantalla()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (a, b) = (DosEmpresas.En(api).A, DosEmpresas.En(api).B);
        var (lote, _) = await GestionDePrueba.SaneamientoAsync(a, "TPD102", EstadoSaneamiento.Solicitado, Ct);
        var sinSaneamiento = await SaneamientoDePrueba.LoteAsync(a, ["TPD103"], Ct);
        var ruta = RutaSaneamiento(lote.Id, lote.Vehiculos[0].Id);

        // Sin reportes.descargar: 403 (la pantalla con solo diagnosticos.ver sí abre).
        (await api.Cliente(api.Token(empresa: a.Id, permisos: [Permisos.DiagnosticosVer], roles: ["usuario_diagnostico"])).GetAsync(ruta, Ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await EsH2(await api.Cliente(TokenCompania(api, b.Id, Guid.NewGuid())).GetAsync(ruta, Ct), DocumentoPdfMensajes.SaneamientoFuera);
        // Sin saneamiento no es «fuera de tu alcance»: responde lo mismo que la pantalla (REX).
        var tokenA = TokenCompania(api, a.Id, Guid.NewGuid());
        var pdfSin = await api.Cliente(tokenA).GetAsync(RutaSaneamiento(sinSaneamiento.Id, sinSaneamiento.Vehiculos[0].Id), Ct);
        var pantallaSin = await api.Cliente(tokenA).GetAsync(SaneamientoDePrueba.Ruta(sinSaneamiento.Id, sinSaneamiento.Vehiculos[0].Id), Ct);
        pdfSin.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await pdfSin.Content.ReadAsStringAsync(Ct)).Should().Be(await pantallaSin.Content.ReadAsStringAsync(Ct)).And.NotContain("alcance");
        await EsH2(await api.Cliente(TokenCompania(api, a.Id, Guid.NewGuid())).GetAsync(RutaSaneamiento(lote.Id, sinSaneamiento.Vehiculos[0].Id), Ct),
            DocumentoPdfMensajes.SaneamientoFuera);

        // Visibilidad PROPIOS: quien no creó el lote no lo ve en la pantalla (404) y tampoco en el PDF.
        await using (var db = a.Db())
        {
            db.Add(new Flit.Diagnostico.Api.Modulos.Configuracion.ConfiguracionEmpresa { VisibilidadUsuario = VisibilidadUsuario.Propios });
            await db.SaveChangesAsync(Ct);
        }

        var otro = TokenCompania(api, a.Id, Guid.NewGuid());
        (await api.Cliente(otro).GetAsync(SaneamientoDePrueba.Ruta(lote.Id, lote.Vehiculos[0].Id), Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await EsH2(await api.Cliente(otro).GetAsync(ruta, Ct), DocumentoPdfMensajes.SaneamientoFuera);
    }

    // ── Saneamiento, back-office ──────────────────────────────────────────

    [Fact]
    public async Task Saneamiento_backoffice_200_historial_completo_actores_sin_id_y_auditado()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (a, b) = (DosEmpresas.En(api).A, DosEmpresas.En(api).B);
        var (_, s) = await GestionDePrueba.SaneamientoAsync(a, "TPD201", EstadoSaneamiento.EnGestion, Ct);
        var (yo, otroOperador) = (Guid.NewGuid(), Guid.NewGuid());
        var renglon = await GestionDePrueba.RenglonAsync(a, s.Id, FuenteSaneamiento.SimitVehiculo, ResultadoRenglonSaneamiento.Pendiente, Ct);
        await using (var db = a.Db())
        {
            db.AddRange(
                Evento(a.Id, s.Id, TipoEventoSaneamiento.Tomado, 1, flit: true, usuario: yo),
                Evento(a.Id, s.Id, TipoEventoSaneamiento.RenglonActualizado, 2, flit: true, usuario: otroOperador, fuente: FuenteSaneamiento.SimitVehiculo, renglon: renglon.Id),
                Evento(a.Id, s.Id, TipoEventoSaneamiento.ObservacionEditada, 3, flit: true, usuario: Guid.Empty));
            await db.SaveChangesAsync(Ct);
        }

        var r = await api.Cliente(GestionDePrueba.TokenFlit(api, usuario: yo)).GetAsync(GestionDePrueba.Ruta(s.Id, a.Id, "/historial/pdf"), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        r.Headers.CacheControl!.NoStore.Should().BeTrue();
        await using (var db = DosEmpresas.Contexto(api.BaseDeDatos, null))
            (await db.Set<LecturaBackoffice>().IgnoreQueryFilters().CountAsync(l => l.UsuarioId == yo && l.EmpresaConsultada == a.Id, Ct))
                .Should().Be(1, "la lectura entre compañías queda auditada");
        var texto = Texto(await r.Content.ReadAsByteArrayAsync(Ct));
        Assert.SkipWhen(texto is null, "pdftotext no está instalado en esta máquina");
        texto.Should().Contain("Historial del saneamiento").And.NotContain("Sin estado previo")
            .And.Contain("Saneamiento solicitado → En saneamiento").And.Contain("Se actualizó el concepto SIMIT del vehículo")
            .And.Contain("Se editó la observación").And.Contain("Usuario de la compañía").And.Contain("Tú").And.Contain("Otro operador de FLIT");
        texto.Should().NotContain(yo.ToString()).And.NotContain(otroOperador.ToString());
        SinProhibidas(texto!);

        await EsH2(await api.Cliente(GestionDePrueba.TokenFlit(api)).GetAsync(GestionDePrueba.Ruta(s.Id, b.Id, "/historial/pdf"), Ct), DocumentoPdfMensajes.SaneamientoFuera);
        var sinEmpresa = await api.Cliente(GestionDePrueba.TokenFlit(api)).GetAsync($"{GestionDePrueba.Base}/{s.Id}/historial/pdf", Ct);
        var pantallaSinEmpresa = await api.Cliente(GestionDePrueba.TokenFlit(api)).GetAsync($"{GestionDePrueba.Base}/{s.Id}", Ct);
        sinEmpresa.StatusCode.Should().Be(pantallaSinEmpresa.StatusCode).And.Be(HttpStatusCode.BadRequest);
        (await sinEmpresa.Content.ReadAsStringAsync(Ct)).Should().Be(await pantallaSinEmpresa.Content.ReadAsStringAsync(Ct));
        (await api.Cliente(GestionDePrueba.TokenFlit(api, gestionar: false)).GetAsync(GestionDePrueba.Ruta(s.Id, a.Id, "/historial/pdf"), Ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Saneamiento_backoffice_mas_eventos_que_el_tope_500_H1()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = DosEmpresas.En(api).A;
        var (_, s) = await GestionDePrueba.SaneamientoAsync(a, "TPD202", EstadoSaneamiento.EnGestion, Ct);
        await using (var db = a.Db())
        {
            db.AddRange(Enumerable.Range(0, DocumentoPdfRespuestas.TopeFilas).Select(i =>
                Evento(a.Id, s.Id, TipoEventoSaneamiento.ObservacionEditada, i % 50, flit: true)));
            await db.SaveChangesAsync(Ct);
        }

        var r = await api.Cliente(GestionDePrueba.TokenFlit(api)).GetAsync(GestionDePrueba.Ruta(s.Id, a.Id, "/historial/pdf"), Ct);

        await EsProblema(r, HttpStatusCode.InternalServerError, DocumentoPdfMensajes.SaneamientoFallo);
    }

    [Fact]
    public async Task Fallo_al_armar_500_H1_sin_detalle_interno()
    {
        await using var api = await ApiDePrueba.ConBaseAsync(configurar: b => b.Services.AddSingleton<IDocumentoPdfGenerador, GeneradorQueFalla>());
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = DosEmpresas.En(api).A;
        var (_, s) = await GestionDePrueba.SaneamientoAsync(a, "TPD203", EstadoSaneamiento.EnGestion, Ct);

        var cuerpo = await EsProblema(await api.Cliente(GestionDePrueba.TokenFlit(api)).GetAsync(GestionDePrueba.Ruta(s.Id, a.Id, "/historial/pdf"), Ct),
            HttpStatusCode.InternalServerError, DocumentoPdfMensajes.SaneamientoFallo);
        cuerpo.Should().NotContain("Npgsql");
    }

    // ── Versiones del dictamen ────────────────────────────────────────────

    [Fact]
    public async Task Versiones_200_todas_en_orden_usuario_y_motivo_solo_en_ajuste_sin_id()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (a, b) = (DosEmpresas.En(api).A, DosEmpresas.En(api).B);
        var lote = await SaneamientoDePrueba.LoteAsync(a, ["TPD301"], Ct);
        var vid = lote.Vehiculos[0].Id;
        var autor = Guid.NewGuid();
        await using (var db = a.Db())
        {
            db.AddRange(
                Dictamen(vid, 1, "BLOQUEADO", false, """[{"codigo":"SOAT_NO_VIGENTE","texto":"El SOAT venció.","efecto":"BLOQUEA","fuente":"RUNT"}]""", null, null),
                Dictamen(vid, 2, "VIABLE", true, """[{"codigo":"AJUSTE_FLIT","texto":"Se verificó el pago del SOAT.","efecto":"ADVIERTE","fuente":"RUNT","ajuste":"AGREGADO"}]""",
                    autor, "Ajuste por soporte del cliente"));
            await db.SaveChangesAsync(Ct);
        }

        var ruta = $"{Program.Prefijo}/backoffice/diagnosticos/{lote.Id}/vehiculos/{vid}/dictamen/versiones/pdf?empresa={a.Id}";
        var r = await api.Cliente(TokenAuditoria(api)).GetAsync(ruta, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        Nombre(r).Should().StartWith("versiones-dictamen-").And.NotContain("TPD301");
        var texto = Texto(await r.Content.ReadAsByteArrayAsync(Ct));
        Assert.SkipWhen(texto is null, "pdftotext no está instalado en esta máquina");
        texto.Should().Contain("Versiones del dictamen").And.Contain("Versión 1").And.Contain("Versión 2").And.Contain("Automático")
            .And.Contain("Ajuste FLIT").And.Contain("Ajuste por soporte del cliente").And.Contain("Alertamiento libre").And.Contain("SOAT no vigente")
            .And.Contain("Eliminados");
        texto!.IndexOf("Versión 1", StringComparison.Ordinal).Should().BeLessThan(texto.IndexOf("Versión 2", StringComparison.Ordinal));
        texto.Should().NotContain(autor.ToString()).And.NotContain("SOAT_NO_VIGENTE")
            .And.NotContain("Sin motivo registrado", "usuario y motivo solo van en los ajustes de FLIT, como en la pantalla");
        SinProhibidas(texto);

        await EsH2(await api.Cliente(TokenAuditoria(api)).GetAsync(ruta.Replace(a.Id.ToString(), b.Id.ToString(), StringComparison.Ordinal), Ct),
            DocumentoPdfMensajes.VersionesFuera);
        // Sin dictamen no es «fuera de tu alcance»: responde lo mismo que la pantalla (REX).
        var sinDictamen = await SaneamientoDePrueba.LoteAsync(a, ["TPD302"], Ct);
        var rutaSin = $"{Program.Prefijo}/backoffice/diagnosticos/{sinDictamen.Id}/vehiculos/{sinDictamen.Vehiculos[0].Id}/dictamen/versiones";
        var pdfSin = await api.Cliente(TokenAuditoria(api)).GetAsync($"{rutaSin}/pdf?empresa={a.Id}", Ct);
        var pantallaSin = await api.Cliente(TokenAuditoria(api)).GetAsync($"{rutaSin}?empresa={a.Id}", Ct);
        pdfSin.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await pdfSin.Content.ReadAsStringAsync(Ct)).Should().Be(await pantallaSin.Content.ReadAsStringAsync(Ct)).And.NotContain("alcance");
    }

    // ── Auditoría de consulta, compañía ───────────────────────────────────

    [Fact]
    public async Task Auditoria_200_sin_manuales_tipo_de_error_por_lista_y_sin_respuesta()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var (a, b) = (DosEmpresas.En(api).A, DosEmpresas.En(api).B);
        var lote = await SaneamientoDePrueba.LoteAsync(a, ["TPD401"], Ct);
        var celda = lote.Celda("TPD401", Fuente.SimitVehiculo);
        await using (var db = a.Db())
        {
            db.AddRange(
                Intento(celda, DisparadorIntento.Auto, ResultadoIntento.Error, 0, "TIMEOUT", "Proveedor respondió 504 en https://api.x"),
                Intento(celda, DisparadorIntento.Manual, ResultadoIntento.Success, 1, null, null),
                Intento(celda, DisparadorIntento.Reproceso, ResultadoIntento.Error, 2, "AUTENTICACION", null),
                Intento(celda, DisparadorIntento.Reproceso, ResultadoIntento.Error, 3, "CODIGO_NUEVO_RARO", null),
                Intento(celda, DisparadorIntento.Auto, ResultadoIntento.Success, 4, null, null));
            await db.SaveChangesAsync(Ct);
        }

        var ruta = RutaAuditoria(lote.Id, celda.VehiculoId, "SIMIT_VEHICULO");
        var r = await api.Cliente(TokenCompania(api, a.Id, Guid.NewGuid())).GetAsync(ruta, Ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        Nombre(r).Should().StartWith("auditoria-consulta-simit-vehiculo-");
        var texto = Texto(await r.Content.ReadAsByteArrayAsync(Ct));
        Assert.SkipWhen(texto is null, "pdftotext no está instalado en esta máquina");
        texto.Should().Contain("Auditoría de consulta").And.Contain("La fuente no respondió a tiempo").And.Contain("La fuente rechazó el acceso")
            .And.Contain("La fuente respondió con un error").And.Contain("Reproceso").And.Contain("Automático");
        texto.Should().NotContain("504").And.NotContain("CODIGO_NUEVO_RARO").And.NotContain("Intempo");
        // El intento MANUAL no se ve (la pantalla de la compañía lo oculta): 4 intentos, no 5 (REX). Desde rotula como «Automático» todo lo
        // que no es reproceso, así que lo que lo prueba es el conteo: 2 automáticos + 2 reprocesos.
        Ocurrencias(texto!, "Automático").Should().Be(2);
        Ocurrencias(texto!, "Reproceso").Should().Be(2);
        SinProhibidas(texto!);

        // Mismo alcance y errores que el detalle de la celda.
        (await api.Cliente(api.Token(empresa: a.Id, permisos: [Permisos.DiagnosticosVer], roles: ["usuario_diagnostico"])).GetAsync(ruta, Ct))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await EsH2(await api.Cliente(TokenCompania(api, b.Id, Guid.NewGuid())).GetAsync(ruta, Ct), DocumentoPdfMensajes.AuditoriaFuera);
        var token = TokenCompania(api, a.Id, Guid.NewGuid());
        var pdfInvalida = await api.Cliente(token).GetAsync(RutaAuditoria(lote.Id, celda.VehiculoId, "NO_EXISTE"), Ct);
        var pantallaInvalida = await api.Cliente(token).GetAsync(RutaAuditoria(lote.Id, celda.VehiculoId, "NO_EXISTE").Replace("/auditoria/pdf", "", StringComparison.Ordinal), Ct);
        pdfInvalida.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await pdfInvalida.Content.ReadAsStringAsync(Ct)).Should().Be(await pantallaInvalida.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Auditoria_sin_intentos_dice_sin_intentos()
    {
        await using var api = await ApiDePrueba.ConBaseAsync();
        Assert.SkipWhen(api.Omitir is not null, api.Omitir ?? string.Empty);
        var a = DosEmpresas.En(api).A;
        var lote = await SaneamientoDePrueba.LoteAsync(a, ["TPD402"], Ct);
        var celda = lote.Celda("TPD402", Fuente.Runt);

        var r = await api.Cliente(TokenCompania(api, a.Id, Guid.NewGuid())).GetAsync(RutaAuditoria(lote.Id, celda.VehiculoId, "RUNT"), Ct);

        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        var texto = Texto(await r.Content.ReadAsByteArrayAsync(Ct));
        Assert.SkipWhen(texto is null, "pdftotext no está instalado en esta máquina");
        texto.Should().Contain("Sin intentos");
    }

    // ── Mappers ───────────────────────────────────────────────────────────

    [Fact]
    public void Texto_libre_saneado_y_enmascarado_en_los_tres_pdf_sin_tocar_nombres_ni_placa()
    {
        const string Sucio = "Lo confirmó el proveedor por webhook; CC 1023456789, correo ana.perez@correo.com";
        var renglones = new List<RenglonClienteDto> { new(Guid.NewGuid(), 1, "OTRO", null, Sucio, false, "NO_PROCEDE", Sucio, null) };
        var compania = SaneamientoPdfMapper.Compania(new SaneamientoClienteDto(Guid.NewGuid(), 1, "NO_PROCEDE", T0, true, T0, T0, Sucio, null, Sucio,
            renglones, [new("CERRADO_NO_PROCEDE", T0, "FLIT", null, Sucio)]), "TST731");
        var backoffice = SaneamientoPdfMapper.Backoffice(new SaneamientoBackofficeDto(Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), "Lote", Guid.NewGuid(),
            "TST731", null, "NO_PROCEDE", T0, T0, T0, Sucio, null, Sucio, renglones,
            [new("CERRADO_NO_PROCEDE", T0, "FLIT", null, Sucio, Guid.NewGuid(), null, null)]), Guid.NewGuid());
        var versiones = VersionesDictamenPdfMapper.Mapear(
            [new(1, "VIABLE", true, [new("AJUSTE_FLIT", Sucio, "ADVIERTE", "RUNT", "AGREGADO")], [], "AJUSTE_FLIT", new UsuarioVersionDto(Guid.NewGuid(), "Pedro Proveedor"),
                Sucio, T0, false, false)], "TST731");

        foreach (var d in new[] { compania, backoffice, versiones })
        {
            var t = Texto(d);
            SinProhibidas(t.Replace("Pedro Proveedor", "", StringComparison.Ordinal));
            t.Should().NotContain("1023456789").And.NotContain("ana.perez@").And.Contain("****6789").And.Contain("TST731");
        }

        Texto(versiones).Should().Contain("Pedro Proveedor", "el nombre de una persona no se sanea (8q)");
    }

    [Fact]
    public void Auditoria_rotula_el_identificador_segun_lo_que_es()
    {
        var d = AuditoriaConsultaPdfMapper.Mapear("RUNT", "VIN", "9BWZZZ377VT004251", "COMPLETADO", null, T0, false, null);
        d.Ficha.Should().Contain(new CampoFicha("VIN", "9BWZZZ377VT004251")).And.NotContain(c => c.Etiqueta == "Placa");
        d.Referencia.Should().Contain("VIN 9BWZZZ377VT004251");
    }

    [Fact]
    public void Listas_sin_tecnologia()
    {
        foreach (var t in AuditoriaConsultaPdfMapper.TipoError.Values.Concat(SaneamientoPdfMapper.EventoBackoffice.Values)
                     .Concat(SaneamientoPdfMapper.Estado.Values).Concat(SaneamientoPdfMapper.Fuente.Values))
            SinProhibidas(t);
    }

    [Fact]
    public void Compania_no_pinta_eventos_que_su_pantalla_no_pinta()
    {
        var d = SaneamientoPdfMapper.Compania(new SaneamientoClienteDto(Guid.NewGuid(), 1, "EN_GESTION", T0, true, T0, null, null, null, null, [],
            [
                new("SOLICITADO", T0, "COMPANIA", null, null), new("RENGLON_ACTUALIZADO", T0.AddHours(1), "FLIT", "SOAT", null),
                new("OBSERVACION_EDITADA", T0.AddHours(2), "FLIT", null, null), new("EVENTO_NUEVO", T0.AddHours(3), "FLIT", null, null),
            ]), "TST731");

        d.Secciones.OfType<SeccionLinea>().Single().Tarjetas.Select(t => t.Titulo).Should().Equal("Se solicitó el saneamiento");
        // Como su pantalla, la compañía ve solo la fecha (hora de Colombia: 14:00 UTC del 20/11 → 20/11/2026), nunca la hora.
        d.Ficha.Single(c => c.Etiqueta == "Solicitado").Valor.Should().Be("20/11/2026");
        d.Secciones.OfType<SeccionLinea>().Single().Tarjetas[0].Campos.Single(c => c.Etiqueta == "Fecha").Valor.Should().Be("20/11/2026");
    }

    [Theory]
    [InlineData("COMPANIA", "SOLICITADO", true, "Tú")]
    [InlineData("COMPANIA", "SOLICITADO", false, "Otro usuario de la compañía")]
    [InlineData("COMPANIA", "DESMARCADO", true, "Tu compañía")]
    [InlineData("FLIT", "TOMADO", true, "FLIT")]
    public void Actor_de_la_compania(string actor, string evento, bool porMi, string esperado) =>
        SaneamientoPdfMapper.ActorCompania(actor, evento, porMi).Should().Be(esperado);

    [Fact]
    public void Actor_del_backoffice_nunca_el_id()
    {
        var yo = Guid.NewGuid();
        SaneamientoPdfMapper.ActorBackoffice("COMPANIA", yo, yo).Should().Be("Usuario de la compañía");
        SaneamientoPdfMapper.ActorBackoffice("FLIT", Guid.Empty, yo).Should().Be("FLIT");
        SaneamientoPdfMapper.ActorBackoffice("FLIT", yo, yo).Should().Be("Tú");
        SaneamientoPdfMapper.ActorBackoffice("FLIT", Guid.NewGuid(), yo).Should().Be("Otro operador de FLIT");
        SaneamientoPdfMapper.TituloBackoffice("EVENTO_NUEVO", null).Should().Be("Evento del saneamiento");
    }

    [Theory]
    [InlineData("EXITOSO", null, "Exitoso")]
    [InlineData("ERROR", "TIMEOUT", "Error: La fuente no respondió a tiempo.")]
    [InlineData("ERROR", "LIMITE_PROVEEDOR", "Error: La fuente limitó las consultas por ahora.")]
    [InlineData("ERROR", "OTRO_CODIGO", "Error: La fuente respondió con un error.")]
    public void Resultado_del_intento_por_lista_blanca(string resultado, string? tipo, string esperado) =>
        AuditoriaConsultaPdfMapper.Resultado(resultado, tipo).Should().Be(esperado);

    [Theory]
    [InlineData(850L, "850 ms")]
    [InlineData(2500L, "2,5 s")]
    [InlineData(2250L, "2,3 s")]
    [InlineData(12000L, "12 s")]
    [InlineData(1234567L, "1.234,6 s")]
    public void Duracion_como_la_pantalla(long ms, string esperado) => AuditoriaConsultaPdfMapper.Duracion(ms).Should().Be(esperado);

    // Uso manual: DIAGNOSTICO_PDF_OUT=/ruta/dir dotnet test --filter TrackingPdfTests.Muestra
    [Fact]
    public void Muestra_escribe_los_pdf_de_ejemplo_si_se_pide()
    {
        var dir = Environment.GetEnvironmentVariable("DIAGNOSTICO_PDF_OUT");
        Assert.SkipWhen(string.IsNullOrEmpty(dir), "Solo se ejecuta con DIAGNOSTICO_PDF_OUT");
        Directory.CreateDirectory(dir!);
        var g = new DocumentoPdfGenerador();
        var renglones = new List<RenglonClienteDto>
        {
            new(Guid.NewGuid(), 1, "SIMIT_VEHICULO", "DEUDA", null, true, "SANEADO", "Pagado en ventanilla", new EvidenciaClienteDto("comprobante.pdf", 100, T0)),
            new(Guid.NewGuid(), 1, "OTRO", null, "Embargo registrado", false, "NO_PROCEDE", null, null),
        };
        var compania = new SaneamientoClienteDto(Guid.NewGuid(), 1, "NO_PROCEDE", T0, true, T0.AddHours(1), T0.AddHours(5), "No procede por pago externo.", null,
            "Se confirmó con la secretaría.", renglones,
            [
                new("SOLICITADO", T0, "COMPANIA", null, null), new("TOMADO", T0.AddHours(1), "FLIT", null, null),
                new("RENGLON_AGREGADO", T0.AddHours(2), "FLIT", "SIMIT_VEHICULO", null), new("EVIDENCIA_CARGADA", T0.AddHours(3), "FLIT", "SIMIT_VEHICULO", null),
                new("CERRADO_NO_PROCEDE", T0.AddHours(5), "FLIT", null, "No procede por pago externo."),
            ]);
        File.WriteAllBytes(Path.Combine(dir!, "saneamiento-compania.pdf"), g.Generar(SaneamientoPdfMapper.Compania(compania, "TST731"), T0.AddDays(1)));
        var yo = Guid.NewGuid();
        var backoffice = new SaneamientoBackofficeDto(Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(), "Lote octubre", Guid.NewGuid(), "TST731", "BLOQUEADO",
            "EN_GESTION", T0, T0.AddHours(1), null, null, null, null, renglones,
            [
                new("SOLICITADO", T0, "COMPANIA", null, null, Guid.NewGuid(), null, null), new("TOMADO", T0.AddHours(1), "FLIT", null, null, yo, null, null),
                new("RENGLON_ACTUALIZADO", T0.AddHours(2), "FLIT", "SIMIT_VEHICULO", null, Guid.NewGuid(), null, null),
                new("OBSERVACION_EDITADA", T0.AddHours(3), "FLIT", null, null, Guid.Empty, null, null),
            ]);
        File.WriteAllBytes(Path.Combine(dir!, "saneamiento-backoffice.pdf"), g.Generar(SaneamientoPdfMapper.Backoffice(backoffice, yo), T0.AddDays(1)));
        var versiones = new List<VersionDictamenDto>
        {
            new(1, "BLOQUEADO", false, [new("SOAT_NO_VIGENTE", "El SOAT venció.", "BLOQUEA", "RUNT", null)], [], "AUTOMATICO", null, null, T0, false, false),
            new(2, "VIABLE", true, [new("AJUSTE_FLIT", "Se verificó el pago del SOAT.", "ADVIERTE", "RUNT", "AGREGADO")],
                [new("SOAT_NO_VIGENTE", "El SOAT venció.", "BLOQUEA", "RUNT", null)], "AJUSTE_FLIT", new UsuarioVersionDto(Guid.NewGuid(), "Laura Operadora"),
                "Ajuste por soporte del cliente", T0.AddHours(4), false, false),
        };
        File.WriteAllBytes(Path.Combine(dir!, "versiones-dictamen.pdf"), g.Generar(VersionesDictamenPdfMapper.Mapear(versiones, "TST731"), T0.AddDays(1)));
        var auditoria = new AuditoriaConsulta(T0, T0.AddSeconds(14), 14000, 3,
        [
            new(1, T0, T0.AddSeconds(10), 10000, "ERROR", "AUTOMATICO", false, "TIMEOUT"),
            new(2, T0.AddSeconds(11), T0.AddSeconds(12), 850, "ERROR", "REPROCESO", false, "AUTENTICACION"),
            new(3, T0.AddSeconds(12), T0.AddSeconds(14), 2500, "EXITOSO", "REPROCESO", false),
        ]);
        File.WriteAllBytes(Path.Combine(dir!, "auditoria-consulta.pdf"), g.Generar(
            AuditoriaConsultaPdfMapper.Mapear("SIMIT_VEHICULO", "Placa", "TST731", "COMPLETADO", null, T0.AddSeconds(14), false, auditoria), T0.AddDays(1)));
    }

    // ── Ayudas ────────────────────────────────────────────────────────────

    private static int Ocurrencias(string texto, string palabra) =>
        (texto.Length - texto.Replace(palabra, "", StringComparison.Ordinal).Length) / palabra.Length;

    private static string RutaSaneamiento(Guid lote, Guid vid) => SaneamientoDePrueba.Ruta(lote, vid) + "/historial/pdf";

    private static string RutaAuditoria(Guid lote, Guid vid, string fuente) =>
        $"{Program.Prefijo}{DiagnosticosEndpoints.Ruta}/{lote}/vehiculos/{vid}/consultas/{fuente}/auditoria/pdf";

    private static string TokenCompania(ApiDePrueba api, Guid empresa, Guid usuario) =>
        api.Token(empresa: empresa, permisos: [Permisos.DiagnosticosVer, Permisos.ReportesDescargar], roles: ["usuario_diagnostico"], sujeto: usuario.ToString());

    private static string TokenAuditoria(ApiDePrueba api) =>
        api.Token(permisos: [Permisos.BackofficeVer, Permisos.AuditoriaVer], roles: ["admin_diagnostico"], tipoEmpresa: "FLIT", sujeto: Guid.NewGuid().ToString());

    private static EventoEntidad Evento(
        Guid empresa, Guid sid, TipoEventoSaneamiento tipo, int minuto, bool flit, Guid? usuario = null, FuenteSaneamiento? fuente = null, string? motivo = null,
        Guid? renglon = null) =>
        new()
        {
            TenantId = empresa, SaneamientoId = sid, Evento = tipo, EsFlit = flit, UsuarioId = usuario ?? Guid.NewGuid(), Fuente = fuente, Motivo = motivo,
            RenglonId = renglon,
            // ck_saneamiento_historial_transicion: los eventos de transición llevan su estado anterior y el nuevo.
            EstadoAnterior = tipo switch
            {
                TipoEventoSaneamiento.Tomado => EstadoSaneamiento.Solicitado,
                TipoEventoSaneamiento.CerradoNoProcede or TipoEventoSaneamiento.CerradoSaneado => EstadoSaneamiento.EnGestion,
                _ => null,
            },
            EstadoNuevo = tipo switch
            {
                TipoEventoSaneamiento.Tomado => EstadoSaneamiento.EnGestion,
                TipoEventoSaneamiento.CerradoNoProcede => EstadoSaneamiento.NoProcede,
                TipoEventoSaneamiento.CerradoSaneado => EstadoSaneamiento.Saneado,
                _ => null,
            },
            OcurridoEn = DateTimeOffset.UtcNow.AddMinutes(-29 + minuto),
        };

    private static DictamenVehiculo Dictamen(Guid vid, int version, string veredicto, bool vigente, string alertas, Guid? autor, string? motivo) => new()
    {
        VehiculoId = vid,
        Version = version,
        Vigente = vigente,
        Veredicto = veredicto,
        Alertamientos = alertas,
        CatalogoVersion = CatalogoReglasDictamen.Version,
        RedactadoPor = "PLANTILLA",
        EstadoRedaccion = "PENDIENTE",
        CreadoEn = T0.AddHours(version),
        AnalisisOverride = autor is not null,
        UsuarioOverrideId = autor,
        AjusteMotivo = motivo,
        OverrideEn = autor is null ? null : T0.AddHours(version),
        AjustadoDesdeVersion = autor is null ? null : version - 1,
    };

    private static IntentoConsulta Intento(CeldaConsulta celda, DisparadorIntento disparador, ResultadoIntento estado, int segundo, string? tipoError, string? mensaje) => new()
    {
        DiagnosticoId = celda.DiagnosticoId,
        VehiculoId = celda.VehiculoId,
        ConsultaId = celda.Id,
        Fuente = celda.Fuente,
        Servicio = ServicioConsulta.Intempo,
        Disparador = disparador,
        Inicio = T0.AddSeconds(segundo * 10),
        Fin = T0.AddSeconds((segundo * 10) + 2),
        Estado = estado,
        TipoError = tipoError,
        MensajeError = mensaje,
    };

    private static async Task EsH2(HttpResponseMessage r, string detalle) => await EsProblema(r, HttpStatusCode.NotFound, detalle);

    private static async Task<string> EsProblema(HttpResponseMessage r, HttpStatusCode codigo, string detalle)
    {
        var cuerpo = await r.Content.ReadAsStringAsync(Ct);
        r.StatusCode.Should().Be(codigo, cuerpo);
        JsonDocument.Parse(cuerpo).RootElement.GetProperty("detail").GetString().Should().Be(detalle);
        return cuerpo;
    }

    private static string Nombre(HttpResponseMessage r) => r.Content.Headers.ContentDisposition!.FileName!.Trim('"');

    /// <summary>Todo el texto del documento (sin abrir el PDF).</summary>
    private static string Texto(DocumentoPdf d) =>
        string.Join("\n", d.Ficha.Select(c => $"{c.Etiqueta} {c.Valor}")
            .Concat(d.Secciones.OfType<SeccionLinea>().SelectMany(s => s.Tarjetas).SelectMany(t => new[] { t.Titulo, t.Marca ?? "" }.Concat(t.Campos.Select(c => $"{c.Etiqueta} {c.Valor}"))))
            .Concat(d.Secciones.OfType<SeccionTabla>().SelectMany(s => s.Filas).SelectMany(f => f)));

    private static void SinProhibidas(string texto)
    {
        var minusculas = texto.ToLowerInvariant();
        foreach (var p in Prohibidas)
            minusculas.Should().NotContain(p);
    }

    private static readonly string[] Pdftotext = ["/opt/homebrew/bin/pdftotext", "/usr/bin/pdftotext", "/usr/local/bin/pdftotext"];

    private static string? Texto(byte[] pdf)
    {
        var exe = Pdftotext.FirstOrDefault(File.Exists);
        if (exe is null)
            return null;
        var dir = Directory.CreateTempSubdirectory("dgn-pdf-").FullName;
        try
        {
            var archivo = Path.Combine(dir, "t.pdf");
            File.WriteAllBytes(archivo, pdf);
            var psi = new System.Diagnostics.ProcessStartInfo(exe, [archivo, "-"]) { RedirectStandardOutput = true };
            using var p = System.Diagnostics.Process.Start(psi)!;
            var texto = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return texto;
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private sealed class GeneradorQueFalla : IDocumentoPdfGenerador
    {
        public byte[] Generar(DocumentoPdf documento, DateTimeOffset generado) => throw new InvalidOperationException("Npgsql host=10.0.0.5");
    }
}
