using Flit.Infrastructure.MandatarioIdentidadAvisos;
using Flit.Infrastructure.Notifications;
using Flit.Infrastructure.Persistence;
using Flit.Infrastructure.Persistence.Entities.Admin;
using Flit.Infrastructure.Persistence.Repositories;
using Flit.Modules.Security.Domain.Auth;
using Flit.Tramites.Application.UseCases.Persons;
using Flit.Tramites.Domain.Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Flit.Infrastructure.Tests.MandatarioIdentidadAvisos;

/// <summary>
/// HU #14790 (Feature #14787, Épica #12975) — avisos diarios de vencimiento de la identidad del mandatario. Ejercita el runner
/// real sobre InMemory con un reloj fijo, un almacén que respeta el UNIQUE (mandatario, día) y un emisor de correo de captura.
/// «Hoy» es el día calendario de Colombia (huso fijo -05:00).
/// </summary>
public sealed class MandatarioIdentidadAvisosTests
{
    // 2026-12-10 12:00 UTC = 07:00 del 10-dic en Colombia.
    private static readonly DateTimeOffset Mediodia = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Hoy = new(2026, 12, 10);
    private static readonly int[] DiasAvisados = [4, 1];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Reloj(DateTimeOffset ahora) : TimeProvider
    {
        public DateTimeOffset Ahora { get; set; } = ahora;
        public override DateTimeOffset GetUtcNow() => Ahora;
    }

    /// <summary>Almacén que imita el UNIQUE (mandate_signer_id, fecha_aviso) de la tabla.</summary>
    private sealed class AlmacenFake : IMandatarioIdentidadAvisoStore
    {
        public Dictionary<(Guid Signer, DateOnly Fecha), (Guid Id, int Dias, string Resultado)> Filas { get; } = [];

        public Task<Guid?> TryClaimAsync(Guid mandateSignerId, DateOnly fechaAviso, int diasRestantes, DateTimeOffset now, CancellationToken ct = default)
        {
            if (Filas.ContainsKey((mandateSignerId, fechaAviso)))
                return Task.FromResult<Guid?>(null);
            var id = Guid.NewGuid();
            Filas[(mandateSignerId, fechaAviso)] = (id, diasRestantes, MandatarioIdentidadAvisoResultados.Pendiente);
            return Task.FromResult<Guid?>(id);
        }

        public Task CompleteAsync(Guid noticeId, string resultado, CancellationToken ct = default)
        {
            var key = Filas.First(f => f.Value.Id == noticeId).Key;
            Filas[key] = Filas[key] with { Resultado = resultado };
            return Task.CompletedTask;
        }
    }

    private sealed class EmisorFake : IEmailSender
    {
        public List<EmailMessage> Enviados { get; } = [];
        public bool Falla { get; set; }

