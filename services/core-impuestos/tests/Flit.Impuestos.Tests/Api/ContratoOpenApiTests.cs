using System.Text.RegularExpressions;
using FluentAssertions;
using Flit.Impuestos.Api;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Flit.Impuestos.Tests.Api;

/// <summary>
/// HU #14959 (S2) — el contrato <c>contracts/openapi/impuestos.v1.yaml</c> es la 1.8.0 y documenta toda ruta que la API
/// mapea bajo <see cref="Program.Prefijo"/>. Una ruta mapeada que falta en el yaml hace fallar la prueba con su nombre.
/// </summary>
/// <example>
/// <code>
/// var rutas = ContratoOpenApiTests.RutasDelContrato();
/// rutas.Should().Contain("/api/v1/impuestos/liquidaciones/placas");
/// </code>
/// </example>
public sealed partial class ContratoOpenApiTests
{
    [Fact]
    public void El_contrato_es_la_1_8_0_con_las_rutas_de_flota()
    {
        var texto = File.ReadAllText(RutaContrato());
        texto.Should().Contain("version: \"1.8.0\"");
        texto.Should().Contain("Deltas 1.5.0").And.Contain("Deltas 1.6.0").And.Contain("Deltas 1.7.0").And.Contain("Deltas 1.8.0");
        var rutas = RutasDelContrato();
        rutas.Should().Contain([
            "/api/v1/impuestos/liquidaciones/placas",
            "/api/v1/impuestos/liquidaciones/placas/resumen",
            "/api/v1/impuestos/liquidaciones/placas/{}/ejecuciones",
            "/api/v1/impuestos/liquidaciones/placas/{}/liquidar",
            "/api/v1/impuestos/liquidaciones/reprocesos",
            "/api/v1/impuestos/liquidaciones/masiva/trabajos",
            "/api/v1/impuestos/liquidaciones/masiva/trabajos/{}",
            "/api/v1/impuestos/liquidaciones/{}/items/{}/runt",
        ]);
    }

