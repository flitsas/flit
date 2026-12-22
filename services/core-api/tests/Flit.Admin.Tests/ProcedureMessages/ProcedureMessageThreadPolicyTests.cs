using Flit.Tramites.Domain.ProcedureMessages;
using FluentAssertions;
using Xunit;

namespace Flit.Admin.Tests.ProcedureMessages;

/// <summary>
/// HU #15072 (A1) — matriz de acceso del muro por hilo (SP-3; decisiones D-vis y D-cabeza; diseño §2).
/// Uso de ejemplo:
/// <code>
/// ProcedureMessageThreadPolicy.Authorize(ProcedureMessageViewer.SuperAdmin, ProcedureMessageThread.GestorOrganismo, ProcedureMessageOperation.Publicar)
///     // ⇒ ProcedureMessageThreadDecision.SoloLectura (403 hilo_solo_lectura)
/// </code>
/// </summary>
public sealed class ProcedureMessageThreadPolicyTests
{
    private const string OP = ProcedureMessageThread.OrganismoPlataforma;
    private const string GO = ProcedureMessageThread.GestorOrganismo;
    private const string GP = ProcedureMessageThread.GestorPlataforma;

    private const ProcedureMessageThreadDecision Si = ProcedureMessageThreadDecision.Permitido;
    private const ProcedureMessageThreadDecision Ro = ProcedureMessageThreadDecision.SoloLectura;
    private const ProcedureMessageThreadDecision No = ProcedureMessageThreadDecision.NoVisible;

    /// <summary>Tabla completa 4 viewers × 3 hilos × {Leer, Publicar, Editar} (36 casos).</summary>
    public static TheoryData<ProcedureMessageViewer, string, ProcedureMessageOperation, ProcedureMessageThreadDecision> Matriz()
    {
        var data = new TheoryData<ProcedureMessageViewer, string, ProcedureMessageOperation, ProcedureMessageThreadDecision>();
        void Fila(ProcedureMessageViewer v, string hilo, ProcedureMessageThreadDecision leer, ProcedureMessageThreadDecision escribir)
        {
            data.Add(v, hilo, ProcedureMessageOperation.Leer, leer);
            data.Add(v, hilo, ProcedureMessageOperation.Publicar, escribir);
            data.Add(v, hilo, ProcedureMessageOperation.Editar, escribir);
        }

        // Gestor: no ve organismo-plataforma (D-vis, G3); escribe en sus dos hilos.
        Fila(ProcedureMessageViewer.Gestor, OP, No, No);
        Fila(ProcedureMessageViewer.Gestor, GO, Si, Si);
        Fila(ProcedureMessageViewer.Gestor, GP, Si, Si);
        // OT: escribe en organismo-plataforma y gestor-organismo; no ve gestor-plataforma (D-vis, G5).
        Fila(ProcedureMessageViewer.Ot, OP, Si, Si);
        Fila(ProcedureMessageViewer.Ot, GO, Si, Si);
        Fila(ProcedureMessageViewer.Ot, GP, No, No);
        // SA: lee gestor-organismo en solo lectura (D-vis, CF-2); escribe en los otros dos.
        Fila(ProcedureMessageViewer.SuperAdmin, OP, Si, Si);
        Fila(ProcedureMessageViewer.SuperAdmin, GO, Si, Ro);
        Fila(ProcedureMessageViewer.SuperAdmin, GP, Si, Si);
        // Cabeza de red: solo lectura en los 2 hilos del gestor; no ve organismo-plataforma (D-cabeza, G3).
        Fila(ProcedureMessageViewer.Red, OP, No, No);
        Fila(ProcedureMessageViewer.Red, GO, Si, Ro);
        Fila(ProcedureMessageViewer.Red, GP, Si, Ro);
        return data;
    }

    [Theory]
    [MemberData(nameof(Matriz))]
    public void Authorize_TablaCompleta_ViewerPorHiloPorOperacion(
        ProcedureMessageViewer viewer,
        string thread,
        ProcedureMessageOperation operation,
        ProcedureMessageThreadDecision esperado)
    {
        ProcedureMessageThreadPolicy.Authorize(viewer, thread, operation).Should().Be(esperado);
    }