        public Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Enviados.Add(message);
            return Task.FromResult(Falla ? EmailSendResult.Failed(EmailSendOutcome.ConfigurationIncomplete) : EmailSendResult.Sent);
        }
    }

    private sealed class Escenario
    {
        public FlitDbContext Db { get; } = new(new DbContextOptionsBuilder<FlitDbContext>()
            .UseInMemoryDatabase($"avisos-identidad-mandatario-{Guid.NewGuid()}").Options);
        public Reloj Reloj { get; } = new(Mediodia);
        public AlmacenFake Almacen { get; } = new();
        public EmisorFake Emisor { get; } = new();

        public MandatarioIdentidadAvisosRunner Runner() => new(
            Db,
            new IdentityVigenciaPorDocumentoResolver(new ProcedureInstanceRepository(Db)),
            Almacen,
            Emisor,
            Options.Create(new NotificationEmailAssetsOptions { BaseUrl = "https://assets.test/email-assets" }),
            Reloj,
            NullLogger<MandatarioIdentidadAvisosRunner>.Instance);

        public async Task<MandatarioIdentidadAvisosResumen> CorrerAsync() => await Runner().RunAsync(Ct);

        /// <summary>Avanza el reloj a las 07:00 (Colombia) del día indicado.</summary>
        public void Dia(DateOnly dia) =>
            Reloj.Ahora = new DateTimeOffset(dia.Year, dia.Month, dia.Day, 12, 0, 0, TimeSpan.Zero);

        public async Task<MandateSigner> MandatarioAsync(
            DateOnly? validTo,
            string kind = "range",
            string model = "natural",
            string? method = "biometria",
            bool activo = true,
            Guid? vault = null,
            bool borrado = false,
            DateOnly? validFrom = null,
            string documento = "1020304050")
        {
            var signer = new MandateSigner
            {
                Id = Guid.NewGuid(),
                TransitOfficeId = Guid.NewGuid(),
                FullName = "Ana Restrepo",
                DocumentType = "CC",
                DocumentNumber = model == "formato_blanco" ? null : documento,
                IntegrityHash = new string('a', 64),
                Email = "ficha@flit.test",
                RegisteredAt = Mediodia.AddYears(-1),
                IsActive = activo,
                SignerModel = model,
                SignatureMethod = method,
                SignatureVaultId = vault,
                ValidityKind = kind,
                ValidFrom = validFrom ?? validTo?.AddDays(-60),
                ValidTo = validTo,
                DeletedAt = borrado ? Mediodia : null,
                CreatedAt = Mediodia.AddYears(-1),
            };
            Db.MandateSigners.Add(signer);
            await Db.SaveChangesAsync(Ct);
            return signer;
        }

        public async Task<ProcedureInstanceBiometricValidation> ValidacionAsync(
            MandateSigner signer,
            string status = BiometricEstados.Aprobado,
            string email = "operativo@flit.test",
            string registeredEmail = "registrado@flit.test",
            string? documento = null,
            DateTimeOffset? creada = null)
        {
            var creadaEn = creada ?? Mediodia.AddDays(-20);
            var v = new ProcedureInstanceBiometricValidation
            {
                Id = Guid.NewGuid(),
                TenantId = Guid.NewGuid(),
                PartyRole = BiometricRules.ParteMandatario,
                MandateSignerId = signer.Id,
                DocumentType = "CC",
                DocumentNumber = documento ?? signer.DocumentNumber ?? "1020304050",
                Email = email,
                RegisteredEmail = registeredEmail,
                Status = status,
                Provider = BiometricProviders.Kyverum,
                TokenHash = Guid.NewGuid().ToString("N"),
                ExpiresAt = creadaEn.AddHours(1),
                ValidatedAt = status == BiometricEstados.Aprobado ? creadaEn.AddMinutes(5) : null,
                CreatedAt = creadaEn,
            };
            Db.ProcedureInstanceBiometricValidations.Add(v);
            await Db.SaveChangesAsync(Ct);
            return v;
        }

        /// <summary>Mandatario elegible: natural, biometría, rango que termina en <paramref name="diasParaFin"/> días, con aprobada propia.</summary>
        public async Task<MandateSigner> ElegibleAsync(int diasParaFin, string email = "operativo@flit.test")
        {
            var s = await MandatarioAsync(Hoy.AddDays(diasParaFin));
            await ValidacionAsync(s, email: email);
            return s;
        }
    }

    // ── AC1 — días −5…0 con el asunto correcto ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(5)]
    [InlineData(4)]
    [InlineData(3)]
    [InlineData(2)]
    [InlineData(1)]
    public async Task AC1_EnLosDias5a1AntesDelFin_SeEnviaUnCorreo_ConElAsuntoConLaFecha(int dias)
    {
        var e = new Escenario();
        await e.ElegibleAsync(dias);

        var resumen = await e.CorrerAsync();

        resumen.Enviados.Should().Be(1);
        e.Emisor.Enviados.Should().ContainSingle().Which.Subject
            .Should().Be($"Tu validación de identidad vence el {Hoy.AddDays(dias):dd/MM/yyyy}");
        e.Almacen.Filas.Values.Should().ContainSingle().Which.Dias.Should().Be(dias);
    }

    [Fact]
    public async Task HU15259_ElDeFlit_ConVariasCompanias_RecibeUnSoloAvisoAlDia_YQuedaRegistrado()
    {
        var e = new Escenario();
        var flit = await e.ElegibleAsync(3);
        flit.IsFlit = true;
        flit.TransitOfficeId = null;
        for (var i = 0; i < 3; i++)
        {
            e.Db.MandateSignerCompanies.Add(new MandateSignerCompany
            {
                Id = Guid.NewGuid(), MandateSignerId = flit.Id, TransitOfficeId = Guid.NewGuid(),
                CompanyTenantId = Guid.NewGuid(), IsActive = true, CreatedAt = Mediodia,
            });
        }

        await e.Db.SaveChangesAsync(Ct);

        await e.CorrerAsync();
        var segunda = await e.CorrerAsync();

        segunda.YaAvisados.Should().Be(1);
        e.Emisor.Enviados.Should().ContainSingle();
        e.Almacen.Filas.Values.Should().ContainSingle().Which.Resultado.Should().Be(MandatarioIdentidadAvisoResultados.Enviado);
    }

    [Fact]
    public async Task AC1_ElDiaDelFin_SeEnviaConElAsuntoVenceHoy()
    {
        var e = new Escenario();
        await e.ElegibleAsync(0);

        await e.CorrerAsync();

        e.Emisor.Enviados.Should().ContainSingle().Which.Subject.Should().Be("Tu validación de identidad vence hoy");
    }

    [Theory]
    [InlineData(6)]
    [InlineData(10)]
    [InlineData(-1)]
    public async Task AC1_FueraDeLaVentana_NoSeEnvia(int dias)
    {
        var e = new Escenario();
        await e.ElegibleAsync(dias);

        (await e.CorrerAsync()).Enviados.Should().Be(0);
        e.Emisor.Enviados.Should().BeEmpty();
    }

    [Fact]
    public async Task AC1_HoyEsElDiaCalendarioDeColombia_NoElDeUtc()
    {
        // 10-dic 03:00 UTC = 9-dic 22:00 en Colombia: el rango que termina el 9 «vence hoy», no está vencido.
        var e = new Escenario();
        e.Reloj.Ahora = new DateTimeOffset(2026, 12, 10, 3, 0, 0, TimeSpan.Zero);
        var s = await e.MandatarioAsync(new DateOnly(2026, 12, 9));
        await e.ValidacionAsync(s);

        await e.CorrerAsync();

        e.Emisor.Enviados.Should().ContainSingle().Which.Subject.Should().Be("Tu validación de identidad vence hoy");
        e.Almacen.Filas.Keys.Should().ContainSingle().Which.Fecha.Should().Be(new DateOnly(2026, 12, 9));
    }

    // ── AC2 — destinatario: el Email operativo de la validación aprobada ───────────────────────────

    [Fact]
    public async Task AC2_ElDestinatarioEsElEmailOperativoDeLaValidacion_NoElRegistradoNiElDeLaFicha()
    {
        var e = new Escenario();
        var s = await e.MandatarioAsync(Hoy.AddDays(3));
        await e.ValidacionAsync(s, email: "operativo@flit.test", registeredEmail: "registrado@flit.test");

        await e.CorrerAsync();

        var mensaje = e.Emisor.Enviados.Should().ContainSingle().Subject;
        mensaje.ToEmail.Should().Be("operativo@flit.test");
        mensaje.ToEmail.Should().NotBe("registrado@flit.test").And.NotBe("ficha@flit.test");
    }

    [Fact]
    public async Task AC2_SinCorreoEnLaValidacion_NoSeEnvia_YQuedaComoSinDestinatario()
    {
        var e = new Escenario();
        var s = await e.MandatarioAsync(Hoy.AddDays(3));
        await e.ValidacionAsync(s, email: "", registeredEmail: "registrado@flit.test");

        var resumen = await e.CorrerAsync();

        resumen.SinDestinatario.Should().Be(1);
        e.Emisor.Enviados.Should().BeEmpty();
        e.Almacen.Filas.Values.Should().ContainSingle().Which.Resultado.Should().Be("sin_destinatario");
    }

    [Fact]
    public async Task AC2_ElResultadoDelEnvioQuedaRegistrado_EnviadoOFallido()
    {
        var e = new Escenario();
        await e.ElegibleAsync(2);
        await e.CorrerAsync();
        e.Almacen.Filas.Values.Single().Resultado.Should().Be("enviado");

        var f = new Escenario();
        f.Emisor.Falla = true;
        await f.ElegibleAsync(2);
        var resumen = await f.CorrerAsync();
        resumen.Fallidos.Should().Be(1);
        f.Almacen.Filas.Values.Single().Resultado.Should().Be("fallido");
    }

    // ── AC3 — un envío por día ──────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC3_UnaSegundaCorridaElMismoDia_NoVuelveAEnviar()
    {
        var e = new Escenario();
        await e.ElegibleAsync(3);

        var primera = await e.CorrerAsync();
        var segunda = await e.CorrerAsync();

        primera.Enviados.Should().Be(1);
        segunda.Enviados.Should().Be(0);
        segunda.YaAvisados.Should().Be(1);
        e.Emisor.Enviados.Should().HaveCount(1);
    }

    [Fact]
    public async Task AC3_DosReplicasEnParalelo_SoloUnaEnvia()
    {
        var e = new Escenario();
        await e.ElegibleAsync(3);

        // Dos instancias del runner (dos réplicas) sobre la misma base y el mismo almacén (la tabla compartida).
        await e.CorrerAsync();
        await e.Runner().RunAsync(Ct);

        e.Emisor.Enviados.Should().HaveCount(1);
    }

    [Fact]
    public async Task AC3_AlDiaSiguienteSeVuelveAAvisar()
    {
        var e = new Escenario();
        await e.ElegibleAsync(3);

        await e.CorrerAsync();
        e.Dia(Hoy.AddDays(1));
        await e.CorrerAsync();

        e.Emisor.Enviados.Should().HaveCount(2);
        e.Emisor.Enviados[1].Subject.Should().Be($"Tu validación de identidad vence el {Hoy.AddDays(3):dd/MM/yyyy}");
    }

    // ── AC4 — quién NO es elegible ──────────────────────────────────────────────────────────────────

    public enum NoElegible
    {
        SinValidacion,
        SoloEnProceso,
        Rechazada,
        Inactivo,
        VigenciaFija,
        PersonaJuridica,
        FormatoEnBlanco,
        FirmaDelBaul,
        Eliminado,
        AprobadaDeOtroDocumento,
    }

    [Theory]
    [InlineData(NoElegible.SinValidacion)]
    [InlineData(NoElegible.SoloEnProceso)]
    [InlineData(NoElegible.Rechazada)]
    [InlineData(NoElegible.Inactivo)]
    [InlineData(NoElegible.VigenciaFija)]
    [InlineData(NoElegible.PersonaJuridica)]
    [InlineData(NoElegible.FormatoEnBlanco)]
    [InlineData(NoElegible.FirmaDelBaul)]
    [InlineData(NoElegible.Eliminado)]
    [InlineData(NoElegible.AprobadaDeOtroDocumento)]
    public async Task AC4_LosNoElegibles_NoRecibenAviso(NoElegible caso)
    {
        var e = new Escenario();
        var fin = Hoy.AddDays(2);
        MandateSigner s;
        switch (caso)
        {
            case NoElegible.SinValidacion:
                s = await e.MandatarioAsync(fin);
                break;
            case NoElegible.SoloEnProceso:
                s = await e.MandatarioAsync(fin);
                await e.ValidacionAsync(s, BiometricEstados.EnProceso);
                break;
            case NoElegible.Rechazada:
                s = await e.MandatarioAsync(fin);
                await e.ValidacionAsync(s, BiometricEstados.Rechazado);
                break;
            case NoElegible.Inactivo:
                s = await e.MandatarioAsync(fin, activo: false);
                await e.ValidacionAsync(s);
                break;
            case NoElegible.VigenciaFija:
                s = await e.MandatarioAsync(null, kind: "fixed");
                await e.ValidacionAsync(s);
                break;
            case NoElegible.PersonaJuridica:
                s = await e.MandatarioAsync(fin, model: "juridica", method: null, documento: "900123456");
                await e.ValidacionAsync(s);
                break;
            case NoElegible.FormatoEnBlanco:
                s = await e.MandatarioAsync(fin, model: "formato_blanco", method: null);
                await e.ValidacionAsync(s, documento: "1020304050");
                break;
            case NoElegible.FirmaDelBaul:
                s = await e.MandatarioAsync(fin, method: "baul", vault: Guid.NewGuid());
                await e.ValidacionAsync(s);
                break;
            case NoElegible.Eliminado:
                s = await e.MandatarioAsync(fin, borrado: true);
                await e.ValidacionAsync(s);
                break;
            default:
                s = await e.MandatarioAsync(fin);
                await e.ValidacionAsync(s, documento: "999000111");
                break;
        }

        var resumen = await e.CorrerAsync();

        resumen.Candidatos.Should().Be(0);
        e.Emisor.Enviados.Should().BeEmpty();
        e.Almacen.Filas.Should().BeEmpty();
    }

    [Fact]
    public async Task AC4_LegadoSinFormaDeFirmaYSinBaul_CuentaComoBiometria()
    {
        var e = new Escenario();
        var s = await e.MandatarioAsync(Hoy.AddDays(2), method: null);
        await e.ValidacionAsync(s);

        (await e.CorrerAsync()).Enviados.Should().Be(1);
    }

    [Fact]
    public async Task AC4_UnaValidacionMasRecienteEnCurso_LaAprobadaAnteriorDejaDeContar()
    {
        var e = new Escenario();
        var s = await e.MandatarioAsync(Hoy.AddDays(2));
        await e.ValidacionAsync(s, creada: Mediodia.AddDays(-30));
        await e.ValidacionAsync(s, BiometricEstados.EnProceso, creada: Mediodia.AddDays(-1));

        (await e.CorrerAsync()).Candidatos.Should().Be(0);
    }

    // ── AC5 — corte natural del ciclo ───────────────────────────────────────────────────────────────

    public enum Corte { AlargarRangoFueraDeLaVentana, PasarAFija, Desactivar, PerderLaAprobada }

    [Theory]
    [InlineData(Corte.AlargarRangoFueraDeLaVentana)]
    [InlineData(Corte.PasarAFija)]
    [InlineData(Corte.Desactivar)]
    [InlineData(Corte.PerderLaAprobada)]
    public async Task AC5_UnCambioQueLoSacaDelCiclo_DejaDeRecibirAvisos(Corte corte)
    {
        var e = new Escenario();
        var s = await e.MandatarioAsync(Hoy.AddDays(4));
        await e.ValidacionAsync(s);

        await e.CorrerAsync();
        e.Emisor.Enviados.Should().HaveCount(1, "dentro de la ventana, el primer día sí avisa");

        var entidad = await e.Db.MandateSigners.SingleAsync(x => x.Id == s.Id, Ct);
        switch (corte)
        {
            case Corte.AlargarRangoFueraDeLaVentana: entidad.ValidTo = Hoy.AddDays(60); break;
            case Corte.PasarAFija: entidad.ValidityKind = "fixed"; entidad.ValidTo = null; entidad.ValidFrom = null; break;
            case Corte.Desactivar: entidad.IsActive = false; break;
            case Corte.PerderLaAprobada:
                e.Db.ProcedureInstanceBiometricValidations.Add(new ProcedureInstanceBiometricValidation
                {
                    Id = Guid.NewGuid(), TenantId = Guid.NewGuid(), PartyRole = BiometricRules.ParteMandatario,
                    MandateSignerId = s.Id, DocumentType = "CC", DocumentNumber = s.DocumentNumber!, Email = "x@flit.test",
                    Status = BiometricEstados.EnProceso, Provider = BiometricProviders.Kyverum, TokenHash = "t",
                    ExpiresAt = Mediodia.AddDays(1), CreatedAt = Mediodia.AddHours(-1),
                });
                break;
        }

        await e.Db.SaveChangesAsync(Ct);

        e.Dia(Hoy.AddDays(1));
        var resumen = await e.CorrerAsync();

        resumen.Enviados.Should().Be(0);
        e.Emisor.Enviados.Should().HaveCount(1, "el estado actual lo saca del ciclo");
    }

    [Fact]
    public async Task AC5_SinCambios_ElCicloSigueTodosLosDiasHastaElFin()
    {
        var e = new Escenario();
        await e.ElegibleAsync(2);

        for (var d = 0; d <= 4; d++)
        {
            e.Dia(Hoy.AddDays(d));
            await e.CorrerAsync();
        }

        // Días 2, 1 y 0 antes del fin; el día siguiente al fin (identidad vencida) ya no.
        e.Emisor.Enviados.Select(m => m.Subject).Should().Equal(
            $"Tu validación de identidad vence el {Hoy.AddDays(2):dd/MM/yyyy}",
            $"Tu validación de identidad vence el {Hoy.AddDays(2):dd/MM/yyyy}",
            "Tu validación de identidad vence hoy");
    }

    // ── AC6 — sin atrasados ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC6_UnDiaQueNoCorrio_NoSeRecupera()
    {
        var e = new Escenario();
        await e.ElegibleAsync(4); // fin = hoy+4

        e.Dia(Hoy);                    // faltan 4: corre
        await e.CorrerAsync();
        // hoy+1 (faltan 3) y hoy+2 (faltan 2): el job no corrió.
        e.Dia(Hoy.AddDays(3));         // faltan 1: corre
        await e.CorrerAsync();

        e.Almacen.Filas.Values.Select(f => f.Dias).Should().BeEquivalentTo(DiasAvisados);
        e.Emisor.Enviados.Should().HaveCount(2);
    }

    [Fact]
    public async Task AC6_ElRangoYaTermino_NoSeAvisaNada()
    {
        var e = new Escenario();
        await e.ElegibleAsync(-1);

        (await e.CorrerAsync()).Candidatos.Should().Be(0);
        e.Emisor.Enviados.Should().BeEmpty();
    }

    [Fact]
    public async Task AC6_AcortarElRangoAUnaFechaPasada_NoGeneraAvisos()
    {
        var e = new Escenario();
        var s = await e.ElegibleAsync(4);
        var entidad = await e.Db.MandateSigners.SingleAsync(x => x.Id == s.Id, Ct);
        entidad.ValidTo = Hoy.AddDays(-3);
        await e.Db.SaveChangesAsync(Ct);

        await e.CorrerAsync();

        e.Emisor.Enviados.Should().BeEmpty();
        e.Almacen.Filas.Should().BeEmpty();
    }

    // ── AC7 — rangos cortos ─────────────────────────────────────────────────────────────────────────

    private static async Task<List<string>> CorrerTodosLosDiasAsync(Escenario e, int desde, int hasta)
    {
        for (var d = desde; d <= hasta; d++)
        {
            e.Dia(Hoy.AddDays(d));
            await e.CorrerAsync();
        }

        return [.. e.Emisor.Enviados.Select(m => m.Subject)];
    }

    [Fact]
    public async Task AC7_RangoDeTresDias_SoloAvisaLosDiasQueCaben()
    {
        // Rango [hoy, hoy+2] ya empezado: faltan 2, 1 y 0 días.
        var e = new Escenario();
        var s = await e.MandatarioAsync(Hoy.AddDays(2), validFrom: Hoy);
        await e.ValidacionAsync(s);

        var asuntos = await CorrerTodosLosDiasAsync(e, 0, 5);

        asuntos.Should().HaveCount(3);
        asuntos[^1].Should().Be("Tu validación de identidad vence hoy");
    }

    [Fact]
    public async Task AC7_RangoDeUnSoloDia_UnUnicoCorreoVenceHoy()
    {
        var e = new Escenario();
        var s = await e.MandatarioAsync(Hoy.AddDays(1), validFrom: Hoy.AddDays(1));
        await e.ValidacionAsync(s);

        var asuntos = await CorrerTodosLosDiasAsync(e, -3, 4);

        asuntos.Should().ContainSingle().Which.Should().Be("Tu validación de identidad vence hoy");
    }

    [Fact]
    public async Task AC7_RangoQueTodaviaNoEmpieza_SoloAvisaEnLos5DiasPreviosAlFin()
    {
        var e = new Escenario();
        var s = await e.MandatarioAsync(Hoy.AddDays(30), validFrom: Hoy.AddDays(20));
        await e.ValidacionAsync(s);

        await CorrerTodosLosDiasAsync(e, 0, 31);

        e.Almacen.Filas.Keys.Select(k => k.Fecha).Should().BeEquivalentTo(
            Enumerable.Range(25, 6).Select(d => Hoy.AddDays(d)));
        e.Emisor.Enviados.Should().HaveCount(6);
    }

    [Fact]
    public async Task AC7_RangoQueNoEmpiezaYEsCorto_SoloAvisaDesdeQueEmpieza()
    {
        // [hoy+28, hoy+30]: la ventana −5…0 arrancaría el día 25, pero el rango no ha empezado: solo 28, 29 y 30.
        var e = new Escenario();
        var s = await e.MandatarioAsync(Hoy.AddDays(30), validFrom: Hoy.AddDays(28));
        await e.ValidacionAsync(s);

        await CorrerTodosLosDiasAsync(e, 0, 31);

        e.Almacen.Filas.Keys.Select(k => k.Fecha).Should().BeEquivalentTo(
            Enumerable.Range(28, 3).Select(d => Hoy.AddDays(d)));
    }

    // ── AC8 — contenido ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC8_ElCorreoTrae_Nombre_Fecha_DiasRestantes_YPideAmpliarElRango_SinEnlaceDeValidacion()
    {
        var e = new Escenario();
        await e.ElegibleAsync(3);

        await e.CorrerAsync();

        var html = System.Net.WebUtility.HtmlDecode(e.Emisor.Enviados.Single().HtmlBody);
        html.Should().Contain("Ana Restrepo");
        html.Should().Contain($"{Hoy.AddDays(3):dd/MM/yyyy}");
        html.Should().Contain("Te quedan 3 días");
        html.Should().Contain("amplíen tu rango de vigencia");

        // Sin enlace de validación: ningún <a> salvo el de soporte (mailto), ni botón, ni ruta de verificación.
        html.Should().NotContain("/verificacion");
        System.Text.RegularExpressions.Regex.Matches(html, "<a\\s+href=\"([^\"]*)\"")
            .Select(m => m.Groups[1].Value)
            .Should().OnlyContain(h => h.StartsWith("mailto:", StringComparison.Ordinal));
        html.Should().NotContain("linear-gradient", "los botones no llevan degradado y este correo no lleva botón");
        html.Should().Contain("Poppins").And.Contain("#162744");
    }

    [Fact]
    public async Task AC8_ElDiaDelFin_ElCorreoDiceVenceHoy()
    {
        var e = new Escenario();
        await e.ElegibleAsync(0);

        await e.CorrerAsync();

        var html = System.Net.WebUtility.HtmlDecode(e.Emisor.Enviados.Single().HtmlBody);
        html.Should().Contain("Vence hoy");
        html.Should().NotContain("Te quedan");
    }

    [Fact]
    public async Task AC8_ElCorreoNoIncluyeElDocumentoNiElCorreo()
    {
        var e = new Escenario();
        await e.ElegibleAsync(3);

        await e.CorrerAsync();

        var html = System.Net.WebUtility.HtmlDecode(e.Emisor.Enviados.Single().HtmlBody);
        html.Should().NotContain("1020304050");
        html.Should().NotContain("operativo@flit.test");
    }

    // ── AC9 — hora configurable, default 07:00 Colombia ─────────────────────────────────────────────

    [Fact]
    public void AC9_PorDefecto_LaHoraEs0700_YEstaHabilitado()
    {
        var o = new MandatarioIdentidadAvisosOptions();

        o.Enabled.Should().BeTrue();
        o.HoraEnvio.Should().Be("07:00");
        o.HoraEnvioLocal.Should().Be(new TimeOnly(7, 0));
    }

    [Fact]
    public void AC9_LaHoraSeConfiguraPorAmbiente_YUnValorInvalidoCaeAlDefault()
    {
        new MandatarioIdentidadAvisosOptions { HoraEnvio = "09:30" }.HoraEnvioLocal.Should().Be(new TimeOnly(9, 30));
        new MandatarioIdentidadAvisosOptions { HoraEnvio = "madrugada" }.HoraEnvioLocal.Should().Be(new TimeOnly(7, 0));
        new MandatarioIdentidadAvisosOptions { HoraEnvio = "" }.HoraEnvioLocal.Should().Be(new TimeOnly(7, 0));
    }

    [Fact]
    public void AC9_LaConfiguracionSeLeeDeLaSeccionMandatarioIdentidadAvisos()
    {
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["MandatarioIdentidadAvisos:Enabled"] = "false",
                ["MandatarioIdentidadAvisos:HoraEnvio"] = "06:15",
            }).Build();

        var o = cfg.GetSection(MandatarioIdentidadAvisosOptions.SectionName).Get<MandatarioIdentidadAvisosOptions>()!;

        o.Enabled.Should().BeFalse();
        o.HoraEnvioLocal.Should().Be(new TimeOnly(6, 15));
    }

    [Fact]
    public void AC9_ElProgramadorCorreCuandoYaPasoLaHoraDeColombia_UnaVezPorDia()
    {
        var siete = new TimeOnly(7, 0);
        var seisCincuentaNueve = new DateTimeOffset(2026, 12, 10, 11, 59, 0, TimeSpan.Zero); // 06:59 Colombia
        var sieteEnPunto = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);          // 07:00 Colombia

        MandatarioIdentidadAvisosProcessor.IsDue(siete, null, seisCincuentaNueve).Should().BeFalse();
        MandatarioIdentidadAvisosProcessor.IsDue(siete, null, sieteEnPunto).Should().BeTrue();
        // Arranque tardío: pasó la hora y no corrió hoy ⇒ corre (la idempotencia evita duplicados).
        MandatarioIdentidadAvisosProcessor.IsDue(siete, null, sieteEnPunto.AddHours(5)).Should().BeTrue();
        // Ya corrió hoy ⇒ no; al día siguiente ⇒ sí.
        MandatarioIdentidadAvisosProcessor.IsDue(siete, Hoy, sieteEnPunto.AddHours(5)).Should().BeFalse();
        MandatarioIdentidadAvisosProcessor.IsDue(siete, Hoy, sieteEnPunto.AddDays(1)).Should().BeTrue();
        // 06:00 UTC ya es 01:00 del mismo día en Colombia: la hora se mide en Colombia, no en UTC.
        MandatarioIdentidadAvisosProcessor.IsDue(siete, null, new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero)).Should().BeFalse();
    }

    private static MandatarioIdentidadAvisosProcessor Programador(
        MandatarioIdentidadAvisosOptions opciones, Reloj reloj, Escenario e, out ServiceProvider provider)
    {
        var services = new ServiceCollection();
        services.AddSingleton(e.Db);
        services.AddSingleton<IMandatarioIdentidadAvisoStore>(e.Almacen);
        services.AddSingleton<IEmailSender>(e.Emisor);
        services.AddSingleton(Options.Create(new NotificationEmailAssetsOptions()));
        services.AddSingleton<TimeProvider>(reloj);
        services.AddSingleton(new IdentityVigenciaPorDocumentoResolver(new ProcedureInstanceRepository(e.Db)));
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddScoped<MandatarioIdentidadAvisosRunner>();
        provider = services.BuildServiceProvider();
        return new MandatarioIdentidadAvisosProcessor(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(opciones),
            reloj,
            NullLogger<MandatarioIdentidadAvisosProcessor>.Instance);
    }

    [Fact]
    public async Task AC9_ConEnabledFalse_ElProgramadorNoEnvia()
    {
        var e = new Escenario();
        await e.ElegibleAsync(2);
        var programador = Programador(new MandatarioIdentidadAvisosOptions { Enabled = false }, e.Reloj, e, out var provider);
        await using var _ = provider;

        await programador.TickAsync(Ct);

        e.Emisor.Enviados.Should().BeEmpty();
    }

    [Fact]
    public async Task AC9_ElProgramadorEnvia_AlLlegarLaHora_YNoRepiteEnElMismoDia()
    {
        var e = new Escenario();
        await e.ElegibleAsync(2);
        var programador = Programador(new MandatarioIdentidadAvisosOptions { HoraEnvio = "07:00" }, e.Reloj, e, out var provider);
        await using var _ = provider;

        e.Reloj.Ahora = new DateTimeOffset(2026, 12, 10, 11, 0, 0, TimeSpan.Zero); // 06:00 Colombia: aún no
        await programador.TickAsync(Ct);
        e.Emisor.Enviados.Should().BeEmpty();

        e.Reloj.Ahora = new DateTimeOffset(2026, 12, 10, 12, 30, 0, TimeSpan.Zero); // 07:30 Colombia
        await programador.TickAsync(Ct);
        await programador.TickAsync(Ct);
        e.Emisor.Enviados.Should().HaveCount(1);
    }

    // ── AC10 — existentes ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AC10_LosMandatariosYaExistentesCuyoRangoTerminaEnLaVentana_EntranAlPrimerEnvio()
    {
        // Registrados y aprobados hace meses, antes de que existiera el aviso: no dependen de una fecha de alta.
        var e = new Escenario();
        var s = await e.MandatarioAsync(Hoy.AddDays(3));
        await e.ValidacionAsync(s, creada: Mediodia.AddDays(-200));

        (await e.CorrerAsync()).Enviados.Should().Be(1);
    }

    [Fact]
    public async Task AC10_LosYaVencidos_NoEntran()
    {
        var e = new Escenario();
        var s = await e.MandatarioAsync(Hoy.AddDays(-10));
        await e.ValidacionAsync(s, creada: Mediodia.AddDays(-200));

        (await e.CorrerAsync()).Candidatos.Should().Be(0);
        e.Emisor.Enviados.Should().BeEmpty();
    }

    // ── Reglas puras de la política ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0, 0)]
    [InlineData(5, 5)]
    public void Politica_DiasRestantes_EnLaVentana(int dias, int esperado) =>
        MandatarioIdentidadAvisoPolicy.DiasRestantes(Hoy, Hoy.AddDays(dias)).Should().Be(esperado);

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void Politica_DiasRestantes_FueraDeLaVentana_EsNulo(int dias) =>
        MandatarioIdentidadAvisoPolicy.DiasRestantes(Hoy, Hoy.AddDays(dias)).Should().BeNull();

    [Theory]
    [InlineData(0, "Vence hoy")]
    [InlineData(1, "Te queda 1 día")]
    [InlineData(4, "Te quedan 4 días")]
    public void Politica_Cuenta(int dias, string esperado) =>
        MandatarioIdentidadAvisoPolicy.Cuenta(dias).Should().Be(esperado);

    [Fact]
    public void Catalogo_LaPlantillaEstaRegistrada_YTieneMuestra()
    {
        Flit.Infrastructure.Notifications.Catalog.NotificationTemplateCatalog
            .TryResolve(MandatarioIdentidadAvisoEmailComposer.TemplateId, out var descriptor).Should().BeTrue();
        descriptor.Triggers.Should().Contain(Flit.Infrastructure.Notifications.Catalog.NotificationTrigger.MandatarioIdentityExpiryNotice);
    }
}