    [Fact]
    public void El_contrato_publica_el_historial_de_pagos_de_una_obligacion_con_la_marca_de_anulado()
    {
        // HU #14959 (D21): GET /gerencial/obligaciones/{id}/pagos devuelve PagoObligacion[] y cada pago dice si está anulado.
        var lineas = File.ReadAllLines(RutaContrato());
        var ruta = Array.IndexOf(lineas, "  /api/v1/impuestos/gerencial/obligaciones/{obligacionId}/pagos:");
        ruta.Should().BeGreaterThan(0);
        var bloque = lineas.Skip(ruta + 1).TakeWhile(l => !l.StartsWith("  /", StringComparison.Ordinal)).ToList();
        bloque.Should().Contain("    get:").And.Contain(l => l.Contains("operationId: listarPagosObligacion", StringComparison.Ordinal));
        var esquema = Array.IndexOf(lineas, "    PagoObligacion:");
        var propiedades = lineas.Skip(esquema + 1).TakeWhile(l => l.Length == 0 || l.StartsWith("      ", StringComparison.Ordinal)).ToList();
        propiedades.Should().Contain(l => l.Contains("anulado: { type: boolean }", StringComparison.Ordinal));
        propiedades.Should().Contain(l => l.Contains("required:", StringComparison.Ordinal) && l.Contains("anulado", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("PlacaFlota", "situacion,situacionTotal,ultimaFallida,NO_APLICA,COACTIVO,CON_DEUDA,AL_DIA,SIN_OBLIGACION,SIN_COBERTURA,EN_CURSO,SIN_INFORMACION")]
    [InlineData("ResumenPlacasFlota", "conDeuda,coactivo,alDia,sinObligacion,sinInformacion,noAplica,departamentos,sinValor")]
    [InlineData("VigenciaEjecucion", "motivoNoLiquidable,maxLength: 300")]
    [InlineData("Periodo", "motivoNoLiquidable,maxLength: 300")]
    public void El_contrato_1_6_0_publica_la_situacion_el_resumen_y_el_motivo_no_liquidable(string esquema, string campos)
    {
        // Ajustes Kyverum (HU #14959): campos exactos que consume el frontend de flota.
        var lineas = File.ReadAllLines(RutaContrato());
        var inicio = Array.IndexOf(lineas, $"    {esquema}:");
        inicio.Should().BeGreaterThan(0, $"falta el esquema {esquema}");
        var bloque = string.Join('\n', lineas.Skip(inicio + 1).TakeWhile(l => l.Length == 0 || l.StartsWith("      ", StringComparison.Ordinal)));
        foreach (var campo in campos.Split(','))
            bloque.Should().Contain(campo, $"{esquema} debe publicar {campo}");
        var ruta = Array.IndexOf(lineas, "  /api/v1/impuestos/liquidaciones/placas:");
        string.Join('\n', lineas.Skip(ruta + 1).TakeWhile(l => !l.StartsWith("  /", StringComparison.Ordinal))).Should().Contain("name: situacion");
    }

    [Theory]
    [InlineData("VigenciaEjecucion", "procesosFiscales,#/components/schemas/ProcesoFiscal")]
    [InlineData("Periodo", "procesosFiscales,#/components/schemas/ProcesoFiscal")]
    [InlineData("ProcesoFiscal", "codigo,descripcion,estado,resolucion,maxLength: 300,maxLength: 64,nullable: true")]
    public void El_contrato_1_6_0_publica_los_procesos_fiscales_por_vigencia(string esquema, string campos)
    {
        // Contrato del webhook §4.2.1 (HU #14959): procesos fiscales por vigencia y el literal de su señal, en los Deltas 1.6.0.
        var texto = File.ReadAllText(RutaContrato());
        var lineas = File.ReadAllLines(RutaContrato());
        var inicio = Array.IndexOf(lineas, $"    {esquema}:");
        inicio.Should().BeGreaterThan(0, $"falta el esquema {esquema}");
        var bloque = string.Join('\n', lineas.Skip(inicio + 1).TakeWhile(l => l.Length == 0 || l.StartsWith("      ", StringComparison.Ordinal)));
        foreach (var campo in campos.Split(','))
            bloque.Should().Contain(campo, $"{esquema} debe publicar {campo}");
        texto.Should().Contain("version: \"1.8.0\"");
        var deltas = texto[texto.IndexOf("Deltas 1.6.0", StringComparison.Ordinal)..texto.IndexOf("Delta 1.2.2", StringComparison.Ordinal)];
        deltas.Should().Contain("procesosFiscales").And.Contain("COACTIVO");
        texto.Should().Contain("procesoFiscal: Proceso fiscal o de cobro coactivo");
    }

    [Theory]
    [InlineData("ContactoLiquidacionEntrada", "departamentoDireccion: { type: string, nullable: true, pattern: \"^[0-9]{2}$\" },celular: { type: string, nullable: true, pattern: \"^[0-9]{1,10}$\" },telefono: { type: string, nullable: true, pattern: \"^[0-9]{7}$\" }")]
    [InlineData("ContactoLiquidacion", "departamentoDireccion: { type: string, nullable: true, pattern: \"^[0-9]{2}$\" },celular: { type: string, nullable: true, pattern: \"^[0-9]{1,10}$\" },telefono: { type: string, nullable: true, pattern: \"^[0-9]{7}$\" }")]
    public void El_contrato_1_7_0_publica_el_departamento_y_el_celular_del_contacto(string esquema, string campos)
    {
        // HU #14959: el contacto suma departamento de la dirección (DANE) y celular; el fijo es de 7 dígitos. Literales de los errores.
        var texto = File.ReadAllText(RutaContrato());
        var lineas = File.ReadAllLines(RutaContrato());
        var inicio = Array.IndexOf(lineas, $"    {esquema}:");
        inicio.Should().BeGreaterThan(0, $"falta el esquema {esquema}");
        var bloque = string.Join('\n', lineas.Skip(inicio + 1).TakeWhile(l => l.Length == 0 || l.StartsWith("      ", StringComparison.Ordinal)));
        foreach (var campo in campos.Split(','))
            bloque.Should().Contain(campo, $"{esquema} debe publicar {campo}");
        texto.Should().Contain("CELULAR_INVALIDO: El celular debe tener máximo 10 dígitos.")
            .And.Contain("TELEFONO_INVALIDO: El teléfono debe tener 7 dígitos.")
            .And.Contain("CONTACTO_SIN_DATOS: Escribe al menos una dirección, un correo, un teléfono o un celular.");
    }

    [Fact]
    public void El_contrato_1_8_0_publica_los_tipos_de_recibo_de_los_documentos_del_portal_y_la_constancia()
    {
        // Contrato del webhook §4.4, §4.6 y §10 (HU #14959): TipoRecibo = el enum del servicio, con sus etiquetas; el detalle de la
        // placa (ReciboEjecucion) conserva RECIBO y PAZ_Y_SALVO y suma los cuatro tipos nuevos.
        var texto = File.ReadAllText(RutaContrato());
        var lineas = File.ReadAllLines(RutaContrato());
        var inicio = Array.IndexOf(lineas, "    TipoRecibo:");
        inicio.Should().BeGreaterThan(0);
        var bloque = string.Join('\n', lineas.Skip(inicio + 1).TakeWhile(l => l.Length == 0 || l.StartsWith("      ", StringComparison.Ordinal)));
        var codigos = string.Join(", ", Enum.GetValues<Flit.Impuestos.Api.Persistence.TipoRecibo>().Select(Flit.Impuestos.Api.Persistence.CodigosDeEnum.Codigo));
        bloque.Should().Contain($"enum: [{codigos}]")
            .And.Contain("VIGENCIA: Recibo de vigencia").And.Contain("CONSOLIDADO: Recibo consolidado").And.Contain("PAZ_Y_SALVO: Paz y salvo")
            .And.Contain("HISTORIAL_PAGOS: Historial de pagos").And.Contain("ESTADO_CUENTA: Estado de cuenta")
            .And.Contain("NOTIFICACION: Notificación").And.Contain("CONSTANCIA_CONSULTA: Constancia de consulta");
        codigos.Should().Be("VIGENCIA, CONSOLIDADO, PAZ_Y_SALVO, HISTORIAL_PAGOS, ESTADO_CUENTA, NOTIFICACION, CONSTANCIA_CONSULTA");
        var ejecucion = Array.IndexOf(lineas, "    ReciboEjecucion:");
        string.Join('\n', lineas.Skip(ejecucion + 1).TakeWhile(l => l.Length == 0 || l.StartsWith("      ", StringComparison.Ordinal)))
            .Should().Contain("tipo: { type: string, enum: [RECIBO, PAZ_Y_SALVO, HISTORIAL_PAGOS, ESTADO_CUENTA, NOTIFICACION, CONSTANCIA_CONSULTA] }");
        texto.Should().Contain("version: \"1.8.0\"");
        var deltas = texto[texto.IndexOf("Deltas 1.8.0", StringComparison.Ordinal)..texto.IndexOf("Deltas 1.7.0", StringComparison.Ordinal)];
        deltas.Should().Contain("documents").And.Contain("consultationRecordFileId").And.Contain("CONSTANCIA_CONSULTA");
    }

    [Theory]
    [InlineData("KpisGerenciales", "fechaCorte,totalPlacas,presupuestoProrrateado,companiasSinPresupuesto,conteoPorEstado,deudaSinCuantificar,porDepartamento,riesgoInminente,cobertura,ejecucion,costoPromedio,costoPromedioPorEnergia,costoPromedioPorAntiguedad,liquidadoPleno,descuentoCapturado,descuentoDisponible,moraRealizada,moraEnCurso,liquidadoPlenoAcum,pagadoAcum,pagadoInformadoAcum,pagadoInferidoAcum,PAGADA_CON_DESCUENTO,PENDIENTE_EN_VENTANA,SIN_LIQUIDAR,DEUDA_SIN_CUANTIFICAR,holgura")]
    [InlineData("DescuentosGerenciales", "fechaCorte,totalPlacas,descuentoInformado,dias")]
    [InlineData("ComposicionFlota", "fechaCorte,totalPlacas,matrizServicioEnergia,avaluoPromedio,impuestoPromedio")]
    [InlineData("GrupoComposicion", "placasGravadas,promedioPorVehiculo")]
    [InlineData("ObligacionAuditoria", "impuestoPleno,avaluo,servicio,energia,antiguedad,diferencia,tipoDiferencia,AHORRO,MORA")]
    [InlineData("PaginaAuditoriaGerencial", "fechaCorte,totalPlacas,page,pageSize,total")]
    [InlineData("ProyeccionAnual", "fechaCorte,totalPlacas,cierreActual,nombre,variacionVsCierre,porEnergia,vehiculosAcantiladoEco,ahorroBeneficios")]
    public void El_contrato_1_5_0_publica_los_campos_gerenciales(string esquema, string campos)
    {
        // HU #14959 (plan de revisión gerencial §4, C-API-1..9): campos exactos que consume el frontend.
        var lineas = File.ReadAllLines(RutaContrato());
        var inicio = Array.IndexOf(lineas, $"    {esquema}:");
        inicio.Should().BeGreaterThan(0, $"falta el esquema {esquema}");
        var bloque = string.Join('\n', lineas.Skip(inicio + 1).TakeWhile(l => l.Length == 0 || l.StartsWith("      ", StringComparison.Ordinal)));
        foreach (var campo in campos.Split(','))
            bloque.Should().Contain(campo, $"{esquema} debe publicar {campo}");
    }

    [Fact]
    public void El_contrato_1_5_0_documenta_rangos_de_antiguedad_y_parametros_de_la_proyeccion()
    {
        var texto = File.ReadAllText(RutaContrato());
        texto.Should().Contain("enum: [\"0-2\", \"3\", \"4\", \"5+\"]");
        var lineas = File.ReadAllLines(RutaContrato());
        var ruta = Array.IndexOf(lineas, "  /api/v1/impuestos/gerencial/proyeccion:");
        var bloque = string.Join('\n', lineas.Skip(ruta + 1).TakeWhile(l => !l.StartsWith("  /", StringComparison.Ordinal)));
        bloque.Should().Contain("name: ipc").And.Contain("name: vehiculosNuevos").And.Contain("name: porcentajeElectricos")
            .And.Contain("FiltroGerencialServicio").And.Contain("FiltroGerencialAntiguedad");
        var auditoria = Array.IndexOf(lineas, "  /api/v1/impuestos/gerencial/auditoria:");
        string.Join('\n', lineas.Skip(auditoria + 1).TakeWhile(l => !l.StartsWith("  /", StringComparison.Ordinal))).Should().Contain("BusquedaAuditoria");
        var excel = Array.IndexOf(lineas, "  /api/v1/impuestos/gerencial/{vista}/excel:");
        string.Join('\n', lineas.Skip(excel + 1).TakeWhile(l => !l.StartsWith("  /", StringComparison.Ordinal))).Should().Contain("BusquedaAuditoria").And.Contain("name: placa");
        lineas[Array.IndexOf(lineas, "    BusquedaAuditoria:") + 1].Should().Be("      name: q");
        texto.Should().Contain("TRAMOS_INVALIDOS").And.Contain("PAGO_DUPLICADO");
    }

    [Theory]
    [InlineData("/api/v1/impuestos/gerencial/vigencias:")]
    [InlineData("/api/v1/impuestos/gerencial/resumen:")]
    public void Las_rutas_retiradas_en_F4_ya_no_estan_en_el_contrato(string ruta)
    {
        // HU #14959 (F3): /gerencial/kpis y el reporte flota-pagos las reemplazan; el plan las borra en F4.
        File.ReadAllLines(RutaContrato()).Should().NotContain("  " + ruta);
    }

    [Fact]
    public async Task Toda_ruta_mapeada_esta_en_el_contrato()
    {
        await using var api = await ApiDePrueba.SinBaseAsync();
        var mapeadas = api.App.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(e => "/" + e.RoutePattern.RawText!.TrimStart('/'))
            .Where(r => r.StartsWith(Program.Prefijo, StringComparison.Ordinal) && !r.Contains("{*", StringComparison.Ordinal))
            .Select(Normalizar)
            .Distinct()
            .ToList();
        var contrato = RutasDelContrato();

        var faltantes = mapeadas.Where(r => !contrato.Contains(r)).ToList();

        mapeadas.Should().NotBeEmpty();
        faltantes.Should().BeEmpty("toda ruta mapeada debe estar en impuestos.v1.yaml; faltan: {0}", string.Join(", ", faltantes));
    }

    /// <summary>Las rutas de <c>paths</c> del yaml, con cada parámetro como <c>{}</c>.</summary>
    public static HashSet<string> RutasDelContrato() =>
        File.ReadAllLines(RutaContrato())
            .Select(l => RutaYaml().Match(l))
            .Where(m => m.Success)
            .Select(m => Normalizar(m.Groups[1].Value))
            .ToHashSet(StringComparer.Ordinal);

    private static string Normalizar(string ruta) => Parametro().Replace(ruta.TrimEnd('/'), "{}");

    private static string RutaContrato()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "contracts", "openapi", "impuestos.v1.yaml")))
            dir = dir.Parent;
        dir.Should().NotBeNull("las pruebas corren dentro del repo");
        return Path.Combine(dir!.FullName, "contracts", "openapi", "impuestos.v1.yaml");
    }

    [GeneratedRegex("^  (/api/v1/impuestos[^:]*):\\s*$")]
    private static partial Regex RutaYaml();

    [GeneratedRegex("\\{[^}]+\\}")]
    private static partial Regex Parametro();
}
