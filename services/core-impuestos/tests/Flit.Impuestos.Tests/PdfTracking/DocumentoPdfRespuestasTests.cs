using Flit.Impuestos.Api.Infraestructura.Pdf;
using Flit.Impuestos.Api.Modulos.Comun;
using Flit.Impuestos.Api.Modulos.Usuarios;
using Flit.Impuestos.Api.Plataforma;
using Flit.Impuestos.Domain;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Flit.Impuestos.Tests.PdfTracking;

/// <summary>
/// Feature B (Oleada 4, corrección de REX) — <see cref="DocumentoPdfRespuestas.EjecutarAsync"/> responde lo mismo que la pantalla:
/// todo lo que traduce el manejador global (403 de la plataforma, escritura entre compañías, conflicto de concurrencia, reglas no 404)
/// se relanza; el 404 es H-2; cualquier otro fallo es H-1. Sin base de datos.
/// </summary>
public sealed class DocumentoPdfRespuestasTests
{
    private static Task<IResult> Ejecutar(Exception ex) => DocumentoPdfRespuestas.EjecutarAsync(
        () => throw ex, new DocumentoPdfGenerador(), "fallo", "fuera", NullLogger.Instance, TestContext.Current.CancellationToken);

    public static TheoryData<Exception> LasQueTraduceLaPantalla()
    {
        var datos = new TheoryData<Exception>();
        foreach (var ex in new Exception[]
                 {
                     new PermisoNegadoException(), new EscrituraEntreEmpresasException(), new DbUpdateConcurrencyException(), new TransicionInvalida(),
                     ReglaException.Prohibido("EMPRESA_SOLO_SUPER_ADMIN", "x"),
                     new ReglaException("EMPRESA_REQUERIDA", "Elige una compañía.", StatusCodes.Status400BadRequest),
                 })
            datos.Add(new TheoryDataRow<Exception>(ex));
        return datos;
    }

    [Theory]
    [MemberData(nameof(LasQueTraduceLaPantalla))]
    public async Task Lo_que_traduce_la_pantalla_se_relanza_y_no_es_500(Exception ex)
    {
        var accion = () => Ejecutar(ex);

        (await accion.Should().ThrowAsync<Exception>()).Which.Should().BeSameAs(ex);
        DocumentoPdfRespuestas.LoTraduceLaPantalla(ex).Should().BeTrue();
    }

    [Fact]
    public async Task El_404_es_H2_y_cualquier_otro_fallo_H1()
    {
        var fuera = await Ejecutar(ReglaException.NoEncontrado("La liquidación"));
        var fallo = await Ejecutar(new InvalidOperationException("Npgsql host"));

        fuera.Should().BeOfType<ProblemHttpResult>().Which.ProblemDetails.Should().Match<Microsoft.AspNetCore.Mvc.ProblemDetails>(p => p.Status == 404 && p.Detail == "fuera");
        fallo.Should().BeOfType<ProblemHttpResult>().Which.ProblemDetails.Should().Match<Microsoft.AspNetCore.Mvc.ProblemDetails>(p => p.Status == 500 && p.Detail == "fallo");
    }

    [Fact]
    public void El_404_del_aprovisionamiento_dice_compania()
    {
        DocumentoPdfMensajes.AprovisionamientoFuera.Should().Be("No puedes descargar el aprovisionamiento de esta compañía: está fuera de tu alcance.");
        DocumentoPdfMensajes.AprovisionamientoFuera.Should().NotContain("empresa");
    }
}