    [Theory]
    [InlineData(ProcedureMessageViewer.Gestor, OP, ProcedureMessageThreadAccess.None)]
    [InlineData(ProcedureMessageViewer.Gestor, GO, ProcedureMessageThreadAccess.ReadWrite)]
    [InlineData(ProcedureMessageViewer.Gestor, GP, ProcedureMessageThreadAccess.ReadWrite)]
    [InlineData(ProcedureMessageViewer.Ot, OP, ProcedureMessageThreadAccess.ReadWrite)]
    [InlineData(ProcedureMessageViewer.Ot, GO, ProcedureMessageThreadAccess.ReadWrite)]
    [InlineData(ProcedureMessageViewer.Ot, GP, ProcedureMessageThreadAccess.None)]
    [InlineData(ProcedureMessageViewer.SuperAdmin, OP, ProcedureMessageThreadAccess.ReadWrite)]
    [InlineData(ProcedureMessageViewer.SuperAdmin, GO, ProcedureMessageThreadAccess.Read)]
    [InlineData(ProcedureMessageViewer.SuperAdmin, GP, ProcedureMessageThreadAccess.ReadWrite)]
    [InlineData(ProcedureMessageViewer.Red, OP, ProcedureMessageThreadAccess.None)]
    [InlineData(ProcedureMessageViewer.Red, GO, ProcedureMessageThreadAccess.Read)]
    [InlineData(ProcedureMessageViewer.Red, GP, ProcedureMessageThreadAccess.Read)]
    public void Resolve_MatrizDelDiseno_ViewerPorHilo(
        ProcedureMessageViewer viewer,
        string thread,
        ProcedureMessageThreadAccess esperado)
    {
        ProcedureMessageThreadPolicy.Resolve(viewer, thread).Should().Be(esperado);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" gestor-organismo")]
    [InlineData("GESTOR-ORGANISMO")]
    [InlineData("OT_SA")]
    [InlineData("otro-hilo")]
    public void Authorize_HiloInvalido_EsNoVisibleParaTodoViewerYOperacion(string? thread)
    {
        foreach (var viewer in Enum.GetValues<ProcedureMessageViewer>())
        {
            ProcedureMessageThreadPolicy.Resolve(viewer, thread).Should().Be(ProcedureMessageThreadAccess.None);
            foreach (var op in Enum.GetValues<ProcedureMessageOperation>())
            {
                ProcedureMessageThreadPolicy.Authorize(viewer, thread, op).Should().Be(No);
            }
        }
    }

    [Fact]
    public void Resolve_ViewerDesconocido_FailClosed()
    {
        foreach (var thread in ProcedureMessageThread.All)
        {
            ProcedureMessageThreadPolicy.Resolve((ProcedureMessageViewer)99, thread)
                .Should().Be(ProcedureMessageThreadAccess.None);
        }
    }

    [Fact]
    public void Thread_LiteralesExactosEIsValidOrdinal()
    {
        ProcedureMessageThread.All.Should().Equal("organismo-plataforma", "gestor-organismo", "gestor-plataforma");
        ProcedureMessageThread.All.Should().OnlyContain(t => ProcedureMessageThread.IsValid(t));
        ProcedureMessageThread.IsValid("Gestor-Plataforma").Should().BeFalse();
        ProcedureMessageThread.IsValid("gestor-plataforma ").Should().BeFalse();
        ProcedureMessageThread.IsValid(null).Should().BeFalse();
    }

    [Fact]
    public void Contrato_LadoGestorCodigoYEstadoDeSoloLectura()
    {
        ProcedureMessageAuthorSide.Gestor.Should().Be("GESTOR");
        ProcedureMessageErrorCodes.HiloSoloLectura.Should().Be("hilo_solo_lectura");
        Enum.IsDefined(ProcedureMessageOperationStatus.ReadOnly).Should().BeTrue();
    }
}
